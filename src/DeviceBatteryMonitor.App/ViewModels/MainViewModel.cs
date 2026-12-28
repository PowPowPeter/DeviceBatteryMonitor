using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using DeviceBatteryMonitor.DesignSystem.Controls;

namespace DeviceBatteryMonitor.App.ViewModels;

public enum DeviceFilterTab
{
    All = 0,
    Connected = 1,
    Disconnected = 2
}

public enum NavSection
{
    Home = 0,
    Analytics = 1,
    Widgets = 2,
    Diagnostics = 3,
    Settings = 4,
    Gaming = 5
}

public enum SettingsTab
{
    Personalization = 0,
    Notifications = 1,
    System = 2,
    Updates = 3
}

public sealed class ConnectionEventViewItem
{
    public required string TimestampText { get; init; }
    public required string StatusText { get; init; }
    public required string BatteryText { get; init; }
    public required bool IsConnected { get; init; }
}

public sealed class MainViewModel : ObservableObject
{
    public const string CurrentAppVersion = "2.0.0";

    private readonly BatteryMonitorService _monitor;
    private readonly ThemeService _theme;
    private readonly LocalizationService _loc;
    private readonly StartupService _startup;
    private readonly Win32NotificationService _notifications;
    private readonly ISettingsStore _store;
    private readonly Func<SmartBuyDiagnosticsReport?, CancellationToken, Task<SmartBuyDiagnosticsReport>>? _runSmartBuyDiagnostics;

    private readonly Dictionary<string, DeviceCardViewModel> _cardCache = new(StringComparer.OrdinalIgnoreCase);

    private NavSection _activeSection = NavSection.Home;
    private SettingsTab _activeSettingsTab = SettingsTab.Personalization;
    private HistoryTimeRange _activeHistoryRange = HistoryTimeRange.All;
    private bool _showHiddenDevices;
    private int _hiddenCount;
    private int _chargingCount;
    private string _selectedLastPointTimeText = "—";
    private DeviceFilterTab _activeFilter = DeviceFilterTab.All;
    private DeviceCategory? _categoryFilter;
    private DeviceCardViewModel? _selectedDevice;
    private bool _updatingHistoryOptions;
    private string? _selectedHistoryDeviceId;
    private SelectOption<string>? _selectedHistoryDeviceOption;
    private IReadOnlyList<BatteryHistoryPoint> _selectedHistoryPoints = [];
    private string _selectedDrainRateText = "—";
    private string _selectedRuntimeText = "—";
    private int _selectedSampleCount;
    private bool _isRefreshing;
    private bool _isCheckingUpdates;
    private string _lastRefreshLabel = "...";
    private int _connectedCount;
    private int _lowBatteryCount;
    private int _withBatteryCount;
    private string _averageBatteryText = "—";
    private int? _lowestBatteryPct;
    private string _lowestBatteryDeviceName = "—";
    private string _updateStatusText = string.Empty;
    private string _updateNotesText = string.Empty;
    private GitHubReleaseInfo? _availableRelease;
    private string? _latestVersionText;
    private string _hotkeyStatusText = string.Empty;

    public event EventHandler<GitHubReleaseInfo>? UpdateNotificationRequested;
    public event EventHandler<GitHubReleaseInfo>? OpenUpdateWindowRequested;
    public event EventHandler<DeviceCardViewModel>? OpenCustomizationRequested;

    public AppSettings Settings => _monitor.Settings;

    public ObservableCollection<string> UpdateHistoryItems { get; } = [];
    public IReadOnlyList<SelectOption<UpdateCheckFrequency>> UpdateFrequencyOptions { get; } =
    [
        new(UpdateCheckFrequency.Daily, "Каждый день"),
        new(UpdateCheckFrequency.Every3Days, "Каждые 3 дня"),
        new(UpdateCheckFrequency.Weekly, "Раз в неделю"),
        new(UpdateCheckFrequency.Manual, "Вручную")
    ];

    public ObservableCollection<DeviceCardViewModel> FilteredDevices { get; } = [];
    public ObservableCollection<DeviceCardViewModel> ConnectedTrayDevices { get; } = [];
    public ObservableCollection<DeviceCardViewModel> HudDevices { get; } = [];
    public ObservableCollection<DeviceCardViewModel> AllKnownDevices { get; } = [];
    public ObservableCollection<string> DiagnosticLogs { get; } = [];
    public ObservableCollection<DeviceProfile> Profiles { get; } = [];
    public ObservableCollection<SelectOption<string>> HistoryDeviceOptions { get; } = [];
    public ObservableCollection<ConnectionEventViewItem> SelectedHistoryEvents { get; } = [];

    public IReadOnlyList<SelectOption<int>> RefreshIntervalOptions { get; } =
    [
        new(15, "15 s"),
        new(30, "30 s"),
        new(60, "1 min"),
        new(120, "2 min"),
        new(300, "5 min")
    ];

    public IReadOnlyList<SelectOption<int>> GamingIntervalOptions { get; } =
    [
        new(60, "1 min"),
        new(120, "2 min"),
        new(300, "5 min"),
        new(600, "10 min")
    ];

    public IReadOnlyList<SelectOption<AppThemeMode>> ThemeOptions { get; } =
    [
        new(AppThemeMode.Dark, "Dark / Тёмная"),
        new(AppThemeMode.Light, "Light / Светлая"),
        new(AppThemeMode.System, "System / Система")
    ];

    public IReadOnlyList<SelectOption<AppLanguage>> LanguageOptions { get; } =
    [
        new(AppLanguage.Ru, "Русский"),
        new(AppLanguage.En, "English"),
        new(AppLanguage.De, "Deutsch")
    ];

    public IReadOnlyList<SelectOption<AccentPreset>> AccentOptions { get; } =
    [
        new(AccentPreset.Sky, "Sky Blue"),
        new(AccentPreset.Emerald, "Emerald"),
        new(AccentPreset.Violet, "Violet"),
        new(AccentPreset.Amber, "Amber"),
        new(AccentPreset.Rose, "Rose")
    ];

    public IReadOnlyList<SelectOption<CardDensity>> DensityOptions { get; } =
    [
        new(CardDensity.Comfortable, "Comfortable"),
        new(CardDensity.Compact, "Compact")
    ];

    public IReadOnlyList<SelectOption<CornerRadiusLevel>> RoundingOptions { get; } =
    [
        new(CornerRadiusLevel.Sharp, "Sharp (2 px)"),
        new(CornerRadiusLevel.Subtle, "Subtle (8 px)"),
        new(CornerRadiusLevel.Rounded, "Rounded (14 px)"),
        new(CornerRadiusLevel.Extra, "Extra (20 px)")
    ];

    public NavSection ActiveSection
    {
        get => _activeSection;
        set
        {
            if (SetProperty(ref _activeSection, value))
            {
                OnPropertyChanged(nameof(IsDashboardActive));
                OnPropertyChanged(nameof(IsAnalyticsActive));
                OnPropertyChanged(nameof(IsWidgetsActive));
                OnPropertyChanged(nameof(IsDiagnosticsActive));
                OnPropertyChanged(nameof(IsGamingActive));
                OnPropertyChanged(nameof(IsSettingsActive));
                if (value == NavSection.Analytics)
                {
                    RefreshHistoryDeviceOptions();
                    RefreshAnalyticsView();
                }
            }
        }
    }

    public bool IsDashboardActive { get => ActiveSection == NavSection.Home; set { if (value) ActiveSection = NavSection.Home; } }
    public bool IsAnalyticsActive { get => ActiveSection == NavSection.Analytics; set { if (value) ActiveSection = NavSection.Analytics; } }
    public bool IsWidgetsActive { get => ActiveSection == NavSection.Widgets; set { if (value) ActiveSection = NavSection.Widgets; } }
    public bool IsDiagnosticsActive { get => ActiveSection == NavSection.Diagnostics; set { if (value) ActiveSection = NavSection.Diagnostics; } }
    public bool IsGamingActive { get => ActiveSection == NavSection.Gaming; set { if (value) ActiveSection = NavSection.Gaming; } }
    public bool IsSettingsActive { get => ActiveSection == NavSection.Settings; set { if (value) ActiveSection = NavSection.Settings; } }

    public SettingsTab ActiveSettingsTab
    {
        get => _activeSettingsTab;
        set
        {
            if (SetProperty(ref _activeSettingsTab, value))
            {
                OnPropertyChanged(nameof(IsSetTabPersonalization));
                OnPropertyChanged(nameof(IsSetTabNotifications));
                OnPropertyChanged(nameof(IsSetTabSystem));
                OnPropertyChanged(nameof(IsSetTabUpdates));
            }
        }
    }

    public bool IsSetTabPersonalization { get => ActiveSettingsTab == SettingsTab.Personalization; set { if (value) ActiveSettingsTab = SettingsTab.Personalization; } }
    public bool IsSetTabNotifications { get => ActiveSettingsTab == SettingsTab.Notifications; set { if (value) ActiveSettingsTab = SettingsTab.Notifications; } }
    public bool IsSetTabSystem { get => ActiveSettingsTab == SettingsTab.System; set { if (value) ActiveSettingsTab = SettingsTab.System; } }
    public bool IsSetTabUpdates { get => ActiveSettingsTab == SettingsTab.Updates; set { if (value) ActiveSettingsTab = SettingsTab.Updates; } }

    public HistoryTimeRange ActiveHistoryRange
    {
        get => _activeHistoryRange;
        set
        {
            if (SetProperty(ref _activeHistoryRange, value))
            {
                OnPropertyChanged(nameof(IsRangeDay));
                OnPropertyChanged(nameof(IsRangeWeek));
                OnPropertyChanged(nameof(IsRangeMonth));
                OnPropertyChanged(nameof(IsRangeAll));
                RefreshAnalyticsView();
            }
        }
    }

    public bool IsRangeDay => ActiveHistoryRange == HistoryTimeRange.Day;
    public bool IsRangeWeek => ActiveHistoryRange == HistoryTimeRange.Week;
    public bool IsRangeMonth => ActiveHistoryRange == HistoryTimeRange.Month;
    public bool IsRangeAll => ActiveHistoryRange == HistoryTimeRange.All;

    public string SelectedLastPointTimeText { get => _selectedLastPointTimeText; private set => SetProperty(ref _selectedLastPointTimeText, value); }
    public int HiddenCount { get => _hiddenCount; private set => SetProperty(ref _hiddenCount, value); }
    public int ChargingCount { get => _chargingCount; private set => SetProperty(ref _chargingCount, value); }

    public bool ShowHiddenDevices
    {
        get => _showHiddenDevices;
        set { if (SetProperty(ref _showHiddenDevices, value)) RebuildFilteredView(); }
    }

    public bool SidebarCollapsed
    {
        get => _monitor.Settings.SidebarCollapsed;
        set { _monitor.UpdateSettings(s => s.SidebarCollapsed = value); OnPropertyChanged(); OnPropertyChanged(nameof(SidebarExpanded)); OnPropertyChanged(nameof(SidebarWidth)); }
    }

    public bool SidebarExpanded => !SidebarCollapsed;
    public GridLength SidebarWidth => new(SidebarCollapsed ? 68 : 234);

    public CornerRadiusLevel SelectedRounding
    {
        get => _monitor.Settings.CornerRadiusLevel;
        set
        {
            if (_monitor.Settings.CornerRadiusLevel == value) return;
            _monitor.UpdateSettings(s => s.CornerRadiusLevel = value);
            _theme.ApplyRounding(value);
            OnPropertyChanged();
        }
    }

    public bool AnimationsEnabled
    {
        get => _monitor.Settings.AnimationsEnabled;
        set
        {
            _monitor.UpdateSettings(s => s.AnimationsEnabled = value);
            _theme.ApplyTheme(_monitor.Settings.Theme, _monitor.Settings.AccentPreset, _monitor.Settings.CornerRadiusLevel, value && !_monitor.Settings.GamingModeEnabled);
            OnPropertyChanged();
        }
    }

    public double HudScale
    {
        get => _monitor.Settings.HudScale;
        set
        {
            double c = Math.Clamp(value, 0.80, 1.40);
            if (Math.Abs(_monitor.Settings.HudScale - c) < 0.01) return;
            _monitor.UpdateSettings(s => s.HudScale = c);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HudScalePercentText));
            HudStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string HudScalePercentText => $"{Math.Round(HudScale * 100):0}%";

    public bool NotifyOnDataUnavailable
    {
        get => _monitor.Settings.NotifyOnDataUnavailable;
        set { _monitor.UpdateSettings(s => s.NotifyOnDataUnavailable = value); OnPropertyChanged(); }
    }

    public bool NotifyOnConnectionError
    {
        get => _monitor.Settings.NotifyOnConnectionError;
        set { _monitor.UpdateSettings(s => s.NotifyOnConnectionError = value); OnPropertyChanged(); }
    }

    public DeviceFilterTab ActiveFilter
    {
        get => _activeFilter;
        set
        {
            if (SetProperty(ref _activeFilter, value))
            {
                OnPropertyChanged(nameof(IsFilterAll));
                OnPropertyChanged(nameof(IsFilterConnected));
                OnPropertyChanged(nameof(IsFilterDisconnected));
                RebuildFilteredView();
            }
        }
    }

    public bool IsFilterAll => ActiveFilter == DeviceFilterTab.All;
    public bool IsFilterConnected => ActiveFilter == DeviceFilterTab.Connected;
    public bool IsFilterDisconnected => ActiveFilter == DeviceFilterTab.Disconnected;

    public DeviceCategory? CategoryFilter
    {
        get => _categoryFilter;
        set
        {
            if (SetProperty(ref _categoryFilter, value))
                RebuildFilteredView();
        }
    }

    public DeviceCardViewModel? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (_selectedDevice is not null)
                _selectedDevice.IsSelected = false;

            if (SetProperty(ref _selectedDevice, value))
            {
                if (_selectedDevice is not null)
                    _selectedDevice.IsSelected = true;

                OnPropertyChanged(nameof(HasSelectedDevice));
            }
        }
    }

    public SelectOption<string>? SelectedHistoryDeviceOption
    {
        get => _selectedHistoryDeviceOption;
        set
        {
            if (_updatingHistoryOptions)
                return;
            if (SetProperty(ref _selectedHistoryDeviceOption, value))
            {
                _selectedHistoryDeviceId = value?.Key;
                OnPropertyChanged(nameof(SelectedHistoryDeviceId));
                RefreshAnalyticsView();
            }
        }
    }

    public string? SelectedHistoryDeviceId
    {
        get => _selectedHistoryDeviceId;
        set
        {
            if (_updatingHistoryOptions)
                return;
            if (SetProperty(ref _selectedHistoryDeviceId, value))
            {
                _selectedHistoryDeviceOption = HistoryDeviceOptions.FirstOrDefault(o => string.Equals(o.Key, value, StringComparison.OrdinalIgnoreCase));
                OnPropertyChanged(nameof(SelectedHistoryDeviceOption));
                RefreshAnalyticsView();
            }
        }
    }

    public IReadOnlyList<BatteryHistoryPoint> SelectedHistoryPoints
    {
        get => _selectedHistoryPoints;
        private set => SetProperty(ref _selectedHistoryPoints, value);
    }

    public string SelectedDrainRateText
    {
        get => _selectedDrainRateText;
        private set => SetProperty(ref _selectedDrainRateText, value);
    }

    public string SelectedRuntimeText
    {
        get => _selectedRuntimeText;
        private set => SetProperty(ref _selectedRuntimeText, value);
    }

    public int SelectedSampleCount
    {
        get => _selectedSampleCount;
        private set => SetProperty(ref _selectedSampleCount, value);
    }

    public bool HasNoHistoryEvents => SelectedHistoryEvents.Count == 0;
    public bool HasSelectedDevice => SelectedDevice is not null;

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set => SetProperty(ref _isRefreshing, value);
    }

    public string LastRefreshLabel
    {
        get => _lastRefreshLabel;
        private set => SetProperty(ref _lastRefreshLabel, value);
    }

    public int ConnectedCount { get => _connectedCount; private set => SetProperty(ref _connectedCount, value); }
    public int LowBatteryCount { get => _lowBatteryCount; private set => SetProperty(ref _lowBatteryCount, value); }
    public int WithBatteryCount { get => _withBatteryCount; private set => SetProperty(ref _withBatteryCount, value); }
    public string AverageBatteryText { get => _averageBatteryText; private set => SetProperty(ref _averageBatteryText, value); }
    public int? LowestBatteryPct { get => _lowestBatteryPct; private set => SetProperty(ref _lowestBatteryPct, value); }
    public string LowestBatteryDeviceName { get => _lowestBatteryDeviceName; private set => SetProperty(ref _lowestBatteryDeviceName, value); }
    public bool HasNoDevices => FilteredDevices.Count == 0;
    public bool IsDarkTheme => _theme.IsDarkActive;
    public bool IsPortableMode => _store.IsPortableMode;

    public string UpdateStatusText
    {
        get => _updateStatusText;
        private set => SetProperty(ref _updateStatusText, value);
    }

    public string UpdateNotesText
    {
        get => _updateNotesText;
        private set => SetProperty(ref _updateNotesText, value);
    }

    public bool HasUpdateAvailable => _availableRelease is not null;
    public GitHubReleaseInfo? AvailableRelease => _availableRelease;
    public string LatestVersionText => !string.IsNullOrWhiteSpace(_latestVersionText)
        ? $"v{_latestVersionText}"
        : (!string.IsNullOrWhiteSpace(_monitor.Settings.LastKnownLatestVersion) ? $"v{_monitor.Settings.LastKnownLatestVersion}" : "—");
    public bool HasPendingUpdateDownload => _availableRelease?.SelectedAsset is not null;
    public bool HasRollbackBackup => UpdateCheckService.HasRollbackBackup(_store.StorageDirectory);
    public string RollbackVersionText => UpdateCheckService.GetRollbackVersion(_store.StorageDirectory) ?? "—";

    public string ActiveProfileId
    {
        get => _monitor.Settings.ActiveProfileId;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || _monitor.Settings.ActiveProfileId == value) return;
            ApplyProfile(value);
        }
    }

    public bool UseCardGridView
    {
        get => _monitor.Settings.UseCardGridView;
        set
        {
            if (_monitor.Settings.UseCardGridView == value) return;
            _monitor.UpdateSettings(s => s.UseCardGridView = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(UseCardListView));
        }
    }

    public bool UseCardListView => !UseCardGridView;

    public bool TrayCompactMode
    {
        get => _monitor.Settings.TrayCompactMode;
        set
        {
            if (_monitor.Settings.TrayCompactMode == value) return;
            _monitor.UpdateSettings(s => s.TrayCompactMode = value);
            OnPropertyChanged();
        }
    }

    public bool TrayHideDisconnected
    {
        get => _monitor.Settings.TrayHideDisconnected;
        set
        {
            if (_monitor.Settings.TrayHideDisconnected == value) return;
            _monitor.UpdateSettings(s => s.TrayHideDisconnected = value);
            OnPropertyChanged();
            UpdateSummary();
        }
    }

    public bool AnalyticsShowDrainRate
    {
        get => _monitor.Settings.AnalyticsShowDrainRate;
        set
        {
            if (_monitor.Settings.AnalyticsShowDrainRate == value) return;
            _monitor.UpdateSettings(s => s.AnalyticsShowDrainRate = value);
            OnPropertyChanged();
        }
    }

    public bool AnalyticsShowRuntime
    {
        get => _monitor.Settings.AnalyticsShowRuntime;
        set
        {
            if (_monitor.Settings.AnalyticsShowRuntime == value) return;
            _monitor.UpdateSettings(s => s.AnalyticsShowRuntime = value);
            OnPropertyChanged();
        }
    }

    public bool AnalyticsShowEvents
    {
        get => _monitor.Settings.AnalyticsShowEvents;
        set
        {
            if (_monitor.Settings.AnalyticsShowEvents == value) return;
            _monitor.UpdateSettings(s => s.AnalyticsShowEvents = value);
            OnPropertyChanged();
        }
    }

    public bool AnalyticsShowGridLines
    {
        get => _monitor.Settings.AnalyticsShowGridLines;
        set
        {
            if (_monitor.Settings.AnalyticsShowGridLines == value) return;
            _monitor.UpdateSettings(s => s.AnalyticsShowGridLines = value);
            OnPropertyChanged();
        }
    }

    public HistoryTimeRange DefaultAnalyticsRange
    {
        get => _monitor.Settings.DefaultAnalyticsRange;
        set
        {
            if (_monitor.Settings.DefaultAnalyticsRange == value) return;
            _monitor.UpdateSettings(s => s.DefaultAnalyticsRange = value);
            OnPropertyChanged();
            ActiveHistoryRange = value;
        }
    }

    public bool NotifyOnWarningBattery
    {
        get => _monitor.Settings.NotifyOnWarningBattery;
        set { _monitor.UpdateSettings(s => s.NotifyOnWarningBattery = value); OnPropertyChanged(); }
    }

    public int WarningBatteryThreshold
    {
        get => _monitor.Settings.WarningBatteryThreshold;
        set
        {
            int c = Math.Clamp(value, 10, 80);
            if (_monitor.Settings.WarningBatteryThreshold == c) return;
            _monitor.UpdateSettings(s => s.WarningBatteryThreshold = c);
            OnPropertyChanged();
            RefreshCardTheme();
            UpdateSummary();
        }
    }

    public bool NotifyOnCriticalBattery
    {
        get => _monitor.Settings.NotifyOnCriticalBattery;
        set { _monitor.UpdateSettings(s => s.NotifyOnCriticalBattery = value); OnPropertyChanged(); }
    }

    public int CriticalBatteryThreshold
    {
        get => _monitor.Settings.CriticalBatteryThreshold;
        set
        {
            int c = Math.Clamp(value, 5, 30);
            if (_monitor.Settings.CriticalBatteryThreshold == c) return;
            _monitor.UpdateSettings(s => s.CriticalBatteryThreshold = c);
            OnPropertyChanged();
            RefreshCardTheme();
            UpdateSummary();
        }
    }

    public bool UseCustomToastNotifications
    {
        get => _monitor.Settings.UseCustomToastNotifications;
        set { _monitor.UpdateSettings(s => s.UseCustomToastNotifications = value); OnPropertyChanged(); }
    }

    public bool PowerSaverMode
    {
        get => _monitor.Settings.PowerSaverMode;
        set
        {
            if (_monitor.Settings.PowerSaverMode == value) return;
            _monitor.UpdateSettings(s => s.PowerSaverMode = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectivePollingIntervalSeconds));
        }
    }

    public string HotkeyStatusText
    {
        get => _hotkeyStatusText;
        set => SetProperty(ref _hotkeyStatusText, value);
    }

    // ==================== Settings ====================

    public AppThemeMode SelectedTheme
    {
        get => _monitor.Settings.Theme;
        set
        {
            if (_monitor.Settings.Theme == value) return;
            _monitor.UpdateSettings(s => s.Theme = value);
            _theme.ApplyTheme(value, _monitor.Settings.AccentPreset);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDarkTheme));
        }
    }

    public AccentPreset SelectedAccent
    {
        get => _monitor.Settings.AccentPreset;
        set
        {
            if (_monitor.Settings.AccentPreset == value) return;
            _monitor.UpdateSettings(s => s.AccentPreset = value);
            _theme.ApplyAccent(value);
            OnPropertyChanged();
        }
    }

    public AppLanguage SelectedLanguage
    {
        get => _monitor.Settings.Language;
        set
        {
            if (_monitor.Settings.Language == value) return;
            _monitor.UpdateSettings(s => s.Language = value);
            _loc.ApplyLanguage(value);
            OnPropertyChanged();
            RefreshCardTheme();
            UpdateSummary();
            RefreshAnalyticsView();
            RefreshUpdateHistoryUi();
            UpdateLastRefreshLabel(_monitor.LastUpdatedUtc);
        }
    }

    public CardDensity SelectedCardDensity
    {
        get => _monitor.Settings.CardDensity;
        set
        {
            if (_monitor.Settings.CardDensity == value) return;
            _monitor.UpdateSettings(s => s.CardDensity = value);
            OnPropertyChanged();
            RefreshCardTheme();
        }
    }

    public bool ShowCardProgressBar
    {
        get => _monitor.Settings.ShowCardProgressBar;
        set { _monitor.UpdateSettings(s => s.ShowCardProgressBar = value); OnPropertyChanged(); RefreshCardTheme(); }
    }

    public bool ShowCardSource
    {
        get => _monitor.Settings.ShowCardSource;
        set { _monitor.UpdateSettings(s => s.ShowCardSource = value); OnPropertyChanged(); RefreshCardTheme(); }
    }

    public bool ShowCardRuntimeEstimate
    {
        get => _monitor.Settings.ShowCardRuntimeEstimate;
        set { _monitor.UpdateSettings(s => s.ShowCardRuntimeEstimate = value); OnPropertyChanged(); RefreshCardTheme(); }
    }

    public int RefreshIntervalSeconds
    {
        get => _monitor.Settings.RefreshIntervalSeconds;
        set
        {
            if (_monitor.Settings.RefreshIntervalSeconds == value) return;
            _monitor.UpdateSettings(s => s.RefreshIntervalSeconds = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectivePollingIntervalSeconds));
        }
    }

    public int GamingModeRefreshIntervalSeconds
    {
        get => _monitor.Settings.GamingModeRefreshIntervalSeconds;
        set
        {
            if (_monitor.Settings.GamingModeRefreshIntervalSeconds == value) return;
            _monitor.UpdateSettings(s => s.GamingModeRefreshIntervalSeconds = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectivePollingIntervalSeconds));
        }
    }

    public int EffectivePollingIntervalSeconds => _monitor.GetEffectivePollingIntervalSeconds();

    public bool GamingModeEnabled
    {
        get => _monitor.Settings.GamingModeEnabled;
        set
        {
            if (_monitor.Settings.GamingModeEnabled == value) return;
            _monitor.UpdateSettings(s => s.GamingModeEnabled = value);
            DbmBatteryRing.GlobalAnimationsEnabled = _monitor.Settings.AnimationsEnabled && !value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectivePollingIntervalSeconds));
            if (value) ActiveSection = NavSection.Gaming;
        }
    }

    public bool HudEnabled
    {
        get => _monitor.Settings.HudEnabled;
        set
        {
            if (_monitor.Settings.HudEnabled == value) return;
            _monitor.UpdateSettings(s => s.HudEnabled = value);
            OnPropertyChanged();
            HudStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool HudMiniMode
    {
        get => _monitor.Settings.HudMiniMode;
        set
        {
            if (_monitor.Settings.HudMiniMode == value) return;
            _monitor.UpdateSettings(s => s.HudMiniMode = value);
            OnPropertyChanged();
            HudStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool HudTopmost
    {
        get => _monitor.Settings.HudTopmost;
        set
        {
            if (_monitor.Settings.HudTopmost == value) return;
            _monitor.UpdateSettings(s => s.HudTopmost = value);
            OnPropertyChanged();
            HudStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public double HudOpacity
    {
        get => _monitor.Settings.HudOpacity;
        set
        {
            double c = Math.Clamp(value, 0.40, 1.0);
            if (Math.Abs(_monitor.Settings.HudOpacity - c) < 0.005) return;
            _monitor.UpdateSettings(s => s.HudOpacity = c);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HudOpacityPercentText));
            HudStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string HudOpacityPercentText => $"{Math.Round(HudOpacity * 100):0}%";

    public string HudHotkey
    {
        get => _monitor.Settings.HudHotkey;
        set
        {
            string clean = string.IsNullOrWhiteSpace(value) ? "Ctrl+Alt+B" : value.Trim();
            _monitor.UpdateSettings(s => s.HudHotkey = clean);
            OnPropertyChanged();
            HotkeyChangeRequested?.Invoke(this, clean);
        }
    }

    public int LowBatteryThreshold
    {
        get => _monitor.Settings.LowBatteryThreshold;
        set
        {
            int clamped = Math.Clamp(value, 5, 50);
            if (_monitor.Settings.LowBatteryThreshold == clamped) return;
            _monitor.UpdateSettings(s => s.LowBatteryThreshold = clamped);
            OnPropertyChanged();
            RefreshCardTheme();
            UpdateSummary();
        }
    }

    public bool NotifyOnLowBattery
    {
        get => _monitor.Settings.NotifyOnLowBattery;
        set { _monitor.UpdateSettings(s => s.NotifyOnLowBattery = value); OnPropertyChanged(); }
    }

    public bool NotifyOnFullCharge
    {
        get => _monitor.Settings.NotifyOnFullCharge;
        set { _monitor.UpdateSettings(s => s.NotifyOnFullCharge = value); OnPropertyChanged(); }
    }

    public bool NotifyOnConnectionChange
    {
        get => _monitor.Settings.NotifyOnConnectionChange;
        set { _monitor.UpdateSettings(s => s.NotifyOnConnectionChange = value); OnPropertyChanged(); }
    }

    public bool StartWithWindows
    {
        get => _startup.IsEnabled();
        set
        {
            _startup.SetEnabled(value);
            _monitor.UpdateSettings(s => s.StartWithWindows = _startup.IsEnabled());
            OnPropertyChanged();
        }
    }

    public bool MinimizeToTrayOnClose
    {
        get => _monitor.Settings.MinimizeToTrayOnClose;
        set { _monitor.UpdateSettings(s => s.MinimizeToTrayOnClose = value); OnPropertyChanged(); }
    }

    public bool ShowDevicesWithoutBattery
    {
        get => _monitor.Settings.ShowDevicesWithoutBattery;
        set { _monitor.UpdateSettings(s => s.ShowDevicesWithoutBattery = value); OnPropertyChanged(); RebuildFilteredView(); }
    }

    public bool ShowDisconnectedDevices
    {
        get => _monitor.Settings.ShowDisconnectedDevices;
        set { _monitor.UpdateSettings(s => s.ShowDisconnectedDevices = value); OnPropertyChanged(); RebuildFilteredView(); }
    }

    public bool AutoCheckUpdates
    {
        get => _monitor.Settings.AutoCheckUpdates;
        set { _monitor.UpdateSettings(s => s.AutoCheckUpdates = value); OnPropertyChanged(); }
    }

    public UpdateCheckFrequency SelectedUpdateFrequency
    {
        get => _monitor.Settings.UpdateFrequency;
        set { _monitor.UpdateSettings(s => s.UpdateFrequency = value); OnPropertyChanged(); }
    }

    public bool NotifyOnUpdates
    {
        get => _monitor.Settings.NotifyOnUpdates;
        set { _monitor.UpdateSettings(s => s.NotifyOnUpdates = value); OnPropertyChanged(); }
    }

    public bool IncludePrereleases
    {
        get => _monitor.Settings.IncludePrereleases;
        set { _monitor.UpdateSettings(s => s.IncludePrereleases = value); OnPropertyChanged(); }
    }

    public string UpdateRepoSlug
    {
        get => $"{_monitor.Settings.UpdateRepoOwner ?? UpdateService.DefaultOwner}/{_monitor.Settings.UpdateRepoName ?? UpdateService.DefaultRepo}";
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var parts = value.Trim().Split('/', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 2 &&
                UpdateService.IsValidRepoSegment(parts[0]) &&
                UpdateService.IsValidRepoSegment(parts[1]))
            {
                _monitor.UpdateSettings(s =>
                {
                    s.UpdateRepoOwner = parts[0];
                    s.UpdateRepoName = parts[1];
                });
                OnPropertyChanged();
            }
        }
    }

    public string UpdateFeedUrl
    {
        get => _monitor.Settings.UpdateFeedUrl ?? string.Empty;
        set { _monitor.UpdateSettings(s => s.UpdateFeedUrl = string.IsNullOrWhiteSpace(value) ? null : value.Trim()); OnPropertyChanged(); }
    }

    public UpdateService CreateActiveUpdateService()
    {
        string owner = UpdateService.IsValidRepoSegment(_monitor.Settings.UpdateRepoOwner)
            ? _monitor.Settings.UpdateRepoOwner!
            : UpdateService.DefaultOwner;
        string repo = UpdateService.IsValidRepoSegment(_monitor.Settings.UpdateRepoName)
            ? _monitor.Settings.UpdateRepoName!
            : UpdateService.DefaultRepo;
        return new UpdateService(owner, repo);
    }

    public string StorageDirectory => _store.StorageDirectory;
    public string AppVersionText => $"v{CurrentAppVersion}";

    // Commands
    public ICommand ShowDashboardCommand { get; }
    public ICommand ShowAnalyticsCommand { get; }
    public ICommand ShowWidgetsCommand { get; }
    public ICommand ShowDiagnosticsCommand { get; }
    public ICommand ShowGamingCommand { get; }
    public ICommand ShowSettingsCommand { get; }
    public ICommand SetSettingsTabCommand { get; }
    public ICommand SetHistoryRangeCommand { get; }
    public ICommand ToggleSidebarCommand { get; }
    public ICommand ToggleHiddenDeviceCommand { get; }
    public ICommand ToggleHudDeviceCommand { get; }
    public ICommand RefreshDiagnosticsLogsCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand ToggleHudCommand { get; }
    public ICommand ToggleGamingModeCommand { get; }
    public ICommand SetFilterCommand { get; }
    public ICommand SelectCategoryCommand { get; }
    public ICommand SelectDeviceCommand { get; }
    public ICommand PinToTrayCommand { get; }
    public ICommand ForgetDeviceCommand { get; }
    public ICommand TestNotificationCommand { get; }
    public ICommand OpenSmartBuyDiagnosticsCommand { get; }
    public ICommand CheckUpdatesCommand { get; }
    public ICommand DownloadUpdateCommand { get; }
    public ICommand SetAccentCommand { get; }
    public ICommand ToggleCardViewCommand { get; }
    public ICommand SaveProfileCommand { get; }
    public ICommand OpenWindowsSettingsCommand { get; }
    public ICommand OpenCustomizationCommand { get; }

    public event EventHandler? OpenSmartBuyDiagnosticsRequested;
    public event EventHandler? HudStateChanged;
    public event EventHandler<string>? HotkeyChangeRequested;
    public event EventHandler<AlertNotification>? CustomToastRequested;

    public MainViewModel(
        BatteryMonitorService monitor,
        ThemeService theme,
        LocalizationService loc,
        StartupService startup,
        Win32NotificationService notifications,
        ISettingsStore store,
        Func<SmartBuyDiagnosticsReport?, CancellationToken, Task<SmartBuyDiagnosticsReport>>? runSmartBuyDiagnostics = null)
    {
        _monitor = monitor;
        _theme = theme;
        _loc = loc;
        _startup = startup;
        _notifications = notifications;
        _store = store;
        _runSmartBuyDiagnostics = runSmartBuyDiagnostics;
        _activeHistoryRange = _monitor.Settings.DefaultAnalyticsRange;
        RefreshUpdateHistoryUi();

        _monitor.AlertLocalizer = _loc.FormatAlert;

        ShowDashboardCommand = new RelayCommand(() => ActiveSection = NavSection.Home);
        ShowAnalyticsCommand = new RelayCommand(() => ActiveSection = NavSection.Analytics);
        ShowWidgetsCommand = new RelayCommand(() => ActiveSection = NavSection.Widgets);
        ShowDiagnosticsCommand = new RelayCommand(() => ActiveSection = NavSection.Diagnostics);
        ShowGamingCommand = new RelayCommand(() => ActiveSection = NavSection.Gaming);
        ShowSettingsCommand = new RelayCommand(() => ActiveSection = NavSection.Settings);
        SetSettingsTabCommand = new RelayCommand(p => { if (p is string s && Enum.TryParse<SettingsTab>(s, out var t)) ActiveSettingsTab = t; });
        SetHistoryRangeCommand = new RelayCommand(p => { if (p is string s && Enum.TryParse<HistoryTimeRange>(s, out var r)) ActiveHistoryRange = r; });
        ToggleSidebarCommand = new RelayCommand(() => SidebarCollapsed = !SidebarCollapsed);
        ToggleHiddenDeviceCommand = new RelayCommand(p => { if (p is DeviceCardViewModel c) _monitor.SetDeviceHidden(c.Id, !c.IsHidden); });
        ToggleHudDeviceCommand = new RelayCommand(p =>
        {
            if (p is DeviceCardViewModel c)
                _monitor.UpdateDevicePreferences(c.Id, c.Model.CustomName, c.Model.CustomCategory, c.Model.CustomLowBatteryThreshold, c.Model.NotificationsMuted, !c.Model.ShowInHud);
        });
        RefreshDiagnosticsLogsCommand = new RelayCommand(RefreshDiagnosticLogs);
        RefreshCommand = new RelayCommand(async () => await TriggerRefreshAsync());
        ToggleThemeCommand = new RelayCommand(() => SelectedTheme = _theme.IsDarkActive ? AppThemeMode.Light : AppThemeMode.Dark);
        ToggleHudCommand = new RelayCommand(() => HudEnabled = !HudEnabled);
        ToggleGamingModeCommand = new RelayCommand(() => GamingModeEnabled = !GamingModeEnabled);

        SetFilterCommand = new RelayCommand(p =>
        {
            if (p is string s && Enum.TryParse<DeviceFilterTab>(s, out var tab))
                ActiveFilter = tab;
        });

        SelectCategoryCommand = new RelayCommand(p =>
        {
            if (p is null || (p is string str && string.IsNullOrEmpty(str)))
                CategoryFilter = null;
            else if (p is string s && Enum.TryParse<DeviceCategory>(s, out var cat))
                CategoryFilter = CategoryFilter == cat ? null : cat;
        });

        SelectDeviceCommand = new RelayCommand(p =>
        {
            if (p is DeviceCardViewModel card)
                SelectedDevice = card;
        });

        PinToTrayCommand = new RelayCommand(p =>
        {
            if (p is DeviceCardViewModel card)
                _monitor.PinDeviceToTray(card.IsPinnedToTray ? null : card.Id);
        });

        ForgetDeviceCommand = new RelayCommand(p =>
        {
            if (p is DeviceCardViewModel card)
            {
                _monitor.ForgetDevice(card.Id);
                if (SelectedDevice?.Id == card.Id)
                    SelectedDevice = FilteredDevices.FirstOrDefault(c => !string.Equals(c.Id, card.Id, StringComparison.OrdinalIgnoreCase));
            }
        });

        TestNotificationCommand = new RelayCommand(() =>
        {
            var demoCat = SelectedDevice?.Category ?? DeviceCategory.Headphones;
            string demoName = SelectedDevice?.DisplayName ?? "Device Battery Monitor";
            int? demoPct = SelectedDevice?.Model.BatteryPercentage;
            if (UseCustomToastNotifications && CustomToastRequested is not null)
            {
                CustomToastRequested(this, new AlertNotification(
                    demoName,
                    _loc.CurrentLanguage switch
                    {
                        AppLanguage.En => $"Test notification · Thresholds: {WarningBatteryThreshold}% / {LowBatteryThreshold}% / {CriticalBatteryThreshold}%",
                        AppLanguage.De => $"Testbenachrichtigung · Schwellenwerte: {WarningBatteryThreshold}% / {LowBatteryThreshold}% / {CriticalBatteryThreshold}%",
                        _ => $"Тестовое уведомление · Пороги: {WarningBatteryThreshold}% / {LowBatteryThreshold}% / {CriticalBatteryThreshold}%"
                    },
                    false,
                    AlertKind.Connected,
                    demoName,
                    demoPct,
                    demoCat,
                    SelectedDevice?.Id ?? string.Empty));
            }
            else
            {
                _notifications.ShowNotification(
                    "Device Battery Monitor",
                    _loc.CurrentLanguage switch
                    {
                        AppLanguage.En => $"Test notification! Thresholds: {WarningBatteryThreshold}% / {LowBatteryThreshold}% / {CriticalBatteryThreshold}%.",
                        AppLanguage.De => $"Testbenachrichtigung! Schwellenwerte: {WarningBatteryThreshold}% / {LowBatteryThreshold}% / {CriticalBatteryThreshold}%.",
                        _ => $"Тестовое уведомление! Пороги: {WarningBatteryThreshold}% / {LowBatteryThreshold}% / {CriticalBatteryThreshold}%."
                    },
                    isWarning: false);
            }
        });

        OpenSmartBuyDiagnosticsCommand = new RelayCommand(() =>
            OpenSmartBuyDiagnosticsRequested?.Invoke(this, EventArgs.Empty));

        CheckUpdatesCommand = new RelayCommand(async () => await CheckForUpdatesAsync(isAutomatic: false));
        DownloadUpdateCommand = new RelayCommand(() =>
        {
            if (_availableRelease is not null)
                OpenUpdateWindowRequested?.Invoke(this, _availableRelease);
        });
        SetAccentCommand = new RelayCommand(p =>
        {
            if (p is string s && Enum.TryParse<AccentPreset>(s, out var preset))
                SelectedAccent = preset;
        });
        ToggleCardViewCommand = new RelayCommand(p =>
        {
            if (p is string s)
                UseCardGridView = string.Equals(s, "grid", StringComparison.OrdinalIgnoreCase);
            else
                UseCardGridView = !UseCardGridView;
        });
        SaveProfileCommand = new RelayCommand(SaveCurrentToActiveProfile);
        OpenWindowsSettingsCommand = new RelayCommand(p =>
        {
            var card = p as DeviceCardViewModel ?? SelectedDevice;
            if (card is null) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(card.WindowsSettingsUri)
                {
                    UseShellExecute = true
                });
            }
            catch { }
        });
        OpenCustomizationCommand = new RelayCommand(p =>
        {
            var card = p as DeviceCardViewModel ?? SelectedDevice;
            if (card is not null)
                OpenCustomizationRequested?.Invoke(this, card);
        });

        RefreshProfilesCollection();

        _monitor.DevicesUpdated += OnDevicesUpdated;
        _theme.ThemeChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsDarkTheme));
            RefreshCardTheme();
        };

        RefreshDiagnosticLogs();
        UpdateLastRefreshLabel(_monitor.LastUpdatedUtc);
        ApplyDevicesSnapshot(_monitor.CurrentDevices, _monitor.LastUpdatedUtc);
    }

    public async Task TriggerRefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try { await _monitor.RefreshNowAsync(); }
        finally { IsRefreshing = false; }
    }

    public async Task CheckForUpdatesAsync(bool isAutomatic = false)
    {
        if (_isCheckingUpdates)
            return;

        _isCheckingUpdates = true;
        try
        {
            if (!isAutomatic)
            {
                UpdateStatusText = _loc.CurrentLanguage switch
                {
                    AppLanguage.En => "Checking GitHub Releases...",
                    AppLanguage.De => "Prüfe GitHub Releases...",
                    _ => "Проверка GitHub Releases..."
                };
            }

            var svc = CreateActiveUpdateService();
            var result = await svc.CheckForUpdatesAsync(CurrentAppVersion, _monitor.Settings.IncludePrereleases);
            var now = DateTimeOffset.UtcNow;

            _monitor.UpdateSettings(s =>
            {
                s.LastUpdateCheckUtc = now;
                if (result.Release is not null)
                    s.LastKnownLatestVersion = result.Release.Version;
            });

            _latestVersionText = result.Release?.Version;
            if (result.Status == GitHubUpdateStatus.UpdateAvailable && result.Release is not null)
            {
                _availableRelease = result.Release;
                UpdateNotesText = result.Release.Body ?? string.Empty;
                RecordUpdateHistory(result.Release.Version, "available", $"Release {result.Release.TagName}");

                if (isAutomatic && UpdateService.ShouldNotify(_monitor.Settings, result.Release.Version, now))
                {
                    _monitor.UpdateSettings(s => s.LastNotifiedUpdateVersion = result.Release.Version);
                    UpdateNotificationRequested?.Invoke(this, result.Release);
                }
            }
            else if (result.Status == GitHubUpdateStatus.UpToDate)
            {
                _availableRelease = null;
                UpdateNotesText = string.Empty;
                if (!isAutomatic)
                    RecordUpdateHistory(result.Release?.Version ?? CurrentAppVersion, "up_to_date");
            }
            else
            {
                RecordUpdateHistory(CurrentAppVersion, "error", result.ErrorMessage);
            }

            OnPropertyChanged(nameof(HasUpdateAvailable));
            OnPropertyChanged(nameof(AvailableRelease));
            OnPropertyChanged(nameof(LatestVersionText));
            OnPropertyChanged(nameof(HasPendingUpdateDownload));
            OnPropertyChanged(nameof(HasRollbackBackup));
            OnPropertyChanged(nameof(RollbackVersionText));

            UpdateStatusText = result.Status switch
            {
                GitHubUpdateStatus.UpToDate => _loc.CurrentLanguage switch
                {
                    AppLanguage.En => $"Up to date (v{result.CurrentVersion}).",
                    AppLanguage.De => $"Aktuell (v{result.CurrentVersion}).",
                    _ => $"Установлена актуальная версия (v{result.CurrentVersion})."
                },
                GitHubUpdateStatus.UpdateAvailable => _loc.CurrentLanguage switch
                {
                    AppLanguage.En => $"Update available: v{result.Release?.Version}",
                    AppLanguage.De => $"Update verfügbar: v{result.Release?.Version}",
                    _ => $"Доступна новая версия: v{result.Release?.Version}"
                },
                GitHubUpdateStatus.RateLimited => result.ErrorMessage ?? "GitHub API rate limit exceeded.",
                GitHubUpdateStatus.NetworkError => result.ErrorMessage ?? "Network error.",
                _ => result.ErrorMessage ?? "Update check error."
            };
        }
        finally
        {
            _isCheckingUpdates = false;
        }
    }

    public void SnoozeUpdate(string version)
    {
        _monitor.UpdateSettings(s =>
        {
            s.SnoozedUpdateVersion = version;
            s.SnoozedUpdateUntilUtc = DateTimeOffset.UtcNow.AddHours(24);
        });
        RecordUpdateHistory(version, "snoozed", "24h");
    }

    public void RecordUpdateHistory(string version, string action, string? details = null)
    {
        _monitor.UpdateSettings(s =>
        {
            s.UpdateHistory.Insert(0, new UpdateHistoryEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Version = version,
                Action = action,
                Details = details
            });
            if (s.UpdateHistory.Count > 25)
                s.UpdateHistory.RemoveRange(25, s.UpdateHistory.Count - 25);
        });
        RefreshUpdateHistoryUi();
    }

    private void RefreshUpdateHistoryUi()
    {
        var lang = _loc.CurrentLanguage;
        UpdateHistoryItems.Clear();
        foreach (var h in _monitor.Settings.UpdateHistory.Take(12))
        {
            string label = h.Action switch
            {
                "available" => lang switch { AppLanguage.En => "Available", AppLanguage.De => "Verfügbar", _ => "Найдена" },
                "up_to_date" => lang switch { AppLanguage.En => "Up to date", AppLanguage.De => "Aktuell", _ => "Актуальна" },
                "downloaded" => lang switch { AppLanguage.En => "Downloaded", AppLanguage.De => "Heruntergeladen", _ => "Загружена" },
                "installing" => lang switch { AppLanguage.En => "Installing", AppLanguage.De => "Installation", _ => "Установка" },
                "snoozed" => lang switch { AppLanguage.En => "Snoozed", AppLanguage.De => "Später erinnern", _ => "Отложена" },
                "integrity_failed" => lang switch { AppLanguage.En => "SHA-256 mismatch", AppLanguage.De => "SHA-256-Fehler", _ => "Ошибка SHA-256" },
                _ => lang switch { AppLanguage.En => "Error", AppLanguage.De => "Fehler", _ => "Ошибка" }
            };
            string extra = string.IsNullOrWhiteSpace(h.Details) ? "" : $" · {h.Details}";
            UpdateHistoryItems.Add($"{h.TimestampUtc.ToLocalTime():dd.MM.yyyy HH:mm}  ·  v{h.Version}  ·  {label}{extra}");
        }
    }

    public Task DownloadPendingUpdateAsync()
    {
        if (_availableRelease is not null)
            OpenUpdateWindowRequested?.Invoke(this, _availableRelease);
        return Task.CompletedTask;
    }

    public void RefreshProfilesCollection()
    {
        Profiles.Clear();
        foreach (var p in _monitor.Settings.Profiles)
            Profiles.Add(p);
        OnPropertyChanged(nameof(ActiveProfileId));
    }

    public void ApplyProfile(string profileId)
    {
        var profile = _monitor.Settings.Profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null) return;

        _monitor.UpdateSettings(s =>
        {
            s.ActiveProfileId = profile.Id;
            s.Theme = profile.Theme;
            s.AccentPreset = profile.AccentPreset;
            s.RefreshIntervalSeconds = profile.RefreshIntervalSeconds;
            s.GamingModeEnabled = profile.GamingModeEnabled;
            s.PowerSaverMode = profile.PowerSaverMode;
            s.HudEnabled = profile.HudEnabled;
        });

        _monitor.ApplyProfileDeviceFlags(profile.HiddenDeviceIds, profile.ExcludedHudDeviceIds);

        _theme.ApplyTheme(
            profile.Theme,
            profile.AccentPreset,
            _monitor.Settings.CornerRadiusLevel,
            _monitor.Settings.AnimationsEnabled && !profile.GamingModeEnabled);
        OnPropertyChanged(string.Empty);
        HudStateChanged?.Invoke(this, EventArgs.Empty);
        if (profile.GamingModeEnabled)
            ActiveSection = NavSection.Gaming;
        RefreshCardTheme();
        UpdateSummary();
        RebuildFilteredView();
    }

    public void SaveCurrentToActiveProfile()
    {
        var hiddenIds = _cardCache.Values.Where(c => c.IsHidden).Select(c => c.Id).ToList();
        var excludedHudIds = _cardCache.Values.Where(c => !c.ShowInHud).Select(c => c.Id).ToList();
        bool updated = false;

        _monitor.UpdateSettings(s =>
        {
            var profile = s.Profiles.FirstOrDefault(p => p.Id == s.ActiveProfileId);
            if (profile is null) return;

            profile.Theme = s.Theme;
            profile.AccentPreset = s.AccentPreset;
            profile.RefreshIntervalSeconds = s.RefreshIntervalSeconds;
            profile.GamingModeEnabled = s.GamingModeEnabled;
            profile.PowerSaverMode = s.PowerSaverMode;
            profile.HudEnabled = s.HudEnabled;
            profile.HiddenDeviceIds = hiddenIds;
            profile.ExcludedHudDeviceIds = excludedHudIds;
            updated = true;
        });

        if (updated)
            RefreshProfilesCollection();
    }

    public void UpdateDevicePreferences(
        string deviceId,
        string? newName,
        DeviceCategory? newCategory,
        int? customLowThreshold,
        bool notificationsMuted,
        bool showInHud = true)
    {
        _monitor.UpdateDevicePreferences(deviceId, newName, newCategory, customLowThreshold, notificationsMuted, showInHud);
    }

    public void UpdateDeviceCustomization(DeviceCustomizationUpdate update)
    {
        _monitor.UpdateDeviceCustomization(update);
    }

    public void MoveDeviceSortOrder(string deviceId, int delta)
    {
        _monitor.MoveDeviceSortOrder(deviceId, delta);
    }

    public void ApplyThemeDirect(AppThemeMode mode, AccentPreset accent)
    {
        _theme.ApplyTheme(mode, accent);
        OnPropertyChanged(nameof(SelectedTheme));
        OnPropertyChanged(nameof(SelectedAccent));
        OnPropertyChanged(nameof(IsDarkTheme));
    }

    public void UpdateAppSettings(Action<AppSettings> mutator)
    {
        var prevRange = _monitor.Settings.DefaultAnalyticsRange;
        var prevTheme = _monitor.Settings.Theme;
        var prevAccent = _monitor.Settings.AccentPreset;
        var prevHud = (_monitor.Settings.HudEnabled, _monitor.Settings.HudMiniMode, _monitor.Settings.HudTopmost, _monitor.Settings.HudOpacity, _monitor.Settings.HudScale);

        _monitor.UpdateSettings(mutator);

        if (_monitor.Settings.Theme != prevTheme || _monitor.Settings.AccentPreset != prevAccent)
            _theme.ApplyTheme(_monitor.Settings.Theme, _monitor.Settings.AccentPreset);

        if (_monitor.Settings.DefaultAnalyticsRange != prevRange)
            ActiveHistoryRange = _monitor.Settings.DefaultAnalyticsRange;

        var nextHud = (_monitor.Settings.HudEnabled, _monitor.Settings.HudMiniMode, _monitor.Settings.HudTopmost, _monitor.Settings.HudOpacity, _monitor.Settings.HudScale);
        if (nextHud != prevHud)
            HudStateChanged?.Invoke(this, EventArgs.Empty);

        OnPropertyChanged(nameof(TrayCompactMode));
        OnPropertyChanged(nameof(TrayHideDisconnected));
        OnPropertyChanged(nameof(AnalyticsShowDrainRate));
        OnPropertyChanged(nameof(AnalyticsShowRuntime));
        OnPropertyChanged(nameof(AnalyticsShowEvents));
        OnPropertyChanged(nameof(AnalyticsShowGridLines));
        OnPropertyChanged(nameof(DefaultAnalyticsRange));
        OnPropertyChanged(nameof(SelectedTheme));
        OnPropertyChanged(nameof(SelectedAccent));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(WarningBatteryThreshold));
        OnPropertyChanged(nameof(LowBatteryThreshold));
        OnPropertyChanged(nameof(CriticalBatteryThreshold));
        OnPropertyChanged(nameof(HudEnabled));
        OnPropertyChanged(nameof(HudMiniMode));
        OnPropertyChanged(nameof(HudTopmost));
        OnPropertyChanged(nameof(HudOpacity));
        OnPropertyChanged(nameof(HudOpacityPercentText));
        OnPropertyChanged(nameof(HudScale));
        OnPropertyChanged(nameof(HudScalePercentText));

        RefreshCardTheme();
        UpdateSummary();
        RebuildFilteredView();
        if (IsAnalyticsActive)
            RefreshAnalyticsView();
    }

    public void ExportBackup(string filePath) => _store.ExportBackupToFile(filePath);

    public void ImportBackup(string filePath)
    {
        _store.ImportBackupFromFile(filePath);
        _monitor.ReloadFromStore();
        _activeHistoryRange = _monitor.Settings.DefaultAnalyticsRange;
        _theme.ApplyTheme(
            _monitor.Settings.Theme,
            _monitor.Settings.AccentPreset,
            _monitor.Settings.CornerRadiusLevel,
            _monitor.Settings.AnimationsEnabled && !_monitor.Settings.GamingModeEnabled);
        _loc.ApplyLanguage(_monitor.Settings.Language);
        RefreshProfilesCollection();
        RefreshUpdateHistoryUi();
        OnPropertyChanged(string.Empty);
        HudStateChanged?.Invoke(this, EventArgs.Empty);
        HotkeyChangeRequested?.Invoke(this, _monitor.Settings.HudHotkey);
        if (IsAnalyticsActive)
        {
            RefreshHistoryDeviceOptions();
            RefreshAnalyticsView();
        }
    }

    public string ExportHistoryCsv() => BatteryAnalyticsService.ExportToCsv(_monitor.Analytics.GetAllLogsSnapshot());
    public string ExportHistoryJson() => BatteryAnalyticsService.ExportToJson(_monitor.Analytics.GetAllLogsSnapshot());

    public bool TogglePortableFlag(bool enable) => JsonSettingsStore.SetPortableFlagFile(AppContext.BaseDirectory, enable);

    public Task<SmartBuyDiagnosticsReport> RunSmartBuyDiagnosticsAsync(
        SmartBuyDiagnosticsReport? baselineSnapshot,
        CancellationToken cancellationToken)
    {
        if (_runSmartBuyDiagnostics is not null)
            return _runSmartBuyDiagnostics(baselineSnapshot, cancellationToken);

        return Task.FromResult(new SmartBuyDiagnosticsReport
        {
            IsDeviceFound = false,
            HasBatteryData = false,
            ReasonNoBattery = "Модуль диагностики SmartBuy RUSH X14 недоступен."
        });
    }

    private void OnDevicesUpdated(object? sender, DevicesUpdatedEventArgs e)
    {
        var app = Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted) return;
        app.Dispatcher.BeginInvoke(() =>
        {
            if (!app.Dispatcher.HasShutdownStarted)
                ApplyDevicesSnapshot(e.Devices, e.UpdatedUtc);
        });
    }

    private void ApplyDevicesSnapshot(IReadOnlyList<DeviceInfo> devices, DateTimeOffset? updatedUtc)
    {
        var aliveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool isDark = _theme.IsDarkActive;
        int threshold = _monitor.Settings.LowBatteryThreshold;
        var s = _monitor.Settings;

        foreach (var dev in devices)
        {
            aliveIds.Add(dev.Id);
            if (_cardCache.TryGetValue(dev.Id, out var existing))
                existing.Update(dev, isDark, threshold, s.CardDensity, s.ShowCardProgressBar, s.ShowCardSource, s.ShowCardRuntimeEstimate, s.WarningBatteryThreshold, s.CriticalBatteryThreshold);
            else
            {
                _cardCache[dev.Id] = new DeviceCardViewModel(
                    dev, isDark, threshold, _loc, s.WarningBatteryThreshold, s.CriticalBatteryThreshold,
                    s.CardDensity, s.ShowCardProgressBar, s.ShowCardSource, s.ShowCardRuntimeEstimate);
            }
        }

        foreach (var staleId in _cardCache.Keys.Where(id => !aliveIds.Contains(id)).ToList())
            _cardCache.Remove(staleId);

        UpdateLastRefreshLabel(updatedUtc);
        UpdateSummary();
        RebuildFilteredView();
        RefreshHistoryDeviceOptions();
        if (IsAnalyticsActive)
            RefreshAnalyticsView();
    }

    private void UpdateLastRefreshLabel(DateTimeOffset? updatedUtc)
    {
        if (!updatedUtc.HasValue)
        {
            LastRefreshLabel = _loc.Get("Status_Waiting");
            return;
        }

        string time = updatedUtc.Value.ToLocalTime().ToString("HH:mm:ss");
        LastRefreshLabel = _loc.CurrentLanguage switch
        {
            AppLanguage.En => $"Updated at {time}",
            AppLanguage.De => $"Aktualisiert um {time}",
            _ => $"Обновлено в {time}"
        };
    }

    private void RefreshCardTheme()
    {
        bool isDark = _theme.IsDarkActive;
        int threshold = _monitor.Settings.LowBatteryThreshold;
        var s = _monitor.Settings;
        foreach (var card in _cardCache.Values)
            card.Update(card.Model, isDark, threshold, s.CardDensity, s.ShowCardProgressBar, s.ShowCardSource, s.ShowCardRuntimeEstimate, s.WarningBatteryThreshold, s.CriticalBatteryThreshold);
    }

    private static IOrderedEnumerable<DeviceCardViewModel> SortCards(IEnumerable<DeviceCardViewModel> cards) =>
        cards
            .OrderByDescending(c => c.IsConnected)
            .ThenBy(c => c.SortOrder)
            .ThenByDescending(c => c.Model.HasLiveBattery)
            .ThenBy(c => c.Model.BatteryPercentage ?? 101)
            .ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase);

    private void UpdateSummary()
    {
        var visible = _cardCache.Values.Where(c => !c.IsHidden).ToList();
        var connected = visible.Where(c => c.IsConnected).ToList();
        var withExactPct = connected.Where(c => c.Model.BatteryPercentage.HasValue).ToList();

        ConnectedCount = connected.Count;
        WithBatteryCount = connected.Count(c => c.Model.HasLiveBattery);
        LowBatteryCount = connected.Count(c => c.IsLow);
        ChargingCount = connected.Count(c => c.IsCharging);
        HiddenCount = _cardCache.Values.Count(c => c.IsHidden);

        if (withExactPct.Count > 0)
        {
            double avg = withExactPct.Average(c => c.Model.BatteryPercentage!.Value);
            AverageBatteryText = $"{Math.Round(avg):0}%";

            var lowest = withExactPct.OrderBy(c => c.Model.BatteryPercentage!.Value).First();
            LowestBatteryPct = lowest.Model.BatteryPercentage!.Value;
            LowestBatteryDeviceName = lowest.DisplayName;
        }
        else
        {
            AverageBatteryText = "—";
            LowestBatteryPct = null;
            LowestBatteryDeviceName = _loc.Get("Status_NoData");
        }

        SyncCardCollection(AllKnownDevices, SortCards(_cardCache.Values).ToList());

        var sortedVisible = SortCards(visible).ToList();
        var nextTray = new List<DeviceCardViewModel>(sortedVisible.Count);
        var nextHud = new List<DeviceCardViewModel>(sortedVisible.Count);
        foreach (var card in sortedVisible)
        {
            if (card.ShowInTrayPanel && card.ShowInCompactPanel && (!TrayHideDisconnected || card.IsConnected))
                nextTray.Add(card);
            if (card.IsConnected && card.ShowInHud)
                nextHud.Add(card);
        }

        SyncCardCollection(ConnectedTrayDevices, nextTray);
        SyncCardCollection(HudDevices, nextHud);
    }

    private static void SyncCardCollection(ObservableCollection<DeviceCardViewModel> target, IReadOnlyList<DeviceCardViewModel> desired)
    {
        if (target.Count == desired.Count)
        {
            bool identical = true;
            for (int i = 0; i < desired.Count; i++)
            {
                if (!ReferenceEquals(target[i], desired[i]))
                {
                    identical = false;
                    break;
                }
            }
            if (identical)
                return;
        }

        var desiredSet = new HashSet<DeviceCardViewModel>(desired);
        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!desiredSet.Contains(target[i]))
                target.RemoveAt(i);
        }

        for (int i = 0; i < desired.Count; i++)
        {
            var item = desired[i];
            if (i >= target.Count)
            {
                target.Add(item);
            }
            else if (!ReferenceEquals(target[i], item))
            {
                int existingIndex = target.IndexOf(item);
                if (existingIndex >= 0)
                    target.Move(existingIndex, i);
                else
                    target.Insert(i, item);
            }
        }
    }

    private void RebuildFilteredView()
    {
        IEnumerable<DeviceCardViewModel> query = ShowHiddenDevices
            ? _cardCache.Values
            : _cardCache.Values.Where(c => !c.IsHidden);

        if (!_monitor.Settings.ShowDevicesWithoutBattery)
            query = query.Where(c => c.Model.HasAnyBatteryData);

        if (ActiveFilter == DeviceFilterTab.Connected)
            query = query.Where(c => c.IsConnected);
        else if (ActiveFilter == DeviceFilterTab.Disconnected)
            query = query.Where(c => !c.IsConnected);
        else if (!_monitor.Settings.ShowDisconnectedDevices)
            query = query.Where(c => c.IsConnected);

        if (CategoryFilter.HasValue)
            query = query.Where(c => c.Category == CategoryFilter.Value);

        var sorted = SortCards(query).ToList();
        SyncCardCollection(FilteredDevices, sorted);

        if (SelectedDevice is null || !FilteredDevices.Any(c => c.Id == SelectedDevice.Id))
            SelectedDevice = FilteredDevices.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoDevices));
    }

    public void RefreshDiagnosticLogs()
    {
        var lines = DiagnosticLogger.Default.ReadRecentLines(45);
        if (DiagnosticLogs.Count == lines.Count)
        {
            bool same = true;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!string.Equals(DiagnosticLogs[i], lines[i], StringComparison.Ordinal))
                {
                    same = false;
                    break;
                }
            }
            if (same)
                return;
        }

        DiagnosticLogs.Clear();
        foreach (var line in lines)
            DiagnosticLogs.Add(line);
    }

    public string BuildGeneralDiagnosticsReport()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Device Battery Monitor v{CurrentAppVersion} — Diagnostics Report");
        sb.AppendLine($"Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Storage: {StorageDirectory} (Portable={IsPortableMode})");
        sb.AppendLine(new string('=', 60));
        foreach (var d in AllKnownDevices)
        {
            sb.AppendLine($"Device: {d.DisplayName} | Mfg: {d.Manufacturer} | ID: {d.HardwareIdText}");
            sb.AppendLine($"  Status: {d.ConnectionStatusText} | Conn: {d.ConnectionKindText} | Battery: {d.PrimaryBatteryText} | Source: {d.SourceText}");
            sb.AppendLine($"  Note: {d.DiagnosticsText}");
        }
        sb.AppendLine(new string('=', 60));
        sb.AppendLine("Recent Log Lines:");
        foreach (var line in DiagnosticLogger.Default.ReadRecentLines(60))
            sb.AppendLine(line);
        return sb.ToString();
    }

    private void RefreshHistoryDeviceOptions()
    {
        var current = _selectedHistoryDeviceId;
        var items = _cardCache.Values
            .OrderByDescending(c => c.Model.HasLiveBattery)
            .ThenByDescending(c => c.IsConnected)
            .ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new SelectOption<string>(c.Id, c.DisplayName))
            .ToList();

        bool listChanged = HistoryDeviceOptions.Count != items.Count ||
                           HistoryDeviceOptions.Where((t, idx) => t.Key != items[idx].Key || t.Value != items[idx].Value).Any();

        if (listChanged)
        {
            _updatingHistoryOptions = true;
            try
            {
                HistoryDeviceOptions.Clear();
                foreach (var opt in items)
                    HistoryDeviceOptions.Add(opt);
            }
            finally
            {
                _updatingHistoryOptions = false;
            }
        }

        string? nextId = (!string.IsNullOrEmpty(current) && items.Any(kv => string.Equals(kv.Key, current, StringComparison.OrdinalIgnoreCase)))
            ? current
            : items.FirstOrDefault()?.Key;

        _selectedHistoryDeviceId = nextId;
        _selectedHistoryDeviceOption = HistoryDeviceOptions.FirstOrDefault(o => string.Equals(o.Key, nextId, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SelectedHistoryDeviceId));
        OnPropertyChanged(nameof(SelectedHistoryDeviceOption));
    }

    private void RefreshAnalyticsView()
    {
        SelectedHistoryEvents.Clear();

        if (string.IsNullOrEmpty(SelectedHistoryDeviceId))
        {
            SelectedHistoryPoints = [];
            SelectedSampleCount = 0;
            SelectedDrainRateText = "—";
            SelectedRuntimeText = "—";
            SelectedLastPointTimeText = "—";
            OnPropertyChanged(nameof(HasNoHistoryEvents));
            return;
        }

        var log = _monitor.Analytics.GetLogSnapshot(SelectedHistoryDeviceId);
        _cardCache.TryGetValue(SelectedHistoryDeviceId, out var card);

        if (log is null)
        {
            SelectedHistoryPoints = [];
            SelectedSampleCount = 0;
            SelectedDrainRateText = "—";
            SelectedRuntimeText = "—";
            SelectedLastPointTimeText = "—";
            OnPropertyChanged(nameof(HasNoHistoryEvents));
            return;
        }

        var (filteredPoints, filteredEvents) = BatteryAnalyticsService.FilterByRange(log, ActiveHistoryRange, DateTimeOffset.UtcNow);
        SelectedHistoryPoints = filteredPoints;
        SelectedSampleCount = filteredPoints.Count;
        var lastPt = filteredPoints.OrderBy(p => p.TimestampUtc).LastOrDefault();
        SelectedLastPointTimeText = lastPt is not null ? _loc.FormatRelativeTime(lastPt.TimestampUtc) : "—";

        var est = _monitor.Analytics.EstimateRuntime(
            SelectedHistoryDeviceId,
            card?.IsConnected == true ? card.Model.BatteryPercentage : null,
            card?.Model.ChargingState ?? ChargingState.Unknown);

        if (est.IsReliable)
        {
            SelectedDrainRateText = $"{est.DrainRatePercentPerHour:0.0} %/h";
            SelectedRuntimeText = _loc.FormatRuntimeHours(est.EstimatedRemaining?.TotalHours);
        }
        else
        {
            SelectedDrainRateText = "—";
            SelectedRuntimeText = "—";
        }

        foreach (var ev in filteredEvents.OrderByDescending(e => e.TimestampUtc).Take(50))
        {
            SelectedHistoryEvents.Add(new ConnectionEventViewItem
            {
                TimestampText = ev.TimestampUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"),
                StatusText = _loc.Get(ev.IsConnected ? "Status_Connected" : "Status_Disconnected"),
                BatteryText = ev.BatteryPercentage.HasValue ? $"{ev.BatteryPercentage.Value}%" : "—",
                IsConnected = ev.IsConnected
            });
        }

        OnPropertyChanged(nameof(HasNoHistoryEvents));
    }
}
