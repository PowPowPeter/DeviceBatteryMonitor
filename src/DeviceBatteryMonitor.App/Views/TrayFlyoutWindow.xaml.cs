using System.Windows;
using System.Windows.Input;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.App.ViewModels;
using DeviceBatteryMonitor.DesignSystem.Controls;

namespace DeviceBatteryMonitor.App.Views;

public partial class TrayFlyoutWindow : Window
{
    public event EventHandler? OpenMainWindowRequested;
    public event EventHandler? ExitRequested;

    private readonly MainViewModel _vm;

    public TrayFlyoutWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        Deactivated += (_, _) => Hide();
        Loaded += (_, _) => UpdateEmptyVisibility();
        vm.ConnectedTrayDevices.CollectionChanged += OnConnectedTrayDevicesChanged;
        Closed += (_, _) => _vm.ConnectedTrayDevices.CollectionChanged -= OnConnectedTrayDevicesChanged;
    }

    private void OnConnectedTrayDevicesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        UpdateEmptyVisibility();

    private void UpdateEmptyVisibility()
    {
        if (EmptyStateBorder is not null)
            EmptyStateBorder.Visibility = _vm.ConnectedTrayDevices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowNearTray()
    {
        if (Application.Current?.Dispatcher.HasShutdownStarted == true)
            return;

        UpdateEmptyVisibility();
        UpdateLayout();

        var workArea = SystemParameters.WorkArea;
        TrayNative.GetCursorPos(out var pt);

        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        double cursorX = pt.X * dpiX;
        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : 280;

        double left = Math.Clamp(cursorX - width / 2.0, workArea.Left + 8, workArea.Right - width - 8);
        double top = workArea.Bottom - height - 8;

        Left = left;
        Top = Math.Max(workArea.Top + 8, top);

        if (!DbmBatteryRing.GlobalAnimationsEnabled)
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Show();
            Activate();
            return;
        }

        Opacity = 0;
        Show();
        Activate();

        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160));
        BeginAnimation(OpacityProperty, fade);
    }

    private void OnDeviceRowClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is DeviceCardViewModel card)
        {
            _vm.SelectedDevice = card;
            _vm.ActiveSection = NavSection.Home;
            Hide();
            OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnToggleCompactClick(object sender, RoutedEventArgs e)
    {
        _vm.TrayCompactMode = !_vm.TrayCompactMode;
    }

    private void OnHeaderCustomizeClick(object sender, RoutedEventArgs e)
    {
        var target = _vm.SelectedDevice
                     ?? _vm.ConnectedTrayDevices.FirstOrDefault()
                     ?? _vm.AllKnownDevices.FirstOrDefault();
        Hide();
        if (target is not null)
        {
            _vm.OpenCustomizationCommand.Execute(target);
        }
        else
        {
            _vm.ActiveSection = NavSection.Settings;
            OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnRowCustomizeClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.DataContext is DeviceCardViewModel card)
        {
            Hide();
            _vm.OpenCustomizationCommand.Execute(card);
        }
    }

    private void OnOpenMainWindow(object sender, RoutedEventArgs e)
    {
        Hide();
        OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnExitApp(object sender, RoutedEventArgs e)
    {
        Hide();
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}
