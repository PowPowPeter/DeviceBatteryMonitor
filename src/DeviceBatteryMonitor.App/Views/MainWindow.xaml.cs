using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.App.ViewModels;
using DeviceBatteryMonitor.Core.Models;
using Microsoft.Win32;

namespace DeviceBatteryMonitor.App.Views;

public partial class MainWindow : Window
{
    private const int SM_CXSIZEFRAME = 32;
    private const int SM_CYSIZEFRAME = 33;
    private const int SM_CXPADDEDBORDER = 92;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private readonly MainViewModel _vm;
    private readonly ThemeService _theme;
    private readonly AppSettings _settings;
    private readonly Action _saveBounds;
    private bool _allowExit;
    private Storyboard? _spinStoryboard;
    private SmartBuyDiagnosticsWindow? _diagnosticsWindow;
    private DeviceDiagnosticsWindow? _deviceDiagnosticsWindow;
    private DiagnosticLogsWindow? _logsWindow;
    private DeviceCustomizationWindow? _customizationWindow;

    public MainWindow(MainViewModel vm, ThemeService theme, AppSettings settings, Action saveBounds)
    {
        InitializeComponent();
        _vm = vm;
        _theme = theme;
        _settings = settings;
        _saveBounds = saveBounds;
        DataContext = vm;

        RestoreWindowBounds();

        SourceInitialized += (_, _) =>
        {
            DwmInterop.ApplyWindowChrome(this, _theme.IsDarkActive);
            UpdateMaximizedLayout();
        };
        StateChanged += (_, _) =>
        {
            UpdateMaxButtonGlyph();
            UpdateMaximizedLayout();
        };
        Closing += OnWindowClosing;

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.OpenSmartBuyDiagnosticsRequested += OnOpenSmartBuyDiagnosticsRequested;
        _vm.OpenCustomizationRequested += OnOpenCustomizationRequested;

        Loaded += (_, _) =>
        {
            UpdateMaxButtonGlyph();
            UpdateMaximizedLayout();
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fade);
        };
    }

    private void OnOpenSmartBuyDiagnosticsRequested(object? sender, EventArgs e) => OpenSmartBuyDiagnostics();
    private void OnOpenCustomizationRequested(object? sender, DeviceCardViewModel card) => OpenDeviceCustomization(card);

    protected override void OnClosed(EventArgs e)
    {
        StopSpinner();
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.OpenSmartBuyDiagnosticsRequested -= OnOpenSmartBuyDiagnosticsRequested;
        _vm.OpenCustomizationRequested -= OnOpenCustomizationRequested;
        base.OnClosed(e);
    }

    public void PrepareForExit() => _allowExit = true;

    public void OpenDeviceCustomization(DeviceCardViewModel card, bool startOnAnalytics = false)
    {
        if (_customizationWindow is not null)
        {
            _customizationWindow.Close();
            _customizationWindow = null;
        }

        _customizationWindow = new DeviceCustomizationWindow(
            card.Model,
            _settings,
            update => _vm.UpdateDeviceCustomization(update),
            (id, delta) => _vm.MoveDeviceSortOrder(id, delta),
            mutator => _vm.UpdateAppSettings(mutator),
            (mode, accent) => _vm.ApplyThemeDirect(mode, accent),
            startOnAnalytics)
        {
            Owner = IsVisible ? this : null,
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        _customizationWindow.Closed += (_, _) => _customizationWindow = null;
        _customizationWindow.Show();
    }

    public void OpenDiagnosticsForDevice(DeviceCardViewModel? card)
    {
        var target = card ?? _vm.SelectedDevice ?? _vm.AllKnownDevices.FirstOrDefault();
        if (target is null) return;

        if (target.IsSmartBuyRushX14)
        {
            OpenSmartBuyDiagnostics();
            return;
        }

        if (_deviceDiagnosticsWindow is not null)
        {
            _deviceDiagnosticsWindow.Close();
            _deviceDiagnosticsWindow = null;
        }

        _deviceDiagnosticsWindow = new DeviceDiagnosticsWindow(
            _theme,
            target,
            () => _vm.AllKnownDevices.FirstOrDefault(c => c.Id == target.Id),
            _settings.WarningBatteryThreshold,
            _settings.LowBatteryThreshold,
            _settings.CriticalBatteryThreshold)
        {
            Owner = IsVisible ? this : null
        };
        _deviceDiagnosticsWindow.Closed += (_, _) => _deviceDiagnosticsWindow = null;
        _deviceDiagnosticsWindow.Show();
    }

    private void OnRunSelectedDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        OpenDiagnosticsForDevice(DiagnosticsDeviceCombo.SelectedItem as DeviceCardViewModel ?? _vm.SelectedDevice);
    }

    private void OnRunRowDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.DataContext is DeviceCardViewModel card)
        {
            _vm.SelectedDevice = card;
            OpenDiagnosticsForDevice(card);
        }
    }

    private void OnDiagnosticsCardClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is DeviceCardViewModel card)
            _vm.SelectedDevice = card;
    }

    public void OpenSmartBuyDiagnostics()
    {
        if (_diagnosticsWindow is not null)
        {
            _diagnosticsWindow.Activate();
            return;
        }

        _diagnosticsWindow = new SmartBuyDiagnosticsWindow(_theme, _vm.RunSmartBuyDiagnosticsAsync)
        {
            Owner = IsVisible ? this : null
        };
        _diagnosticsWindow.Closed += (_, _) => _diagnosticsWindow = null;
        _diagnosticsWindow.Show();
    }

    public void RestoreAndActivate()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dispatcher.HasShutdownStarted)
            return;

        if (e.PropertyName == nameof(MainViewModel.IsRefreshing))
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_vm.IsRefreshing) StartSpinner();
                else StopSpinner();
            });
        }
        else if (e.PropertyName == nameof(MainViewModel.ActiveSection) && _vm.AnimationsEnabled)
        {
            Dispatcher.BeginInvoke(() =>
            {
                PagesHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(180))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            });
        }
    }

    private void StartSpinner()
    {
        if (_spinStoryboard is not null || _vm.GamingModeEnabled || !_vm.AnimationsEnabled)
            return;

        var anim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        _spinStoryboard = new Storyboard();
        Storyboard.SetTarget(anim, RefreshGlyph);
        Storyboard.SetTargetProperty(anim, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
        _spinStoryboard.Children.Add(anim);
        _spinStoryboard.Begin();
    }

    private void StopSpinner()
    {
        _spinStoryboard?.Stop();
        _spinStoryboard = null;
        RefreshSpin.Angle = 0;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaxButtonGlyph()
    {
        MaxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void UpdateMaximizedLayout()
    {
        if (WindowState != WindowState.Maximized)
        {
            WindowRootGrid.Margin = new Thickness(0);
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        int padded = GetSystemMetrics(SM_CXPADDEDBORDER);
        double padX = (GetSystemMetrics(SM_CXSIZEFRAME) + padded) / Math.Max(dpi.DpiScaleX, 1.0);
        double padY = (GetSystemMetrics(SM_CYSIZEFRAME) + padded) / Math.Max(dpi.DpiScaleY, 1.0);
        WindowRootGrid.Margin = new Thickness(padX, padY, padX, padY);
    }

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is DeviceCardViewModel card)
            _vm.SelectedDevice = card;
    }

    private void OnRenameSelectedClick(object sender, RoutedEventArgs e)
    {
        var selected = _vm.SelectedDevice;
        if (selected is null) return;

        var dialog = new RenameDeviceDialog(
            selected.OriginalName,
            selected.Model.CustomName,
            selected.Model.CustomCategory,
            selected.Model.AutoCategory,
            selected.Model.CustomLowBatteryThreshold,
            selected.Model.NotificationsMuted,
            _vm.LowBatteryThreshold,
            selected.Model.ShowInHud)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            _vm.UpdateDevicePreferences(
                selected.Id,
                dialog.CustomName,
                dialog.SelectedCategory,
                dialog.CustomLowThreshold,
                dialog.NotificationsMuted,
                dialog.ShowInHud);
        }
    }

    private void OnApplyHotkeyClick(object sender, RoutedEventArgs e)
    {
        _vm.HudHotkey = HotkeyBox.Text;
    }

    private void OnOpenDiagnosticLogsClick(object sender, RoutedEventArgs e)
    {
        if (_logsWindow is not null)
        {
            _logsWindow.Activate();
            return;
        }

        _logsWindow = new DiagnosticLogsWindow(_theme, _vm.RefreshDiagnosticLogs, () => _vm.DiagnosticLogs.ToList(), _vm.StorageDirectory)
        {
            Owner = IsVisible ? this : null
        };
        _logsWindow.Closed += (_, _) => _logsWindow = null;
        _logsWindow.Show();
    }

    private void OnOpenLogsFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string logDir = Path.Combine(_vm.StorageDirectory, "logs");
            Directory.CreateDirectory(logDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", logDir)
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void OnExportGeneralDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Diagnostics Report",
            Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*",
            DefaultExt = ".txt",
            FileName = $"DeviceBatteryMonitor_Diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                File.WriteAllText(dlg.FileName, _vm.BuildGeneralDiagnosticsReport(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Diagnostics", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnExportHistoryCsvClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "CSV Export",
            Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*",
            DefaultExt = ".csv",
            FileName = $"DeviceBatteryMonitor_History_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                File.WriteAllText(dlg.FileName, _vm.ExportHistoryCsv(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "CSV Export", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnExportHistoryJsonClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "JSON Export",
            Filter = "JSON (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            FileName = $"DeviceBatteryMonitor_History_{DateTime.Now:yyyyMMdd_HHmmss}.json"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                File.WriteAllText(dlg.FileName, _vm.ExportHistoryJson(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "JSON Export", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnExportBackupClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Backup Export",
            Filter = "JSON backup (*.json)|*.json",
            DefaultExt = ".json",
            FileName = $"DeviceBatteryMonitor_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.json"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                _vm.ExportBackup(dlg.FileName);
                MessageBox.Show(this, $"OK: {dlg.FileName}", "Backup", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Backup", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnImportBackupClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Restore Backup",
            Filter = "JSON backup (*.json)|*.json|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                _vm.ImportBackup(dlg.FileName);
                MessageBox.Show(this, "OK", "Restore Backup", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Restore Backup", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnTogglePortableClick(object sender, RoutedEventArgs e)
    {
        bool enable = PortableToggle.IsChecked == true;
        if (_vm.TogglePortableFlag(enable))
        {
            MessageBox.Show(this,
                enable
                    ? "portable.flag создан рядом с EXE. Перезапустите приложение для переключения в Portable Mode."
                    : "portable.flag удалён. Перезапустите приложение для возврата к %LocalAppData%.",
                "Portable Mode", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnRollbackClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasRollbackBackup)
            return;

        string prevPath = DeviceBatteryMonitor.Core.Services.UpdateCheckService.GetRollbackExePath(_vm.StorageDirectory);
        if (!File.Exists(prevPath))
            return;

        var res = MessageBox.Show(this,
            $"Открыть папку сохранённой предыдущей версии ({_vm.RollbackVersionText}) для отката?\n\n{prevPath}",
            "Rollback", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res == MessageBoxResult.Yes)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{prevPath}\"")
                {
                    UseShellExecute = true
                });
            }
            catch { }
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        CaptureBounds();
        _saveBounds();

        if (!_allowExit && _vm.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _customizationWindow?.Close();
        _customizationWindow = null;
        _deviceDiagnosticsWindow?.Close();
        _deviceDiagnosticsWindow = null;
        _diagnosticsWindow?.Close();
        _diagnosticsWindow = null;
        _logsWindow?.Close();
        _logsWindow = null;
    }

    private void RestoreWindowBounds()
    {
        if (_settings.WindowWidth is >= 880) Width = _settings.WindowWidth.Value;
        if (_settings.WindowHeight is >= 580) Height = _settings.WindowHeight.Value;

        if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue)
        {
            double l = _settings.WindowLeft.Value;
            double t = _settings.WindowTop.Value;
            if (l >= SystemParameters.VirtualScreenLeft - 50 &&
                t >= SystemParameters.VirtualScreenTop - 50 &&
                l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
                t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l;
                Top = t;
            }
        }

        if (_settings.WindowMaximized)
            WindowState = WindowState.Maximized;
    }

    private void CaptureBounds()
    {
        var rect = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!rect.IsEmpty &&
            double.IsFinite(rect.Left) && double.IsFinite(rect.Top) &&
            double.IsFinite(rect.Width) && double.IsFinite(rect.Height) &&
            rect.Width >= 880 && rect.Height >= 580)
        {
            _settings.WindowWidth = rect.Width;
            _settings.WindowHeight = rect.Height;
            _settings.WindowLeft = rect.Left;
            _settings.WindowTop = rect.Top;
        }
        _settings.WindowMaximized = WindowState == WindowState.Maximized;
    }
}
