namespace DeviceBatteryMonitor.Core.Models;

/// <summary>
/// Профиль конфигурации устройства и интерфейса (Multi-device profiles: например, «По умолчанию», «Работа», «Игры»).
/// </summary>
public sealed class DeviceProfile
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public AccentPreset AccentPreset { get; set; } = AccentPreset.Sky;
    public int RefreshIntervalSeconds { get; set; } = 30;
    public bool GamingModeEnabled { get; set; }
    public bool PowerSaverMode { get; set; }
    public bool HudEnabled { get; set; }
    public List<string> HiddenDeviceIds { get; set; } = [];
    public List<string> ExcludedHudDeviceIds { get; set; } = [];

    public override string ToString() => Name;
}
