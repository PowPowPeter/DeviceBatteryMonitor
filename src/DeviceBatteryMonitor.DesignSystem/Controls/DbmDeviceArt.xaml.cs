using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.DesignSystem.Controls;

/// <summary>
/// Объёмные векторные иллюстрации типов устройств в стиле Logi Options+ без внешних картинок.
/// Отображают примерный внешний вид категории устройства (мышь, TWS, наушники, клавиатура, геймпад).
/// </summary>
public partial class DbmDeviceArt : UserControl
{
    public static readonly DependencyProperty CategoryProperty =
        DependencyProperty.Register(nameof(Category), typeof(DeviceCategory), typeof(DbmDeviceArt),
            new PropertyMetadata(DeviceCategory.Other, OnPropertyChanged));

    private static readonly SolidColorBrush DefaultGlowBrush = CreateDefaultGlowBrush();

    private static SolidColorBrush CreateDefaultGlowBrush()
    {
        var brush = new SolidColorBrush(Color.FromRgb(167, 139, 250));
        brush.Freeze();
        return brush;
    }

    public static readonly DependencyProperty GlowBrushProperty =
        DependencyProperty.Register(nameof(GlowBrush), typeof(Brush), typeof(DbmDeviceArt),
            new PropertyMetadata(DefaultGlowBrush, OnGlowChanged));

    public static readonly DependencyProperty ShowHaloProperty =
        DependencyProperty.Register(nameof(ShowHalo), typeof(bool), typeof(DbmDeviceArt),
            new PropertyMetadata(true, OnPropertyChanged));

    public static readonly DependencyProperty DimWhenDisconnectedProperty =
        DependencyProperty.Register(nameof(DimWhenDisconnected), typeof(bool), typeof(DbmDeviceArt),
            new PropertyMetadata(false, OnPropertyChanged));

    public DeviceCategory Category
    {
        get => (DeviceCategory)GetValue(CategoryProperty);
        set => SetValue(CategoryProperty, value);
    }

    public Brush GlowBrush
    {
        get => (Brush)GetValue(GlowBrushProperty);
        set => SetValue(GlowBrushProperty, value);
    }

    public bool ShowHalo
    {
        get => (bool)GetValue(ShowHaloProperty);
        set => SetValue(ShowHaloProperty, value);
    }

    public bool DimWhenDisconnected
    {
        get => (bool)GetValue(DimWhenDisconnectedProperty);
        set => SetValue(DimWhenDisconnectedProperty, value);
    }

    public DbmDeviceArt()
    {
        InitializeComponent();
        UpdateArt();
        UpdateHalo();
    }

    private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmDeviceArt art)
            art.UpdateArt();
    }

    private static void OnGlowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmDeviceArt art)
            art.UpdateHalo();
    }

    private void UpdateArt()
    {
        var cat = Category;
        MouseArt.Visibility = cat == DeviceCategory.Mouse ? Visibility.Visible : Visibility.Collapsed;
        EarbudsArt.Visibility = cat == DeviceCategory.Earbuds ? Visibility.Visible : Visibility.Collapsed;
        HeadphonesArt.Visibility = cat == DeviceCategory.Headphones ? Visibility.Visible : Visibility.Collapsed;
        KeyboardArt.Visibility = cat == DeviceCategory.Keyboard ? Visibility.Visible : Visibility.Collapsed;
        GamepadArt.Visibility = cat == DeviceCategory.Gamepad ? Visibility.Visible : Visibility.Collapsed;
        ControllerArt.Visibility = cat == DeviceCategory.Controller ? Visibility.Visible : Visibility.Collapsed;
        StylusArt.Visibility = cat == DeviceCategory.Stylus ? Visibility.Visible : Visibility.Collapsed;
        SpeakerArt.Visibility = cat == DeviceCategory.Speaker ? Visibility.Visible : Visibility.Collapsed;
        UniversalArt.Visibility = cat is DeviceCategory.Other or DeviceCategory.Unknown
            ? Visibility.Visible
            : Visibility.Collapsed;

        HaloEllipse.Visibility = ShowHalo ? Visibility.Visible : Visibility.Collapsed;
        ArtHost.Opacity = DimWhenDisconnected ? 0.62 : 1.0;
    }

    private void UpdateHalo()
    {
        Color c = GlowBrush is SolidColorBrush scb ? scb.Color : Color.FromRgb(167, 139, 250);
        var halo = new RadialGradientBrush(
            Color.FromArgb(140, c.R, c.G, c.B),
            Color.FromArgb(0, c.R, c.G, c.B));
        halo.Freeze();
        HaloEllipse.Fill = halo;
    }
}
