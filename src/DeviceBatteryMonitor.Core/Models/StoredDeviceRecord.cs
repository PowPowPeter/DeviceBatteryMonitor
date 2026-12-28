namespace DeviceBatteryMonitor.Core.Models;

public sealed class StoredDeviceRecord
{
    public required string Id { get; set; }
    public string OriginalName { get; set; } = string.Empty;
    public string? CustomName { get; set; }
    public string? Manufacturer { get; set; }
    public DeviceCategory AutoCategory { get; set; } = DeviceCategory.Unknown;
    public DeviceCategory? CustomCategory { get; set; }
    public ConnectionKind ConnectionKind { get; set; } = ConnectionKind.Unknown;
    public int? LastKnownPercentage { get; set; }
    public BatteryLevelCategory LastKnownLevelCategory { get; set; } = BatteryLevelCategory.Unknown;
    public ChargingState LastChargingState { get; set; } = ChargingState.Unknown;
    public BatteryDataSource LastSource { get; set; } = BatteryDataSource.None;
    public string? BluetoothAddress { get; set; }
    public ushort? VendorId { get; set; }
    public ushort? ProductId { get; set; }
    public string? ExtraInfo { get; set; }
    public DateTimeOffset? LastSeenUtc { get; set; }
    public DateTimeOffset? LastBatteryUpdateUtc { get; set; }
    public bool IsHidden { get; set; }
    public bool ShowInHud { get; set; } = true;
    public bool ShowInTrayPanel { get; set; } = true;
    public bool ShowInCompactPanel { get; set; } = true;
    public int SortOrder { get; set; } = 0;
    public int? CustomWarningThreshold { get; set; }
    public int? CustomLowBatteryThreshold { get; set; }
    public int? CustomCriticalThreshold { get; set; }
    public bool NotificationsMuted { get; set; }
    public string? CustomIconColorHex { get; set; }
    public string? CustomBatteryColorHex { get; set; }
    public string? CustomGoodColorHex { get; set; }
    public string? CustomMediumColorHex { get; set; }
    public string? CustomLowZoneColorHex { get; set; }
    public string? CustomCriticalColorHex { get; set; }
}
