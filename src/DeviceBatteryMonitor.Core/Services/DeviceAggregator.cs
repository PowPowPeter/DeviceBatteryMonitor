using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

/// <summary>
/// Объединяет сырые показания из разных Windows API провайдеров и историю сохранённых устройств,
/// устраняя дубликаты и сохраняя наиболее точные данные о заряде.
/// </summary>
public sealed class DeviceAggregator
{
    public List<DeviceInfo> Aggregate(
        IReadOnlyList<BatteryReading> readings,
        IReadOnlyCollection<StoredDeviceRecord> storedRecords,
        string? pinnedTrayDeviceId,
        DateTimeOffset nowUtc)
    {
        var resultById = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
        var idByContainer = new Dictionary<Guid, string>();
        var idByBtAddr = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var bestPriorityById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var bestDiagnosticsPriorityById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // 1. Загружаем ранее известные устройства (для памяти после перезагрузки).
        foreach (var rec in storedRecords)
        {
            var dev = new DeviceInfo
            {
                Id = rec.Id,
                OriginalName = rec.OriginalName,
                CustomName = rec.CustomName,
                Manufacturer = rec.Manufacturer,
                AutoCategory = rec.AutoCategory,
                CustomCategory = rec.CustomCategory,
                ConnectionKind = rec.ConnectionKind,
                IsConnected = false,
                BatteryPercentage = null,
                LastKnownPercentage = rec.LastKnownPercentage,
                IsBatteryFromCache = rec.LastKnownPercentage.HasValue,
                LevelCategory = rec.LastKnownLevelCategory,
                ChargingState = ChargingState.Unknown,
                Source = rec.LastSource,
                BluetoothAddress = rec.BluetoothAddress,
                VendorId = rec.VendorId,
                ProductId = rec.ProductId,
                ExtraInfo = rec.ExtraInfo,
                LastSeenUtc = rec.LastSeenUtc,
                LastBatteryUpdateUtc = rec.LastBatteryUpdateUtc,
                IsHidden = rec.IsHidden,
                ShowInHud = rec.ShowInHud,
                ShowInTrayPanel = rec.ShowInTrayPanel,
                ShowInCompactPanel = rec.ShowInCompactPanel,
                SortOrder = rec.SortOrder,
                CustomWarningThreshold = rec.CustomWarningThreshold,
                CustomLowBatteryThreshold = rec.CustomLowBatteryThreshold,
                CustomCriticalThreshold = rec.CustomCriticalThreshold,
                NotificationsMuted = rec.NotificationsMuted,
                CustomIconColorHex = rec.CustomIconColorHex,
                CustomBatteryColorHex = rec.CustomBatteryColorHex,
                CustomGoodColorHex = rec.CustomGoodColorHex,
                CustomMediumColorHex = rec.CustomMediumColorHex,
                CustomLowZoneColorHex = rec.CustomLowZoneColorHex,
                CustomCriticalColorHex = rec.CustomCriticalColorHex,
                IsPinnedToTray = string.Equals(rec.Id, pinnedTrayDeviceId, StringComparison.OrdinalIgnoreCase)
            };

            resultById[rec.Id] = dev;
            bestPriorityById[rec.Id] = -1;
            if (!string.IsNullOrEmpty(rec.BluetoothAddress))
                idByBtAddr[rec.BluetoothAddress] = rec.Id;
        }

        // 2. Предварительно связываем ContainerId -> BluetoothAddress по всем свежим показаниям,
        // чтобы показания BLE/HID/Sony без MAC-адреса точно объединялись с сохранённой записью bt:...
        var btAddrByContainer = new Dictionary<Guid, string>();
        foreach (var r in readings)
        {
            if (r.ContainerId.HasValue && r.ContainerId.Value != Guid.Empty && !string.IsNullOrEmpty(r.BluetoothAddress))
                btAddrByContainer[r.ContainerId.Value] = r.BluetoothAddress;
        }

        // Сортируем свежие показания: сначала записи, сопоставимые с известными ID/MAC, затем с более высоким приоритетом.
        var ordered = readings
            .OrderByDescending(r => resultById.ContainsKey(r.Id))
            .ThenByDescending(r => !string.IsNullOrEmpty(r.BluetoothAddress))
            .ThenByDescending(r => r.ContainerId.HasValue)
            .ThenByDescending(r => r.Source != BatteryDataSource.None)
            .ThenByDescending(r => r.Priority)
            .ToList();

        // Индекс уже зарезервированных геймпадов, чтобы WGI/XInput не дублировали BT/Sony геймпад.
        var activeGenericGamepads = new List<string>();

        foreach (var r in ordered)
        {
            string? targetId = ResolveTargetId(r, resultById, idByContainer, idByBtAddr, btAddrByContainer);

            // Избегаем дублирования XInput / WGI с уже обнаруженным BT/Sony/Xbox геймпадом
            if (targetId is null && r.Source is BatteryDataSource.XInput or BatteryDataSource.WindowsGamingInput)
            {
                var existingGamepad = resultById.Values.FirstOrDefault(d =>
                    d.IsConnected &&
                    d.EffectiveCategory == DeviceCategory.Gamepad &&
                    d.Source is not BatteryDataSource.XInput and not BatteryDataSource.WindowsGamingInput &&
                    !activeGenericGamepads.Contains(d.Id));

                if (existingGamepad is not null)
                {
                    targetId = existingGamepad.Id;
                    activeGenericGamepads.Add(existingGamepad.Id);
                }
            }

            if (targetId is null)
            {
                targetId = r.Id;
                resultById[targetId] = new DeviceInfo
                {
                    Id = targetId,
                    OriginalName = r.Name,
                    Manufacturer = r.Manufacturer,
                    ConnectionKind = r.ConnectionKind,
                    IsPinnedToTray = string.Equals(targetId, pinnedTrayDeviceId, StringComparison.OrdinalIgnoreCase)
                };
                bestPriorityById[targetId] = -1;
            }

            var dev = resultById[targetId];
            if (r.ContainerId.HasValue && r.ContainerId.Value != Guid.Empty)
                idByContainer[r.ContainerId.Value] = targetId;
            if (!string.IsNullOrEmpty(r.BluetoothAddress))
                idByBtAddr[r.BluetoothAddress] = targetId;

            MergeReading(dev, r, bestPriorityById, bestDiagnosticsPriorityById, nowUtc);
        }

        return SortDevices(resultById.Values);
    }

    public static List<DeviceInfo> SortDevices(IEnumerable<DeviceInfo> devices) =>
        devices
            .OrderByDescending(d => d.IsConnected)
            .ThenBy(d => d.SortOrder)
            .ThenByDescending(d => d.HasLiveBattery)
            .ThenBy(d => d.BatteryPercentage ?? 101)
            .ThenBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public List<StoredDeviceRecord> ToStoredRecords(IReadOnlyCollection<DeviceInfo> devices) =>
        devices.Select(d => new StoredDeviceRecord
        {
            Id = d.Id,
            OriginalName = d.OriginalName,
            CustomName = d.CustomName,
            Manufacturer = d.Manufacturer,
            AutoCategory = d.AutoCategory,
            CustomCategory = d.CustomCategory,
            ConnectionKind = d.ConnectionKind,
            LastKnownPercentage = d.LastKnownPercentage,
            LastKnownLevelCategory = d.LevelCategory,
            LastChargingState = d.ChargingState,
            LastSource = d.Source == BatteryDataSource.Cached ? BatteryDataSource.None : d.Source,
            BluetoothAddress = d.BluetoothAddress,
            VendorId = d.VendorId,
            ProductId = d.ProductId,
            ExtraInfo = d.ExtraInfo,
            LastSeenUtc = d.LastSeenUtc,
            LastBatteryUpdateUtc = d.LastBatteryUpdateUtc,
            IsHidden = d.IsHidden,
            ShowInHud = d.ShowInHud,
            ShowInTrayPanel = d.ShowInTrayPanel,
            ShowInCompactPanel = d.ShowInCompactPanel,
            SortOrder = d.SortOrder,
            CustomWarningThreshold = d.CustomWarningThreshold,
            CustomLowBatteryThreshold = d.CustomLowBatteryThreshold,
            CustomCriticalThreshold = d.CustomCriticalThreshold,
            NotificationsMuted = d.NotificationsMuted,
            CustomIconColorHex = d.CustomIconColorHex,
            CustomBatteryColorHex = d.CustomBatteryColorHex,
            CustomGoodColorHex = d.CustomGoodColorHex,
            CustomMediumColorHex = d.CustomMediumColorHex,
            CustomLowZoneColorHex = d.CustomLowZoneColorHex,
            CustomCriticalColorHex = d.CustomCriticalColorHex
        }).ToList();

    private static string? ResolveTargetId(
        BatteryReading r,
        Dictionary<string, DeviceInfo> byId,
        Dictionary<Guid, string> byContainer,
        Dictionary<string, string> byBtAddr,
        Dictionary<Guid, string> btAddrByContainer)
    {
        if (byId.ContainsKey(r.Id))
            return r.Id;

        if (!string.IsNullOrEmpty(r.BluetoothAddress) && byBtAddr.TryGetValue(r.BluetoothAddress, out var addrId))
            return addrId;

        if (r.ContainerId.HasValue && r.ContainerId.Value != Guid.Empty)
        {
            if (byContainer.TryGetValue(r.ContainerId.Value, out var contId))
                return contId;

            if (btAddrByContainer.TryGetValue(r.ContainerId.Value, out var mappedAddr) &&
                byBtAddr.TryGetValue(mappedAddr, out var mappedId))
                return mappedId;
        }

        return null;
    }

    private static void MergeReading(
        DeviceInfo dev,
        BatteryReading r,
        Dictionary<string, int> bestPriorityById,
        Dictionary<string, int> bestDiagnosticsPriorityById,
        DateTimeOffset nowUtc)
    {
        // Не затираем хорошее имя общим именем от XInput/WGI, но заменяем обобщённые имена (например, "2.4G Mouse")
        // на конкретное название модели (например, "SmartBuy RUSH X14 (SBM724AGK)").
        if (string.IsNullOrWhiteSpace(dev.OriginalName) ||
            dev.OriginalName.StartsWith("Транспорт AVRCP ", StringComparison.OrdinalIgnoreCase) ||
            (r.Source is not BatteryDataSource.XInput and not BatteryDataSource.WindowsGamingInput &&
             !string.IsNullOrWhiteSpace(r.Name) &&
             (dev.OriginalName.StartsWith("Игровой контроллер", StringComparison.OrdinalIgnoreCase) ||
              (IsGenericDeviceName(dev.OriginalName) && !IsGenericDeviceName(r.Name)))) ||
            (r.Source == BatteryDataSource.LogitechHidpp && !string.IsNullOrWhiteSpace(r.Name)))
        {
            dev.OriginalName = r.Name;
        }

        if (!string.IsNullOrWhiteSpace(r.Manufacturer) &&
            (string.IsNullOrWhiteSpace(dev.Manufacturer) ||
             (IsGenericManufacturer(dev.Manufacturer) && !IsGenericManufacturer(r.Manufacturer))))
        {
            dev.Manufacturer = r.Manufacturer;
        }

        if (string.IsNullOrWhiteSpace(dev.BluetoothAddress) && !string.IsNullOrWhiteSpace(r.BluetoothAddress))
            dev.BluetoothAddress = r.BluetoothAddress;

        dev.VendorId ??= r.VendorId;
        dev.ProductId ??= r.ProductId;

        if (dev.ConnectionKind == ConnectionKind.Unknown ||
            (r.ConnectionKind is not ConnectionKind.Unknown && r.Priority >= bestPriorityById[dev.Id]))
        {
            dev.ConnectionKind = r.ConnectionKind;
        }

        var classified = DeviceClassifier.Classify(dev.OriginalName, r.CategoryHint, r.ClassOfDevice);
        if (dev.AutoCategory is DeviceCategory.Unknown or DeviceCategory.Other ||
            r.CategoryHint is not DeviceCategory.Unknown and not DeviceCategory.Other)
        {
            dev.AutoCategory = classified;
        }

        if (r.IsConnected)
        {
            dev.IsConnected = true;
            dev.LastSeenUtc = nowUtc;
        }
        else if (r.LastConnectedUtc.HasValue && (!dev.LastSeenUtc.HasValue || r.LastConnectedUtc > dev.LastSeenUtc))
        {
            dev.LastSeenUtc = r.LastConnectedUtc;
        }

        int currentBest = bestPriorityById[dev.Id];

        bool canApplyBattery = r.BatteryPercentage.HasValue &&
                               (r.IsConnected
                                   ? (r.Priority >= currentBest || !dev.BatteryPercentage.HasValue)
                                   : (!dev.IsConnected && r.Priority >= currentBest));

        if (canApplyBattery)
        {
            int clampedPct = Math.Clamp(r.BatteryPercentage!.Value, 0, 100);
            dev.LastKnownPercentage = clampedPct;
            dev.Source = r.Source;
            dev.Diagnostics = r.Diagnostics;
            if (!string.IsNullOrWhiteSpace(r.ExtraInfo))
                dev.ExtraInfo = r.ExtraInfo;

            if (r.IsConnected)
            {
                dev.BatteryPercentage = clampedPct;
                dev.LevelCategory = r.LevelCategory;
                dev.IsBatteryFromCache = false;
                dev.LastBatteryUpdateUtc = r.ObservedUtc;
                if (r.ChargingState != ChargingState.Unknown)
                    dev.ChargingState = r.ChargingState;
            }
            else
            {
                dev.BatteryPercentage = null;
                dev.IsBatteryFromCache = true;
                dev.LastBatteryUpdateUtc ??= r.LastConnectedUtc;
            }

            bestPriorityById[dev.Id] = r.Priority;
        }
        else if (r.LevelCategory != BatteryLevelCategory.Unknown && !dev.BatteryPercentage.HasValue && r.Priority >= currentBest)
        {
            dev.LevelCategory = r.LevelCategory;
            dev.IsBatteryFromCache = false;
            dev.LastBatteryUpdateUtc = r.ObservedUtc;
            dev.Source = r.Source;
            dev.Diagnostics = r.Diagnostics;
            dev.ExtraInfo = r.ExtraInfo;
            if (r.ChargingState != ChargingState.Unknown)
                dev.ChargingState = r.ChargingState;
            bestPriorityById[dev.Id] = r.Priority;
        }
        else if (r.ChargingState != ChargingState.Unknown && dev.ChargingState == ChargingState.Unknown)
        {
            dev.ChargingState = r.ChargingState;
            if (!string.IsNullOrWhiteSpace(r.ExtraInfo) && string.IsNullOrWhiteSpace(dev.ExtraInfo))
                dev.ExtraInfo = r.ExtraInfo;
        }
        else if (!dev.BatteryPercentage.HasValue && dev.LevelCategory == BatteryLevelCategory.Unknown &&
                 !string.IsNullOrWhiteSpace(r.Diagnostics))
        {
            int currentDiagPriority = bestDiagnosticsPriorityById.GetValueOrDefault(dev.Id, int.MinValue);
            if (string.IsNullOrWhiteSpace(dev.Diagnostics) || r.Priority > currentDiagPriority)
            {
                dev.Diagnostics = r.Diagnostics;
                if (!string.IsNullOrWhiteSpace(r.ExtraInfo))
                    dev.ExtraInfo = r.ExtraInfo;
                bestDiagnosticsPriorityById[dev.Id] = r.Priority;
            }
            else if (string.IsNullOrWhiteSpace(dev.ExtraInfo) && !string.IsNullOrWhiteSpace(r.ExtraInfo))
            {
                dev.ExtraInfo = r.ExtraInfo;
            }
        }
    }

    private static bool IsGenericDeviceName(string name) =>
        name.Equals("2.4G Mouse", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("2.4G Wireless Mouse", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("USB Receiver", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("HID-устройство", StringComparison.OrdinalIgnoreCase);

    private static bool IsGenericManufacturer(string manufacturer) =>
        manufacturer.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) ||
        manufacturer.Equals("(Standard system devices)", StringComparison.OrdinalIgnoreCase) ||
        manufacturer.Equals("(Стандартные системные устройства)", StringComparison.OrdinalIgnoreCase);
}
