namespace DeviceBatteryMonitor.Core.Models;

public sealed class AppSettings
{
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public AppLanguage Language { get; set; } = AppLanguage.Ru;
    public AccentPreset AccentPreset { get; set; } = AccentPreset.Sky;
    public CornerRadiusLevel CornerRadiusLevel { get; set; } = CornerRadiusLevel.Rounded;
    public bool AnimationsEnabled { get; set; } = true;
    public bool SidebarCollapsed { get; set; } = false;
    public CardDensity CardDensity { get; set; } = CardDensity.Comfortable;
    public bool ShowCardProgressBar { get; set; } = true;
    public bool ShowCardSource { get; set; } = true;
    public bool ShowCardRuntimeEstimate { get; set; } = true;

    public int RefreshIntervalSeconds { get; set; } = 30;

    // 3-tier smart notifications: 30% warning, 20% low, 10% critical
    public bool NotifyOnWarningBattery { get; set; } = true;
    public int WarningBatteryThreshold { get; set; } = 30;
    public bool NotifyOnLowBattery { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20;
    public bool NotifyOnCriticalBattery { get; set; } = true;
    public int CriticalBatteryThreshold { get; set; } = 10;

    public bool NotifyOnFullCharge { get; set; } = false;
    public bool NotifyOnConnectionChange { get; set; } = true;
    public bool NotifyOnDataUnavailable { get; set; } = false;
    public bool NotifyOnConnectionError { get; set; } = false;
    public bool UseCustomToastNotifications { get; set; } = true;

    public bool StartWithWindows { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool ShowDevicesWithoutBattery { get; set; } = true;
    public bool ShowDisconnectedDevices { get; set; } = true;
    public bool UseCardGridView { get; set; } = false;
    public string? PinnedTrayDeviceId { get; set; }

    // Floating HUD widget
    public bool HudEnabled { get; set; } = false;
    public bool HudMiniMode { get; set; } = false;
    public bool HudTopmost { get; set; } = true;
    public double HudOpacity { get; set; } = 0.92;
    public double HudScale { get; set; } = 1.0;
    public double? HudLeft { get; set; }
    public double? HudTop { get; set; }
    public string HudHotkey { get; set; } = "Ctrl+Alt+B";

    // Gaming & Power Saver Modes
    public bool GamingModeEnabled { get; set; } = false;
    public int GamingModeRefreshIntervalSeconds { get; set; } = 120;
    public bool PowerSaverMode { get; set; } = false;
    public int PowerSaverRefreshIntervalSeconds { get; set; } = 180;

    // Multi-device Profiles
    public string ActiveProfileId { get; set; } = "default";
    public List<DeviceProfile> Profiles { get; set; } = [];

    // Updates
    public bool AutoCheckUpdates { get; set; } = false;
    public string? UpdateFeedUrl { get; set; }
    public DateTimeOffset? LastUpdateCheckUtc { get; set; }

    // Window bounds
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }
}
