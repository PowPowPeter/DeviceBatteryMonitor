namespace DeviceBatteryMonitor.Core.Models;

public sealed class BatteryHistoryPoint
{
    public DateTimeOffset TimestampUtc { get; set; }
    public int Percentage { get; set; }
    public ChargingState ChargingState { get; set; } = ChargingState.Unknown;
}

public sealed class ConnectionEventRecord
{
    public DateTimeOffset TimestampUtc { get; set; }
    public bool IsConnected { get; set; }
    public int? BatteryPercentage { get; set; }
}

public sealed class DeviceHistoryLog
{
    public required string DeviceId { get; set; }
    public string DeviceName { get; set; } = string.Empty;
    public List<BatteryHistoryPoint> Points { get; set; } = [];
    public List<ConnectionEventRecord> Events { get; set; } = [];
}

public sealed class BatteryRuntimeEstimate
{
    public bool IsReliable { get; init; }
    public TimeSpan? EstimatedRemaining { get; init; }
    public double? DrainRatePercentPerHour { get; init; }
    public int SampleCount { get; init; }
    public TimeSpan? WindowDuration { get; init; }
    public string ReasonCode { get; init; } = "insufficient_data";
}

public sealed class BackupBundle
{
    public int FormatVersion { get; set; } = 1;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string AppVersion { get; set; } = "2.0.0";
    public AppSettings Settings { get; set; } = new();
    public List<StoredDeviceRecord> Devices { get; set; } = [];
    public List<DeviceHistoryLog> History { get; set; } = [];
}
