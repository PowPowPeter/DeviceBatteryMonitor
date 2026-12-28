using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Native;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Получает данные о Bluetooth Classic и Bluetooth LE устройствах через SetupAPI/CfgMgr32
/// (DEVPKEY_Bluetooth_BatteryLevel) и WinRT AssociationEndpoint (статус подключения).
/// </summary>
public sealed partial class BluetoothPnpBatteryProvider : IBatteryProvider
{
    public string Name => "Bluetooth PnP";

    [GeneratedRegex(@"DEV_([0-9A-Fa-f]{12})", RegexOptions.Compiled)]
    private static partial Regex BtDevAddressRegex();

    [GeneratedRegex(@"VID&[0-9A-Fa-f]{2}([0-9A-Fa-f]{4})_PID&([0-9A-Fa-f]{4})", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex BtVidPidRegex();

    [GeneratedRegex(@"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex HidVidPidRegex();

    private sealed class PnpNodeInfo
    {
        public string InstanceId { get; init; } = string.Empty;
        public Guid? ContainerId { get; init; }
        public string? FriendlyName { get; init; }
        public string? DeviceDesc { get; init; }
        public string? Manufacturer { get; init; }
        public string? Enumerator { get; init; }
        public string? DeviceClass { get; init; }
        public byte? BatteryLevel { get; init; }
        public bool? IsConnectedProp { get; init; }
        public bool IsStarted { get; init; }
        public string? BluetoothAddress { get; init; }
        public uint? ClassOfDevice { get; init; }
        public DateTimeOffset? LastConnectedUtc { get; init; }
        public bool IsBluetoothNode { get; init; }
        public bool IsBluetoothLe { get; init; }
        public ushort? VendorId { get; init; }
        public ushort? ProductId { get; init; }
    }

    private sealed class AepBtInfo
    {
        public Guid? ContainerId { get; init; }
        public string? Name { get; init; }
        public string? Address { get; init; }
        public bool IsConnected { get; init; }
        public bool IsLe { get; init; }
        public ushort? Appearance { get; init; }
    }

    public async Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken)
    {
        var aepList = await QueryPairedBluetoothAepsAsync(cancellationToken).ConfigureAwait(false);
        var pnpNodes = await Task.Run(() => EnumeratePnpNodes(cancellationToken), cancellationToken).ConfigureAwait(false);

        var aepByContainer = new Dictionary<Guid, AepBtInfo>();
        var aepByAddress = new Dictionary<string, AepBtInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var aep in aepList)
        {
            if (aep.ContainerId.HasValue && aep.ContainerId.Value != Guid.Empty)
                aepByContainer[aep.ContainerId.Value] = aep;

            if (!string.IsNullOrEmpty(aep.Address))
                aepByAddress[aep.Address] = aep;
        }

        // Собираем ContainerId всех устройств, у которых есть хотя бы один Bluetooth-узел или DEVPKEY_Bluetooth_BatteryLevel
        var btContainers = new HashSet<Guid>();
        foreach (var node in pnpNodes)
        {
            if (node.ContainerId.HasValue && node.ContainerId.Value != Guid.Empty &&
                (node.IsBluetoothNode || node.BatteryLevel.HasValue))
            {
                btContainers.Add(node.ContainerId.Value);
            }
        }

        foreach (var aep in aepList)
        {
            if (aep.ContainerId.HasValue && aep.ContainerId.Value != Guid.Empty)
                btContainers.Add(aep.ContainerId.Value);
        }

        var readings = new List<BatteryReading>();
        var handledContainers = new HashSet<Guid>();

        foreach (var containerId in btContainers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!handledContainers.Add(containerId))
                continue;

            var group = pnpNodes.Where(n => n.ContainerId == containerId).ToList();
            aepByContainer.TryGetValue(containerId, out var aep);

            if (aep is null)
            {
                var addr = group.Select(n => n.BluetoothAddress).FirstOrDefault(a => !string.IsNullOrEmpty(a));
                if (addr is not null)
                    aepByAddress.TryGetValue(addr, out aep);
            }

            // Игнорируем системные адаптеры Bluetooth и базовые службы без устройства
            string? bestName = PickBestName(group, aep);
            if (string.IsNullOrWhiteSpace(bestName) || IsSystemBluetoothAdapter(bestName, group))
                continue;

            string? btAddress = NormalizeAddress(aep?.Address)
                                ?? group.Select(n => n.BluetoothAddress).FirstOrDefault(a => !string.IsNullOrEmpty(a));

            byte? battery = group
                .Where(n => n.BatteryLevel.HasValue && n.BatteryLevel.Value <= 100)
                .OrderByDescending(n => n.IsConnectedProp == true || n.IsStarted)
                .Select(n => n.BatteryLevel)
                .FirstOrDefault();

            bool isLe = aep?.IsLe == true || group.Any(n => n.IsBluetoothLe);
            bool isConnected = ResolveConnectionStatus(group, aep);

            uint? cod = group.Select(n => n.ClassOfDevice).FirstOrDefault(c => c.HasValue && c.Value != 0);
            ushort? vid = group.Select(n => n.VendorId).FirstOrDefault(v => v.HasValue);
            ushort? pid = group.Select(n => n.ProductId).FirstOrDefault(p => p.HasValue);
            string? manufacturer = group
                .Select(n => n.Manufacturer)
                .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m) && !IsGenericManufacturer(m));

            DateTimeOffset? lastConnected = group
                .Where(n => n.LastConnectedUtc.HasValue)
                .Select(n => n.LastConnectedUtc)
                .Max();

            string id = !string.IsNullOrEmpty(btAddress)
                ? $"bt:{btAddress}"
                : $"container:{containerId:N}";

            string? diagnostics = null;
            if (!battery.HasValue)
            {
                diagnostics = isConnected
                    ? "Windows не получает уровень заряда от этого Bluetooth-устройства."
                    : "Устройство отключено — актуальный заряд недоступен.";
            }
            else if (!isConnected)
            {
                diagnostics = "Устройство отключено — показан последний заряд, сохранённый Windows.";
            }

            readings.Add(new BatteryReading
            {
                Id = id,
                ContainerId = containerId,
                Name = bestName,
                Manufacturer = manufacturer,
                CategoryHint = MapCategoryFromAppearance(aep?.Appearance),
                ConnectionKind = isLe ? ConnectionKind.BluetoothLe : ConnectionKind.Bluetooth,
                IsConnected = isConnected,
                BatteryPercentage = battery,
                ChargingState = ChargingState.Unknown,
                Source = battery.HasValue ? BatteryDataSource.BluetoothPnp : BatteryDataSource.None,
                Priority = battery.HasValue ? 90 : 20,
                BluetoothAddress = btAddress,
                VendorId = vid,
                ProductId = pid,
                ClassOfDevice = cod,
                LastConnectedUtc = lastConnected,
                Diagnostics = diagnostics
            });
        }

        // Добавляем AEP-устройства, у которых по какой-то причине не нашлось совпадений по ContainerId
        foreach (var aep in aepList)
        {
            if (string.IsNullOrWhiteSpace(aep.Name))
                continue;

            string? normAddr = NormalizeAddress(aep.Address);
            if (normAddr is not null && readings.Any(r => string.Equals(r.BluetoothAddress, normAddr, StringComparison.OrdinalIgnoreCase)))
                continue;

            if (aep.ContainerId.HasValue && handledContainers.Contains(aep.ContainerId.Value))
                continue;

            readings.Add(new BatteryReading
            {
                Id = normAddr is not null ? $"bt:{normAddr}" : $"bt-aep:{aep.Name}",
                ContainerId = aep.ContainerId,
                Name = aep.Name.Trim(),
                CategoryHint = MapCategoryFromAppearance(aep.Appearance),
                ConnectionKind = aep.IsLe ? ConnectionKind.BluetoothLe : ConnectionKind.Bluetooth,
                IsConnected = aep.IsConnected,
                BatteryPercentage = null,
                Source = BatteryDataSource.None,
                Priority = 15,
                BluetoothAddress = normAddr,
                Diagnostics = aep.IsConnected
                    ? "Windows не передаёт уровень заряда через PnP."
                    : "Устройство отключено."
            });
        }

        // Также проверяем узлы с DEVPKEY_Bluetooth_BatteryLevel без ContainerId
        foreach (var node in pnpNodes.Where(n => n.BatteryLevel.HasValue && (!n.ContainerId.HasValue || n.ContainerId == Guid.Empty)))
        {
            string? name = node.FriendlyName ?? node.DeviceDesc;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (!string.IsNullOrEmpty(node.BluetoothAddress) &&
                readings.Any(r => string.Equals(r.BluetoothAddress, node.BluetoothAddress, StringComparison.OrdinalIgnoreCase)))
                continue;

            readings.Add(new BatteryReading
            {
                Id = !string.IsNullOrEmpty(node.BluetoothAddress) ? $"bt:{node.BluetoothAddress}" : $"pnp:{node.InstanceId}",
                Name = name.Trim(),
                Manufacturer = node.Manufacturer,
                ConnectionKind = node.IsBluetoothLe ? ConnectionKind.BluetoothLe : ConnectionKind.Bluetooth,
                IsConnected = node.IsConnectedProp ?? node.IsStarted,
                BatteryPercentage = node.BatteryLevel,
                Source = BatteryDataSource.BluetoothPnp,
                Priority = 85,
                BluetoothAddress = node.BluetoothAddress,
                VendorId = node.VendorId,
                ProductId = node.ProductId,
                ClassOfDevice = node.ClassOfDevice,
                LastConnectedUtc = node.LastConnectedUtc
            });
        }

        return readings;
    }

    private static async Task<List<AepBtInfo>> QueryPairedBluetoothAepsAsync(CancellationToken cancellationToken)
    {
        var result = new List<AepBtInfo>();
        string[] props =
        [
            "System.Devices.Aep.IsConnected",
            "System.Devices.Aep.DeviceAddress",
            "System.Devices.ContainerId",
            "System.Devices.Aep.Bluetooth.Le.Appearance"
        ];

        try
        {
            var classicSelector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            var classicDevices = await DeviceInformation.FindAllAsync(classicSelector, props).AsTask(cancellationToken).ConfigureAwait(false);
            foreach (var d in classicDevices)
            {
                result.Add(new AepBtInfo
                {
                    Name = d.Name,
                    IsConnected = TryGetBool(d.Properties, "System.Devices.Aep.IsConnected"),
                    Address = TryGetString(d.Properties, "System.Devices.Aep.DeviceAddress"),
                    ContainerId = TryGetGuid(d.Properties, "System.Devices.ContainerId"),
                    IsLe = false
                });
            }
        }
        catch
        {
            // Адаптер Bluetooth может отсутствовать или быть отключён.
        }

        try
        {
            var leSelector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
            var leDevices = await DeviceInformation.FindAllAsync(leSelector, props).AsTask(cancellationToken).ConfigureAwait(false);
            foreach (var d in leDevices)
            {
                result.Add(new AepBtInfo
                {
                    Name = d.Name,
                    IsConnected = TryGetBool(d.Properties, "System.Devices.Aep.IsConnected"),
                    Address = TryGetString(d.Properties, "System.Devices.Aep.DeviceAddress"),
                    ContainerId = TryGetGuid(d.Properties, "System.Devices.ContainerId"),
                    Appearance = TryGetUShort(d.Properties, "System.Devices.Aep.Bluetooth.Le.Appearance"),
                    IsLe = true
                });
            }
        }
        catch
        {
            // Bluetooth LE может быть недоступен.
        }

        return result;
    }

    private static List<PnpNodeInfo> EnumeratePnpNodes(CancellationToken cancellationToken)
    {
        var nodes = new List<PnpNodeInfo>();

        IntPtr hDevInfo = SetupApiNative.SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, SetupApiNative.DIGCF_ALLCLASSES);
        if (hDevInfo == IntPtr.Zero || hDevInfo == SetupApiNative.InvalidHandleValue)
            return nodes;

        try
        {
            var devInfo = new SetupApiNative.SpDevInfoData { CbSize = (uint)Marshal.SizeOf<SetupApiNative.SpDevInfoData>() };
            uint index = 0;

            while (SetupApiNative.SetupDiEnumDeviceInfo(hDevInfo, index, ref devInfo))
            {
                index++;
                if ((index & 0x3F) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                string? instanceId = SetupApiNative.GetInstanceId(hDevInfo, ref devInfo);
                if (string.IsNullOrEmpty(instanceId))
                    continue;

                string? enumerator = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.EnumeratorName);
                bool isBtEnum = enumerator is not null &&
                                (enumerator.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) ||
                                 instanceId.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) ||
                                 instanceId.StartsWith("BTHLE", StringComparison.OrdinalIgnoreCase) ||
                                 instanceId.StartsWith("BTHHFENUM\\", StringComparison.OrdinalIgnoreCase));

                byte? battery = SetupApiNative.GetByteProperty(hDevInfo, ref devInfo, DevPropKeys.BluetoothBatteryLevel);
                if (!isBtEnum && !battery.HasValue)
                {
                    // Пропускаем не-Bluetooth узлы без свойства батареи, но проверяем HID-узлы с Bluetooth VID/PID или ContainerId
                    bool isHidBt = instanceId.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase) ||
                                   instanceId.Contains("BTHLE", StringComparison.OrdinalIgnoreCase) ||
                                   instanceId.Contains("{00001124-0000-1000-8000-00805F9B34FB}", StringComparison.OrdinalIgnoreCase) ||
                                   instanceId.Contains("{00001812-0000-1000-8000-00805F9B34FB}", StringComparison.OrdinalIgnoreCase);
                    if (!isHidBt)
                        continue;

                    isBtEnum = true;
                }

                Guid? containerId = SetupApiNative.GetGuidProperty(hDevInfo, ref devInfo, DevPropKeys.ContainerId);
                string? friendly = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.FriendlyName);
                string? desc = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.DeviceDesc);
                string? mfg = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.Manufacturer);
                string? devClass = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.Class);
                bool? isConnectedProp = SetupApiNative.GetBoolProperty(hDevInfo, ref devInfo, DevPropKeys.IsConnected);
                bool isStarted = CfgMgr32Native.IsDeviceStarted(devInfo.DevInst);
                uint? cod = SetupApiNative.GetUInt32Property(hDevInfo, ref devInfo, DevPropKeys.BluetoothClassOfDevice);
                DateTimeOffset? lastConn = SetupApiNative.GetFileTimeProperty(hDevInfo, ref devInfo, DevPropKeys.BluetoothLastConnectedTime);

                string? addr = NormalizeAddress(SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.BluetoothDeviceAddress));
                if (addr is null)
                {
                    var match = BtDevAddressRegex().Match(instanceId);
                    if (match.Success)
                        addr = NormalizeAddress(match.Groups[1].Value);
                }

                ushort? vid = null, pid = null;
                var btVidPid = BtVidPidRegex().Match(instanceId);
                if (btVidPid.Success)
                {
                    vid = Convert.ToUInt16(btVidPid.Groups[1].Value, 16);
                    pid = Convert.ToUInt16(btVidPid.Groups[2].Value, 16);
                }
                else
                {
                    var hidVidPid = HidVidPidRegex().Match(instanceId);
                    if (hidVidPid.Success)
                    {
                        vid = Convert.ToUInt16(hidVidPid.Groups[1].Value, 16);
                        pid = Convert.ToUInt16(hidVidPid.Groups[2].Value, 16);
                    }
                }

                bool isLe = (enumerator?.Contains("BTHLE", StringComparison.OrdinalIgnoreCase) ?? false) ||
                            instanceId.Contains("BTHLE", StringComparison.OrdinalIgnoreCase);

                nodes.Add(new PnpNodeInfo
                {
                    InstanceId = instanceId,
                    ContainerId = containerId,
                    FriendlyName = friendly,
                    DeviceDesc = desc,
                    Manufacturer = mfg,
                    Enumerator = enumerator,
                    DeviceClass = devClass,
                    BatteryLevel = battery,
                    IsConnectedProp = isConnectedProp,
                    IsStarted = isStarted,
                    BluetoothAddress = addr,
                    ClassOfDevice = cod,
                    LastConnectedUtc = lastConn,
                    IsBluetoothNode = isBtEnum,
                    IsBluetoothLe = isLe,
                    VendorId = vid,
                    ProductId = pid
                });
            }
        }
        finally
        {
            SetupApiNative.SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        return nodes;
    }

    private static bool ResolveConnectionStatus(List<PnpNodeInfo> group, AepBtInfo? aep)
    {
        if (aep is not null)
            return aep.IsConnected;

        if (group.Any(n => n.IsConnectedProp == true))
            return true;

        if (group.All(n => n.IsConnectedProp == false) && group.Count > 0)
            return false;

        // Для классических устройств при наличии батареи и запущенного HFP/HID-узла считаем подключённым
        return group.Any(n => n.IsStarted && n.BatteryLevel.HasValue);
    }

    private static string? PickBestName(List<PnpNodeInfo> group, AepBtInfo? aep)
    {
        if (!string.IsNullOrWhiteSpace(aep?.Name) && !IsGenericNodeName(aep.Name))
            return CleanDeviceName(aep.Name);

        var candidate = group
            .Where(n => string.Equals(n.DeviceClass, "Bluetooth", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(n.FriendlyName))
            .Select(n => n.FriendlyName!)
            .FirstOrDefault(n => !IsGenericNodeName(n));

        candidate ??= group
            .Select(n => n.FriendlyName)
            .Where(n => !string.IsNullOrWhiteSpace(n) && !IsGenericNodeName(n!))
            .Select(n => CleanDeviceName(n!))
            .FirstOrDefault(n => !IsGenericNodeName(n));

        candidate ??= group
            .Select(n => n.DeviceDesc)
            .Where(n => !string.IsNullOrWhiteSpace(n) && !IsGenericNodeName(n!))
            .Select(n => CleanDeviceName(n!))
            .FirstOrDefault(n => !IsGenericNodeName(n));

        return string.IsNullOrWhiteSpace(candidate) ? null : CleanDeviceName(candidate);
    }

    private static string CleanDeviceName(string name)
    {
        string cleaned = name.Trim();

        string[] prefixes =
        [
            "Транспорт AVRCP ",
            "AVRCP Transport ",
            "Головной телефон (",
            "Наушники (",
            "Динамики ("
        ];

        foreach (var prefix in prefixes)
        {
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && cleaned.Length > prefix.Length + 2)
            {
                cleaned = cleaned[prefix.Length..].Trim();
                if (prefix.EndsWith('(') && cleaned.EndsWith(')'))
                    cleaned = cleaned[..^1].Trim();
            }
        }

        string[] suffixes =
        [
            " Hands-Free AG Audio",
            " Hands-Free AG",
            " Hands-Free",
            " Stereo",
            " Avrcp Transport",
            " Transport",
            " LE Generic Attribute Service",
            " Транспорт AVRCP",
            " Стерео",
            " (головной телефон)"
        ];

        foreach (var suffix in suffixes)
        {
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && cleaned.Length > suffix.Length + 2)
                cleaned = cleaned[..^suffix.Length].Trim();
        }

        return cleaned;
    }

    private static bool IsGenericNodeName(string name)
    {
        string n = name.Trim();
        return n.Equals("Bluetooth Device", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Bluetooth LE Device", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Bluetooth HID Device", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Generic Attribute Profile", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Generic Access Profile", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Device Information Service", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Microsoft Bluetooth Enumerator", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Microsoft Bluetooth LE Enumerator", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Bluetooth Device (RFCOMM Protocol TDI)", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Bluetooth Device (Personal Area Network)", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("HID-compliant consumer control device", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("HID-compliant vendor-defined device", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("HID-compliant mouse", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("HID Keyboard Device", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Устройство Bluetooth", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("HID-совместимая мышь", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("Клавиатура HID", StringComparison.OrdinalIgnoreCase) ||
               n.StartsWith("Bluetooth Peripheral Device", StringComparison.OrdinalIgnoreCase) ||
               n.StartsWith("Standard Serial over Bluetooth", StringComparison.OrdinalIgnoreCase) ||
               n.StartsWith("Стандартный последовательный порт", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSystemBluetoothAdapter(string name, List<PnpNodeInfo> group)
    {
        if (name.Contains("Microsoft Bluetooth", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Bluetooth Enumerator", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Bluetooth Radio", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Personal Area Network", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("личной сети", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Перечислитель Bluetooth", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Радиомодуль Bluetooth", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Протокол RFCOMM", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("RFCOMM Protocol", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Wireless Bluetooth", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Устройство Bluetooth (PAN)", StringComparison.OrdinalIgnoreCase) ||
            (name.Contains("Adapter", StringComparison.OrdinalIgnoreCase) && group.All(n => !n.BatteryLevel.HasValue && string.IsNullOrEmpty(n.BluetoothAddress))))
        {
            return true;
        }

        if (group.Count > 0 && group.All(n => !n.BatteryLevel.HasValue &&
            (string.Equals(n.DeviceClass, "Net", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(n.DeviceClass, "System", StringComparison.OrdinalIgnoreCase))))
        {
            return true;
        }

        return group.Count > 0 && group.All(n =>
            n.InstanceId.StartsWith("BTH\\MS_", StringComparison.OrdinalIgnoreCase) ||
            n.InstanceId.StartsWith("BTH\\USB", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsGenericManufacturer(string mfg) =>
        mfg.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) ||
        mfg.Equals("Майкрософт", StringComparison.OrdinalIgnoreCase) ||
        mfg.Equals("(Standard system devices)", StringComparison.OrdinalIgnoreCase) ||
        mfg.Equals("(Стандартные системные устройства)", StringComparison.OrdinalIgnoreCase) ||
        mfg.Equals("Generic", StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeAddress(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string hex = new(raw.Where(Uri.IsHexDigit).ToArray());
        return hex.Length == 12 ? hex.ToUpperInvariant() : null;
    }

    private static DeviceCategory MapCategoryFromAppearance(ushort? appearance)
    {
        if (!appearance.HasValue || appearance.Value == 0)
            return DeviceCategory.Unknown;

        // Bluetooth SIG Assigned Numbers: Appearance category = top 10 bits
        int category = appearance.Value >> 6;
        int subcategory = appearance.Value & 0x3F;

        return category switch
        {
            15 => subcategory switch
            {
                1 => DeviceCategory.Keyboard,
                2 => DeviceCategory.Mouse,
                3 => DeviceCategory.Gamepad,
                4 => DeviceCategory.Gamepad,
                11 => DeviceCategory.Stylus,
                _ => DeviceCategory.Unknown
            },
            _ => appearance.Value switch
            {
                >= 0x0940 and <= 0x094F => DeviceCategory.Headphones,
                >= 0x0950 and <= 0x095F => DeviceCategory.Headphones,
                _ => DeviceCategory.Unknown
            }
        };
    }

    private static bool TryGetBool(IReadOnlyDictionary<string, object> props, string key) =>
        props.TryGetValue(key, out var val) && val is bool b && b;

    private static string? TryGetString(IReadOnlyDictionary<string, object> props, string key) =>
        props.TryGetValue(key, out var val) ? val as string : null;

    private static Guid? TryGetGuid(IReadOnlyDictionary<string, object> props, string key) =>
        props.TryGetValue(key, out var val) && val is Guid g ? g : null;

    private static ushort? TryGetUShort(IReadOnlyDictionary<string, object> props, string key)
    {
        if (!props.TryGetValue(key, out var val) || val is null)
            return null;

        return val switch
        {
            ushort us => us,
            int i when i is >= 0 and <= ushort.MaxValue => (ushort)i,
            uint u when u <= ushort.MaxValue => (ushort)u,
            _ => null
        };
    }
}
