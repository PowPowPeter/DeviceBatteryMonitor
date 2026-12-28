using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.App.ViewModels;
using DeviceBatteryMonitor.App.Views;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Providers;
using DeviceBatteryMonitor.Core.Services;
using Microsoft.Win32;

namespace DeviceBatteryMonitor.App;

public partial class App : Application
{
    private SingleInstanceManager? _singleInstance;
    private TrayIconService? _trayService;
    private GlobalHotkeyService? _hotkeyService;
    private BatteryMonitorService? _monitorService;
    private ThemeService? _themeService;
    private LocalizationService? _locService;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;
    private FloatingHudWindow? _hudWindow;
    private TrayFlyoutWindow? _trayFlyout;
    private ContextMenu? _trayContextMenu;
    private UpdateWindow? _updateWindow;
    private System.Windows.Threading.DispatcherTimer? _initialUpdateTimer;
    private System.Windows.Threading.DispatcherTimer? _updateTimer;
    private bool _pendingUpdateClickOpensWindow;
    private bool _cleanedUp;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            TrayNative.SetCurrentProcessExplicitAppUserModelID("DeviceBatteryMonitor.App");
        }
        catch
        {
        }

        _singleInstance = new SingleInstanceManager();
        if (!_singleInstance.IsPrimaryInstance)
        {
            SingleInstanceManager.SignalExistingInstance();
            Shutdown();
            return;
        }

        var store = new JsonSettingsStore();
        var startup = new StartupService();
        _themeService = new ThemeService();
        _locService = new LocalizationService();
        _trayService = new TrayIconService();
        var notifications = new Win32NotificationService(_trayService);

        var rushX14Provider = new SmartBuyRushX14BatteryProvider();

        IBatteryProvider[] providers =
        [
            new BluetoothPnpBatteryProvider(),
            new BleGattBatteryProvider(),
            new LogitechHidppBatteryProvider(),
            new SonyDualShockBatteryProvider(),
            new GamepadBatteryProvider(),
            rushX14Provider,
            new HidStandardBatteryProvider()
        ];

        _monitorService = new BatteryMonitorService(providers, store, notifications);

        // Применяем сохранённые тему, акцент, скругления, анимации и язык до создания окон
        _locService.ApplyLanguage(_monitorService.Settings.Language);
        _themeService.ApplyTheme(
            _monitorService.Settings.Theme,
            _monitorService.Settings.AccentPreset,
            _monitorService.Settings.CornerRadiusLevel,
            _monitorService.Settings.AnimationsEnabled && !_monitorService.Settings.GamingModeEnabled);

        _mainViewModel = new MainViewModel(
            _monitorService,
            _themeService,
            _locService,
            startup,
            notifications,
            store,
            (baseline, ct) => rushX14Provider.RunDiagnosticsAsync(baseline, ct));

        _monitorService.CustomAlertHandler = (alert, title, message) =>
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(() => ShowRichToast(alert.Kind, alert.DeviceCategory, title, message, alert.BatteryPercentage));
        };
        _mainViewModel.CustomToastRequested += (_, alert) =>
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(() => ShowRichToast(alert.Kind, alert.DeviceCategory, alert.Title, alert.Message, alert.BatteryPercentage));
        };
        _mainViewModel.OpenUpdateWindowRequested += (_, release) =>
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(() => ShowUpdateWindow(release));
        };
        _mainViewModel.UpdateNotificationRequested += (_, release) =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_cleanedUp || Dispatcher.HasShutdownStarted || _monitorService is null) return;
                _pendingUpdateClickOpensWindow = true;
                string title = "Device Battery Monitor";
                string msg = _locService?.CurrentLanguage switch
                {
                    AppLanguage.En => $"New version {release.Version} is available!\nClick to view release notes.",
                    AppLanguage.De => $"Neue Version {release.Version} verfügbar!\nKlicken für Details.",
                    _ => $"Доступна новая версия {release.Version}!\nНажмите, чтобы посмотреть изменения."
                };
                if (_monitorService.Settings.UseCustomToastNotifications)
                {
                    var toast = new ConnectionToastWindow(AlertKind.Connected, Core.Models.DeviceCategory.Other, title, msg, null);
                    toast.ToastClicked += (_, _) => ShowUpdateWindow(release);
                    toast.Show();
                }
                _trayService?.ShowBalloonNotification(title, msg, isWarning: false);
            });
        };

        _mainWindow = new MainWindow(
            _mainViewModel,
            _themeService,
            _monitorService.Settings,
            () => store.SaveSettings(_monitorService.Settings));

        _hudWindow = new FloatingHudWindow(
            _mainViewModel,
            _monitorService.Settings,
            () => store.SaveSettings(_monitorService.Settings));
        _hudWindow.OpenMainWindowRequested += (_, _) => _mainWindow.RestoreAndActivate();

        _mainViewModel.HudStateChanged += (_, _) => SyncHudWindow();
        _mainViewModel.HotkeyChangeRequested += (_, hk) => RegisterHudHotkey(hk);

        // Глобальная горячая клавиша на окне сообщений трея (работает даже когда главное окно скрыто)
        _hotkeyService = new GlobalHotkeyService(_trayService.Handle);
        _hotkeyService.HotkeyPressed += (_, _) =>
        {
            if (_cleanedUp || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!_cleanedUp && !Dispatcher.HasShutdownStarted && _mainViewModel is not null)
                    _mainViewModel.HudEnabled = !_mainViewModel.HudEnabled;
            });
        };
        RegisterHudHotkey(_monitorService.Settings.HudHotkey);

        _trayFlyout = new TrayFlyoutWindow(_mainViewModel);
        _trayFlyout.OpenMainWindowRequested += (_, _) => _mainWindow.RestoreAndActivate();
        _trayFlyout.ExitRequested += (_, _) => ExitApplication();

        _trayService.LeftClicked += (_, _) =>
        {
            if (_trayFlyout.IsVisible) _trayFlyout.Hide();
            else _trayFlyout.ShowNearTray();
        };
        _trayService.DoubleClicked += (_, _) => _mainWindow.RestoreAndActivate();
        _trayService.NotificationClicked += (_, _) =>
        {
            if (_cleanedUp) return;
            bool openUpdate = _pendingUpdateClickOpensWindow;
            _pendingUpdateClickOpensWindow = false;
            if (openUpdate && _mainViewModel.AvailableRelease is { } rel)
                ShowUpdateWindow(rel);
            else
                _mainWindow.RestoreAndActivate();
        };
        _trayService.ShowExistingInstanceRequested += (_, _) => _mainWindow.RestoreAndActivate();
        _trayService.RightClicked += (_, _) => ShowTrayContextMenu();
        _trayService.DeviceTopologyChanged += (_, _) =>
            _monitorService.ScheduleDebouncedRefresh(TimeSpan.FromMilliseconds(1500));

        _monitorService.DevicesUpdated += (_, args) =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!Dispatcher.HasShutdownStarted && _monitorService is not null)
                    _trayService?.UpdateFromDevices(args.Devices, _monitorService.Settings.PinnedTrayDeviceId);
            });
        };

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) ||
                              _monitorService.Settings.StartMinimizedToTray;

        _trayService.UpdateFromDevices(_monitorService.CurrentDevices, _monitorService.Settings.PinnedTrayDeviceId);

        if (!startMinimized)
            _mainWindow.Show();

        if (_monitorService.Settings.HudEnabled)
            SyncHudWindow();

        StartBackgroundUpdateScheduler();

        _monitorService.Start();
    }

    private void ShowRichToast(AlertKind kind, DeviceCategory category, string title, string message, int? batteryPct)
    {
        try
        {
            var toast = new ConnectionToastWindow(kind, category, title, message, batteryPct);
            toast.ToastClicked += (_, _) => _mainWindow?.RestoreAndActivate();
            toast.Show();
        }
        catch
        {
            _trayService?.ShowBalloonNotification(title, message, kind is AlertKind.LowBattery or AlertKind.CriticalBattery);
        }
    }

    private void SyncHudWindow()
    {
        if (_hudWindow is null || _monitorService is null)
            return;

        _hudWindow.ApplySettings();
        if (_monitorService.Settings.HudEnabled)
        {
            if (!_hudWindow.IsVisible)
                _hudWindow.Show();
        }
        else if (_hudWindow.IsVisible)
        {
            _hudWindow.Hide();
        }
    }

    private void RegisterHudHotkey(string? hotkeyText)
    {
        if (_hotkeyService is null || _mainViewModel is null)
            return;

        bool ok = _hotkeyService.Register(hotkeyText);
        string activePrefix = _locService?.CurrentLanguage switch
        {
            AppLanguage.En => "Active: ",
            AppLanguage.De => "Aktiv: ",
            _ => "Активна: "
        };
        string unavailPrefix = _locService?.CurrentLanguage switch
        {
            AppLanguage.En => "Unavailable: ",
            AppLanguage.De => "Nicht verfügbar: ",
            _ => "Недоступна: "
        };
        _mainViewModel.HotkeyStatusText = ok
            ? $"{activePrefix}{_hotkeyService.ActiveHotkeyText}"
            : $"{unavailPrefix}{_hotkeyService.ActiveHotkeyText}";
    }

    private void ShowTrayContextMenu()
    {
        if (_monitorService is null || _mainWindow is null || _mainViewModel is null || _themeService is null || _locService is null)
            return;

        if (_trayContextMenu is not null)
            _trayContextMenu.IsOpen = false;

        _trayContextMenu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            HasDropShadow = true
        };

        var openItem = new MenuItem { Header = _locService.Get("Tray_Open"), FontWeight = FontWeights.SemiBold };
        openItem.Click += (_, _) => _mainWindow.RestoreAndActivate();
        _trayContextMenu.Items.Add(openItem);

        var refreshItem = new MenuItem { Header = _locService.Get("Tray_Refresh") };
        refreshItem.Click += async (_, _) =>
        {
            try { await _mainViewModel.TriggerRefreshAsync(); }
            catch (Exception ex) { DiagnosticLogger.Default.LogError("App", "Ошибка ручного обновления из трея", ex); }
        };
        _trayContextMenu.Items.Add(refreshItem);

        var hudItem = new MenuItem
        {
            Header = _locService.Get("Tray_Hud"),
            IsCheckable = true,
            IsChecked = _mainViewModel.HudEnabled
        };
        hudItem.Click += (_, _) => _mainViewModel.HudEnabled = !_mainViewModel.HudEnabled;
        _trayContextMenu.Items.Add(hudItem);

        var gamingItem = new MenuItem
        {
            Header = _locService.Get("Tray_Gaming"),
            IsCheckable = true,
            IsChecked = _mainViewModel.GamingModeEnabled
        };
        gamingItem.Click += (_, _) =>
        {
            _mainViewModel.GamingModeEnabled = !_mainViewModel.GamingModeEnabled;
            _mainWindow.RestoreAndActivate();
        };
        _trayContextMenu.Items.Add(gamingItem);

        var widgetsItem = new MenuItem { Header = _locService.Get("Nav_Widgets") };
        widgetsItem.Click += (_, _) =>
        {
            _mainViewModel.ActiveSection = NavSection.Widgets;
            _mainWindow.RestoreAndActivate();
        };
        _trayContextMenu.Items.Add(widgetsItem);

        var diagItem = new MenuItem { Header = _locService.Get("Nav_Diagnostics") };
        diagItem.Click += (_, _) =>
        {
            _mainViewModel.ActiveSection = NavSection.Diagnostics;
            _mainWindow.RestoreAndActivate();
        };
        _trayContextMenu.Items.Add(diagItem);

        var analyticsItem = new MenuItem { Header = _locService.Get("Tray_Analytics") };
        analyticsItem.Click += (_, _) =>
        {
            _mainViewModel.ActiveSection = NavSection.Analytics;
            _mainWindow.RestoreAndActivate();
        };
        _trayContextMenu.Items.Add(analyticsItem);

        if (_mainViewModel.HasUpdateAvailable && _mainViewModel.AvailableRelease is { } trayRel)
        {
            string updLabel = _locService.CurrentLanguage switch
            {
                AppLanguage.En => $"⬇ Update available: {trayRel.Version}",
                AppLanguage.De => $"⬇ Update verfügbar: {trayRel.Version}",
                _ => $"⬇ Доступна новая версия {trayRel.Version}"
            };
            var updItem = new MenuItem { Header = updLabel };
            updItem.Click += (_, _) => ShowUpdateWindow(trayRel);
            _trayContextMenu.Items.Add(updItem);
        }

        // Pin device submenu
        var pinMenu = new MenuItem { Header = _locService.Get("Tray_PinMenu") };
        var autoItem = new MenuItem
        {
            Header = _locService.Get("Tray_AutoMin"),
            IsCheckable = true,
            IsChecked = string.IsNullOrEmpty(_monitorService.Settings.PinnedTrayDeviceId)
        };
        autoItem.Click += (_, _) => _monitorService.PinDeviceToTray(null);
        pinMenu.Items.Add(autoItem);

        var connected = _monitorService.CurrentDevices.Where(d => d.IsConnected && !d.IsHidden).ToList();
        if (connected.Count > 0) pinMenu.Items.Add(new Separator());
        foreach (var d in connected)
        {
            string suffix = d.BatteryPercentage.HasValue ? $" ({d.BatteryPercentage.Value}%)" : "";
            var item = new MenuItem
            {
                Header = $"{d.DisplayName}{suffix}",
                IsCheckable = true,
                IsChecked = string.Equals(_monitorService.Settings.PinnedTrayDeviceId, d.Id, StringComparison.OrdinalIgnoreCase)
            };
            string id = d.Id;
            item.Click += (_, _) => _monitorService.PinDeviceToTray(id);
            pinMenu.Items.Add(item);
        }
        _trayContextMenu.Items.Add(pinMenu);

        // Theme submenu
        var themeMenu = new MenuItem { Header = _locService.Get("Tray_Theme") };
        foreach (var (mode, label) in new[] { (AppThemeMode.Dark, "Dark"), (AppThemeMode.Light, "Light"), (AppThemeMode.System, "System") })
        {
            var tItem = new MenuItem { Header = label, IsCheckable = true, IsChecked = _monitorService.Settings.Theme == mode };
            tItem.Click += (_, _) => _mainViewModel.SelectedTheme = mode;
            themeMenu.Items.Add(tItem);
        }
        _trayContextMenu.Items.Add(themeMenu);

        // Language submenu
        var langMenu = new MenuItem { Header = _locService.Get("Tray_Language") };
        foreach (var (lang, label) in new[] { (AppLanguage.Ru, "Русский"), (AppLanguage.En, "English"), (AppLanguage.De, "Deutsch") })
        {
            var lItem = new MenuItem { Header = label, IsCheckable = true, IsChecked = _monitorService.Settings.Language == lang };
            lItem.Click += (_, _) => _mainViewModel.SelectedLanguage = lang;
            langMenu.Items.Add(lItem);
        }
        _trayContextMenu.Items.Add(langMenu);

        var startupItem = new MenuItem
        {
            Header = _locService.Get("Tray_Startup"),
            IsCheckable = true,
            IsChecked = _mainViewModel.StartWithWindows
        };
        startupItem.Click += (_, _) => _mainViewModel.StartWithWindows = !_mainViewModel.StartWithWindows;
        _trayContextMenu.Items.Add(startupItem);

        _trayContextMenu.Items.Add(new Separator());

        var exitItem = new MenuItem { Header = _locService.Get("Btn_Exit") };
        exitItem.Click += (_, _) => ExitApplication();
        _trayContextMenu.Items.Add(exitItem);

        TrayNative.SetForegroundWindow(_trayService!.Handle);
        _trayContextMenu.IsOpen = true;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            _monitorService?.ScheduleDebouncedRefresh(TimeSpan.FromSeconds(3));
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _themeService is not null && _monitorService is not null && !Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (Dispatcher.HasShutdownStarted || _themeService is null || _monitorService is null)
                    return;
                if (_monitorService.Settings.Theme == AppThemeMode.System)
                    _themeService.ApplyTheme(AppThemeMode.System, _monitorService.Settings.AccentPreset);

                _trayService?.UpdateFromDevices(_monitorService.CurrentDevices, _monitorService.Settings.PinnedTrayDeviceId);
            });
        }
    }

    private void StartBackgroundUpdateScheduler()
    {
        if (_monitorService is null || _mainViewModel is null) return;

        // Проверка через 8 секунд после запуска (не тормозит старт и уважает частоту проверки)
        _initialUpdateTimer?.Stop();
        var initialTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _initialUpdateTimer = initialTimer;
        initialTimer.Tick += async (_, _) =>
        {
            initialTimer.Stop();
            if (ReferenceEquals(_initialUpdateTimer, initialTimer))
                _initialUpdateTimer = null;

            if (_cleanedUp || Dispatcher.HasShutdownStarted) return;
            try
            {
                if (_monitorService is not null && _mainViewModel is not null &&
                    UpdateService.ShouldRunAutomaticCheck(_monitorService.Settings, DateTimeOffset.UtcNow))
                {
                    await _mainViewModel.CheckForUpdatesAsync(isAutomatic: true);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Default.LogError("Updates", "Ошибка стартовой проверки обновлений", ex);
            }
        };
        initialTimer.Start();

        // Периодическая проверка в фоне раз в час (реальный HTTP-запрос идёт только по расписанию: 1/3/7 дней)
        _updateTimer?.Stop();
        _updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _updateTimer.Tick += async (_, _) =>
        {
            if (_cleanedUp || Dispatcher.HasShutdownStarted) return;
            try
            {
                if (_monitorService is not null && _mainViewModel is not null &&
                    UpdateService.ShouldRunAutomaticCheck(_monitorService.Settings, DateTimeOffset.UtcNow))
                {
                    await _mainViewModel.CheckForUpdatesAsync(isAutomatic: true);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Default.LogError("Updates", "Ошибка периодической проверки обновлений", ex);
            }
        };
        _updateTimer.Start();
    }

    private void ShowUpdateWindow(GitHubReleaseInfo release)
    {
        if (_mainViewModel is null || _mainWindow is null) return;

        if (_updateWindow is not null)
        {
            _updateWindow.Activate();
            return;
        }

        _updateWindow = new UpdateWindow(
            _mainViewModel.CreateActiveUpdateService(),
            release,
            MainViewModel.CurrentAppVersion,
            _mainViewModel.StorageDirectory,
            _mainViewModel.IsPortableMode,
            _mainViewModel.AnimationsEnabled,
            ver => _mainViewModel.SnoozeUpdate(ver),
            (ver, act) => _mainViewModel.RecordUpdateHistory(ver, act),
            ExitApplication)
        {
            Owner = _mainWindow.IsVisible ? _mainWindow : null
        };
        _updateWindow.Closed += (_, _) => _updateWindow = null;
        _updateWindow.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        DiagnosticLogger.Default.LogError("App", "Необработанное исключение UI-потока", e.Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        DiagnosticLogger.Default.LogError("App", "Необработанное исключение фоновой задачи", e.Exception);
        e.SetObserved();
    }

    private void CleanupResources(bool closeWindows)
    {
        if (_cleanedUp)
            return;
        _cleanedUp = true;

        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

        _initialUpdateTimer?.Stop();
        _initialUpdateTimer = null;
        _updateTimer?.Stop();
        _updateTimer = null;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        if (_trayContextMenu is not null)
        {
            _trayContextMenu.IsOpen = false;
            _trayContextMenu = null;
        }

        _hotkeyService?.Dispose();
        _hotkeyService = null;

        if (closeWindows)
        {
            _updateWindow?.Close();
            _hudWindow?.Close();
            _mainWindow?.PrepareForExit();
            _trayFlyout?.Close();
        }

        _monitorService?.Dispose();
        _monitorService = null;
        _trayService?.Dispose();
        _trayService = null;
        _singleInstance?.Dispose();
        _singleInstance = null;
    }

    private void ExitApplication()
    {
        CleanupResources(closeWindows: true);
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupResources(closeWindows: false);
        base.OnExit(e);
    }
}
