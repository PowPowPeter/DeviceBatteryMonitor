using System.Windows;
using System.Windows.Input;
using DeviceBatteryMonitor.App.ViewModels;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.App.Views;

public partial class FloatingHudWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;

    public event EventHandler? OpenMainWindowRequested;

    public FloatingHudWindow(MainViewModel vm, AppSettings settings, Action saveSettings)
    {
        InitializeComponent();
        _vm = vm;
        _settings = settings;
        _saveSettings = saveSettings;
        DataContext = vm;

        Topmost = _settings.HudTopmost;
        Opacity = Math.Clamp(_settings.HudOpacity, 0.40, 1.0);
        RestorePosition();
        UpdateEmptyState();

        vm.HudDevices.CollectionChanged += OnHudDevicesChanged;
        Closed += (_, _) => _vm.HudDevices.CollectionChanged -= OnHudDevicesChanged;
    }

    private void OnHudDevicesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        UpdateEmptyState();

    public void ApplySettings()
    {
        Topmost = _settings.HudTopmost;
        Opacity = Math.Clamp(_settings.HudOpacity, 0.40, 1.0);
        double scale = Math.Clamp(_settings.HudScale, 0.80, 1.40);
        HudScaleTransform.ScaleX = scale;
        HudScaleTransform.ScaleY = scale;
        SizeToContent = _settings.HudMiniMode ? SizeToContent.WidthAndHeight : SizeToContent.Manual;
        UpdatePinVisual();
    }

    private void RestorePosition()
    {
        var wa = SystemParameters.WorkArea;
        if (_settings.HudLeft.HasValue && _settings.HudTop.HasValue &&
            _settings.HudLeft.Value >= SystemParameters.VirtualScreenLeft - 20 &&
            _settings.HudTop.Value >= SystemParameters.VirtualScreenTop - 20 &&
            _settings.HudLeft.Value < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60 &&
            _settings.HudTop.Value < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40)
        {
            Left = _settings.HudLeft.Value;
            Top = _settings.HudTop.Value;
        }
        else
        {
            Left = Math.Max(wa.Left + 16, wa.Right - 290);
            Top = wa.Top + 20;
        }
    }

    private void UpdateEmptyState()
    {
        if (HudEmptyText is not null)
            HudEmptyText.Visibility = _vm.HudDevices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePinVisual()
    {
        PinBtn.Opacity = Topmost ? 1.0 : 0.45;
    }

    private void OnDragWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is DependencyObject src && !IsInsideButton(src))
        {
            try
            {
                DragMove();
                SavePosition();
            }
            catch { }
        }
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e) => SavePosition();

    private void SavePosition()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top))
            return;
        _settings.HudLeft = Left;
        _settings.HudTop = Top;
        _saveSettings();
    }

    private void OnToggleMiniClick(object sender, RoutedEventArgs e) => _vm.HudMiniMode = !_vm.HudMiniMode;

    private void OnTogglePinClick(object sender, RoutedEventArgs e)
    {
        _vm.HudTopmost = !_vm.HudTopmost;
        ApplySettings();
    }

    private void OnOpenMainClick(object sender, RoutedEventArgs e) => OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);

    private void OnHideClick(object sender, RoutedEventArgs e) => _vm.HudEnabled = false;

    private static bool IsInsideButton(DependencyObject obj)
    {
        var cur = obj;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase)
                return true;
            cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
        }
        return false;
    }
}
