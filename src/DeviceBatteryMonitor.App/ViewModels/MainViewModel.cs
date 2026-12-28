using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;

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
    private readonly UpdateCheckService _updater = new();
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
    private string _lastRefreshLabel = "...";
    private int _connectedCount;
    private int _lowBatteryCount;
    private int _withBatteryCount;
    private string _averageBatteryText = "—";
    private int? _lowestBatteryPct;
    private string _lowestBatteryDeviceName = "—";
    private string _updateStatusText = string.Empty;
    private string _updateNotesText = string.Empty;
    private string? _pendingDownloadUrl;
    private string _hotkeyStatusText = string.Empty;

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
                if (value == NavSection.Diagnostics) RefreshDiagnosticLogs();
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
            _theme.ApplyTheme(_monitor.Settings.Theme, _monitor.Settings.AccentPreset, _monitor.Settings.CornerRadiusLevel, value);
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

    public bool HasPendingUpdateDownload => !string.IsNullOrWhiteSpace(_pendingDownloadUrl);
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
            int c = Math.Clamp(value, 10, 60);
            if (_monitor.Settings.WarningBatteryThreshold == c) return;
            _monitor.UpdateSettings(s => s.WarningBatteryThreshold = c);
            OnPropertyChanged();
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
            RefreshCardTheme();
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
            RefreshCardTheme();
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

    public string UpdateFeedUrl
    {
        get => _monitor.Settings.UpdateFeedUrl ?? string.Empty;
        set { _monitor.UpdateSettings(s => s.UpdateFeedUrl = string.IsNullOrWhiteSpace(value) ? null : value.Trim()); OnPropertyChanged(); }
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
                    SelectedDevice = FilteredDevices.FirstOrDefault();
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

        CheckUpdatesCommand = new RelayCommand(async () => await CheckForUpdatesAsync());
        DownloadUpdateCommand = new RelayCommand(async () => await DownloadPendingUpdateAsync());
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

    public async Task CheckForUpdatesAsync()
    {
        UpdateStatusText = _loc.CurrentLanguage switch
        {
            AppLanguage.En => "Checking...",
            AppLanguage.De => "Prüfe...",
            _ => "Проверка..."
        };

        var result = await _updater.CheckAsync(CurrentAppVersion, _monitor.Settings.UpdateFeedUrl);
        _monitor.UpdateSettings(s => s.LastUpdateCheckUtc = DateTimeOffset.UtcNow);
        _pendingDownloadUrl = result.Status == UpdateCheckStatus.UpdateAvailable ? result.DownloadUrl : null;
        UpdateNotesText = result.Notes ?? string.Empty;
        OnPropertyChanged(nameof(HasPendingUpdateDownload));
        OnPropertyChanged(nameof(HasRollbackBackup));
        OnPropertyChanged(nameof(RollbackVersionText));

        UpdateStatusText = result.Status switch
        {
            UpdateCheckStatus.NotConfigured => _loc.CurrentLanguage switch
            {
                AppLanguage.En => "No update feed URL configured (offline mode).",
                AppLanguage.De => "Keine Update-URL konfiguriert (Offlinemodus).",
                _ => "URL обновлений не задан (автономный режим)."
            },
            UpdateCheckStatus.UpToDate => _loc.CurrentLanguage switch
            {
                AppLanguage.En => $"Up to date ({result.CurrentVersion}).",
                AppLanguage.De => $"Aktuell ({result.CurrentVersion}).",
                _ => $"Установлена актуальная версия ({result.CurrentVersion})."
            },
            UpdateCheckStatus.UpdateAvailable => _loc.CurrentLanguage switch
            {
                AppLanguage.En => $"Update available: v{result.LatestVersion} ({result.ReleaseUrl})",
                AppLanguage.De => $"Update verfügbar: v{result.LatestVersion} ({result.ReleaseUrl})",
                _ => $"Доступна новая версия: v{result.LatestVersion} ({result.ReleaseUrl})"
            },
            _ => _loc.CurrentLanguage switch
            {
                AppLanguage.En => $"Update check error: {result.ErrorMessage}",
                AppLanguage.De => $"Fehler bei Update-Prüfung: {result.ErrorMessage}",
                _ => $"Ошибка проверки: {result.ErrorMessage}"
            }
        };
    }

    public async Task DownloadPendingUpdateAsync()
    {
        if (string.IsNullOrWhiteSpace(_pendingDownloadUrl))
            return;

        try
        {
            UpdateStatusText = _loc.CurrentLanguage switch
            {
                AppLanguage.En => "Downloading update...",
                AppLanguage.De => "Update wird heruntergeladen...",
                _ => "Загрузка обновления..."
            };
            string savedPath = await _updater.DownloadUpdateAsync(_pendingDownloadUrl, _store.StorageDirectory, CurrentAppVersion);
            OnPropertyChanged(nameof(HasRollbackBackup));
            OnPropertyChanged(nameof(RollbackVersionText));
            UpdateStatusText = _loc.CurrentLanguage switch
            {
                AppLanguage.En => $"Downloaded: {savedPath} (previous EXE backed up for rollback).",
                AppLanguage.De => $"Heruntergeladen: {savedPath} (vorherige EXE gesichert).",
                _ => $"Загружено: {savedPath} (предыдущая версия сохранена для отката)."
            };
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Error: {ex.Message}";
        }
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

        foreach (var d in _monitor.CurrentDevices)
        {
            d.IsHidden = profile.HiddenDeviceIds.Contains(d.Id, StringComparer.OrdinalIgnoreCase);
            d.ShowInHud = !profile.ExcludedHudDeviceIds.Contains(d.Id, StringComparer.OrdinalIgnoreCase);
        }

        _theme.ApplyTheme(profile.Theme, profile.AccentPreset);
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
        var s = _monitor.Settings;
        var profile = s.Profiles.FirstOrDefault(p => p.Id == s.ActiveProfileId);
        if (profile is null) return;

        profile.Theme = s.Theme;
        profile.AccentPreset = s.AccentPreset;
        profile.RefreshIntervalSeconds = s.RefreshIntervalSeconds;
        profile.GamingModeEnabled = s.GamingModeEnabled;
        profile.PowerSaverMode = s.PowerSaverMode;
        profile.HudEnabled = s.HudEnabled;
        profile.HiddenDeviceIds = _cardCache.Values.Where(c => c.IsHidden).Select(c => c.Id).ToList();
        profile.ExcludedHudDeviceIds = _cardCache.Values.Where(c => !c.ShowInHud).Select(c => c.Id).ToList();
        _monitor.UpdateSettings(_ => { });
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

    public void ExportBackup(string filePath) => _store.ExportBackupToFile(filePath);

    public void ImportBackup(string filePath)
    {
        _store.ImportBackupFromFile(filePath);
        _monitor.ReloadFromStore();
        _theme.ApplyTheme(_monitor.Settings.Theme, _monitor.Settings.AccentPreset);
        _loc.ApplyLanguage(_monitor.Settings.Language);
        OnPropertyChanged(string.Empty);
        HudStateChanged?.Invoke(this, EventArgs.Empty);
        HotkeyChangeRequested?.Invoke(this, _monitor.Settings.HudHotkey);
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
        if (app is null) return;
        app.Dispatcher.BeginInvoke(() => ApplyDevicesSnapshot(e.Devices, e.UpdatedUtc));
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
                existing.Update(dev, isDark, threshold, s.CardDensity, s.ShowCardProgressBar, s.ShowCardSource, s.ShowCardRuntimeEstimate);
            else
            {
                var card = new DeviceCardViewModel(dev, isDark, threshold, _loc);
                card.Update(dev, isDark, threshold, s.CardDensity, s.ShowCardProgressBar, s.ShowCardSource, s.ShowCardRuntimeEstimate);
                _cardCache[dev.Id] = card;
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
            card.Update(card.Model, isDark, threshold, s.CardDensity, s.ShowCardProgressBar, s.ShowCardSource, s.ShowCardRuntimeEstimate);
    }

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

        AllKnownDevices.Clear();
        foreach (var card in _cardCache.Values
                     .OrderByDescending(c => c.IsConnected)
                     .ThenByDescending(c => c.Model.HasLiveBattery)
                     .ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            AllKnownDevices.Add(card);
        }

        ConnectedTrayDevices.Clear();
        HudDevices.Clear();
        foreach (var card in connected
                     .OrderByDescending(c => c.Model.HasLiveBattery)
                     .ThenBy(c => c.Model.BatteryPercentage ?? 101)
                     .ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            ConnectedTrayDevices.Add(card);
            if (card.ShowInHud)
                HudDevices.Add(card);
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

        var sorted = query
            .OrderByDescending(c => c.IsConnected)
            .ThenByDescending(c => c.Model.HasLiveBattery)
            .ThenBy(c => c.Model.BatteryPercentage ?? 101)
            .ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        FilteredDevices.Clear();
        foreach (var item in sorted)
            FilteredDevices.Add(item);

        if (SelectedDevice is null || !FilteredDevices.Any(c => c.Id == SelectedDevice.Id))
            SelectedDevice = FilteredDevices.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoDevices));
    }

    public void RefreshDiagnosticLogs()
    {
        DiagnosticLogs.Clear();
        foreach (var line in DiagnosticLogger.Default.ReadRecentLines(45))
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
