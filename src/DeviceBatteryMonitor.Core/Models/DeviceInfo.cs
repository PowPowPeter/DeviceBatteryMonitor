namespace DeviceBatteryMonitor.Core.Models;

/// <summary>
/// Объединённое представление беспроводного устройства для UI, трея и хранилища.
/// </summary>
public sealed class DeviceInfo
{
    public required string Id { get; init; }
    public string OriginalName { get; set; } = string.Empty;
    public string? CustomName { get; set; }
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? OriginalName : CustomName;

    public string? Manufacturer { get; set; }
    public DeviceCategory AutoCategory { get; set; } = DeviceCategory.Unknown;
    public DeviceCategory? CustomCategory { get; set; }
    public DeviceCategory EffectiveCategory => CustomCategory ?? AutoCategory;

    public ConnectionKind ConnectionKind { get; set; } = ConnectionKind.Unknown;
    public bool IsConnected { get; set; }

    /// <summary>Текущий точный процент заряда (если устройство подключено и передаёт данные).</summary>
    public int? BatteryPercentage { get; set; }

    /// <summary>Последний известный точный процент заряда (сохраняется между перезагрузками).</summary>
    public int? LastKnownPercentage { get; set; }

    /// <summary>Признак того, что сейчас показан сохранённый (кэшированный) процент.</summary>
    public bool IsBatteryFromCache { get; set; }

    public BatteryLevelCategory LevelCategory { get; set; } = BatteryLevelCategory.Unknown;
    public ChargingState ChargingState { get; set; } = ChargingState.Unknown;
    public BatteryDataSource Source { get; set; } = BatteryDataSource.None;

    public string? BluetoothAddress { get; set; }
    public ushort? VendorId { get; set; }
    public ushort? ProductId { get; set; }
    public string? Diagnostics { get; set; }
    public string? ExtraInfo { get; set; }

    public DateTimeOffset? LastSeenUtc { get; set; }
    public DateTimeOffset? LastBatteryUpdateUtc { get; set; }
    public bool IsHidden { get; set; }
    public bool IsPinnedToTray { get; set; }
    public bool ShowInHud { get; set; } = true;
    public int? CustomLowBatteryThreshold { get; set; }
    public bool NotificationsMuted { get; set; }

    /// <summary>Приблизительная оценка оставшегося времени работы (ч) на основе реальной истории разряда.</summary>
    public double? EstimatedRemainingHours { get; set; }

    /// <summary>Скорость разряда (%/ч) на основе реальной истории разряда.</summary>
    public double? DrainRatePercentPerHour { get; set; }

    public int EffectiveLowThreshold(int globalThreshold) =>
        CustomLowBatteryThreshold.HasValue
            ? Math.Clamp(CustomLowBatteryThreshold.Value, 5, 50)
            : Math.Clamp(globalThreshold, 5, 50);

    /// <summary>Уровень, который можно показывать в карточке: текущий или последний известный.</summary>
    public int? DisplayPercentage => BatteryPercentage ?? LastKnownPercentage;

    public bool HasLiveBattery => IsConnected && (BatteryPercentage.HasValue || LevelCategory != BatteryLevelCategory.Unknown);
    public bool HasAnyBatteryData => BatteryPercentage.HasValue || LastKnownPercentage.HasValue || LevelCategory != BatteryLevelCategory.Unknown;
    public bool IsCharging => ChargingState is ChargingState.Charging or ChargingState.Wired;
    public bool IsLowBattery(int threshold)
    {
        int effective = EffectiveLowThreshold(threshold);
        return IsConnected &&
               !IsCharging &&
               ChargingState != ChargingState.Full &&
               ((BatteryPercentage.HasValue && BatteryPercentage.Value <= effective) ||
                (!BatteryPercentage.HasValue && LevelCategory is BatteryLevelCategory.Empty or BatteryLevelCategory.Low));
    }
}
