using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.DesignSystem.Controls;

public partial class DbmDeviceIcon : UserControl
{
    public static readonly DependencyProperty CategoryProperty =
        DependencyProperty.Register(nameof(Category), typeof(DeviceCategory), typeof(DbmDeviceIcon),
            new PropertyMetadata(DeviceCategory.Other, OnCategoryChanged));

    public static readonly DependencyProperty IconBrushProperty =
        DependencyProperty.Register(nameof(IconBrush), typeof(Brush), typeof(DbmDeviceIcon),
            new PropertyMetadata(Brushes.White));

    public DeviceCategory Category
    {
        get => (DeviceCategory)GetValue(CategoryProperty);
        set => SetValue(CategoryProperty, value);
    }

    public Brush IconBrush
    {
        get => (Brush)GetValue(IconBrushProperty);
        set => SetValue(IconBrushProperty, value);
    }

    public DbmDeviceIcon()
    {
        InitializeComponent();
        UpdateGlyph(Category);
    }

    private static void OnCategoryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmDeviceIcon icon && e.NewValue is DeviceCategory cat)
            icon.UpdateGlyph(cat);
    }

    private void UpdateGlyph(DeviceCategory cat)
    {
        MouseGlyph.Visibility = cat == DeviceCategory.Mouse ? Visibility.Visible : Visibility.Collapsed;
        KeyboardGlyph.Visibility = cat == DeviceCategory.Keyboard ? Visibility.Visible : Visibility.Collapsed;
        HeadphonesGlyph.Visibility = cat == DeviceCategory.Headphones ? Visibility.Visible : Visibility.Collapsed;
        EarbudsGlyph.Visibility = cat == DeviceCategory.Earbuds ? Visibility.Visible : Visibility.Collapsed;
        GamepadGlyph.Visibility = cat == DeviceCategory.Gamepad ? Visibility.Visible : Visibility.Collapsed;
        ControllerGlyph.Visibility = cat == DeviceCategory.Controller ? Visibility.Visible : Visibility.Collapsed;
        SpeakerGlyph.Visibility = cat == DeviceCategory.Speaker ? Visibility.Visible : Visibility.Collapsed;
        StylusGlyph.Visibility = cat == DeviceCategory.Stylus ? Visibility.Visible : Visibility.Collapsed;
        OtherGlyph.Visibility = cat is DeviceCategory.Unknown or DeviceCategory.Other ? Visibility.Visible : Visibility.Collapsed;
    }
}
