using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using DeviceBatteryMonitor.DesignSystem.Controls;

namespace DeviceBatteryMonitor.App.Views;

public partial class ConnectionToastWindow : Window
{
    private readonly DispatcherTimer _timer;
    private bool _isClosing;
    public event EventHandler? ToastClicked;

    public ConnectionToastWindow(
        AlertKind kind,
        DeviceCategory category,
        string title,
        string message,
        int? batteryPercentage)
    {
        InitializeComponent();

        Color accent = kind switch
        {
            AlertKind.CriticalBattery => Color.FromRgb(239, 68, 68),
            AlertKind.LowBattery => Color.FromRgb(249, 115, 22),
            AlertKind.WarningBattery => Color.FromRgb(251, 191, 36),
            AlertKind.FullCharge => Color.FromRgb(52, 211, 153),
            AlertKind.Disconnected => Color.FromRgb(148, 163, 184),
            _ => Color.FromRgb(56, 189, 248)
        };

        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();
        var iconBgBrush = new SolidColorBrush(Color.FromArgb(38, accent.R, accent.G, accent.B));
        iconBgBrush.Freeze();

        IconView.Category = category;
        IconView.IconBrush = accentBrush;
        IconBg.Background = iconBgBrush;

        TitleText.Text = title;
        MessageText.Text = message;

        if (batteryPercentage.HasValue)
        {
            int pct = Math.Clamp(batteryPercentage.Value, 0, 100);
            BatteryText.Text = $"{pct}%";
            BatteryText.Foreground = accentBrush;
            BarTrack.Visibility = Visibility.Visible;
            BarFill.Background = accentBrush;
            Loaded += (_, _) =>
            {
                BarFill.Width = Math.Max(4, BarTrack.ActualWidth * (pct / 100.0));
            };
        }
        else
        {
            BatteryText.Visibility = Visibility.Collapsed;
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4600) };
        _timer.Tick += OnTimerTick;

        Closed += (_, _) =>
        {
            _isClosing = true;
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
        };

        Loaded += (_, _) =>
        {
            if (_isClosing) return;
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth - 12;
            double targetTop = wa.Bottom - ActualHeight - 12;

            if (!DbmBatteryRing.GlobalAnimationsEnabled)
            {
                Top = targetTop;
                Opacity = 1;
            }
            else
            {
                Top = targetTop + 18;
                Opacity = 0;

                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
                BeginAnimation(TopProperty, new DoubleAnimation(targetTop + 18, targetTop, TimeSpan.FromMilliseconds(260))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            }
            _timer.Start();
        };
    }

    private void OnTimerTick(object? sender, EventArgs e) => CloseWithFade();

    private void CloseWithFade()
    {
        if (_isClosing)
            return;
        _isClosing = true;
        _timer.Stop();

        if (!DbmBatteryRing.GlobalAnimationsEnabled)
        {
            Close();
            return;
        }

        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) =>
        {
            try { Close(); } catch { }
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void OnToastClick(object sender, MouseButtonEventArgs e)
    {
        ToastClicked?.Invoke(this, EventArgs.Empty);
        CloseWithFade();
    }

    private void OnDismissClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        CloseWithFade();
    }
}
