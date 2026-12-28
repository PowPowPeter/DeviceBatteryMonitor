using System.Windows;
using DeviceBatteryMonitor.App.ViewModels;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.App.Views;

public partial class RenameDeviceDialog : Window
{
    public string? CustomName { get; private set; }
    public DeviceCategory? SelectedCategory { get; private set; }
    public int? CustomLowThreshold { get; private set; }
    public bool NotificationsMuted { get; private set; }
    public bool ShowInHud { get; private set; } = true;

    public RenameDeviceDialog(
        string originalName,
        string? currentCustomName,
        DeviceCategory? currentCustomCategory,
        DeviceCategory autoCategory,
        int? currentCustomThreshold = null,
        bool currentMuted = false,
        int globalThreshold = 20,
        bool currentShowInHud = true)
    {
        InitializeComponent();

        NameBox.Text = currentCustomName ?? string.Empty;
        NameBox.SelectAll();

        var items = new List<SelectOption<DeviceCategory?>>
        {
            new(null, $"Автоматически ({FormatCategory(autoCategory)})"),
            new(DeviceCategory.Mouse, "Мышь"),
            new(DeviceCategory.Keyboard, "Клавиатура"),
            new(DeviceCategory.Headphones, "Наушники"),
            new(DeviceCategory.Earbuds, "TWS-наушники"),
            new(DeviceCategory.Gamepad, "Геймпад"),
            new(DeviceCategory.Speaker, "Колонка"),
            new(DeviceCategory.Stylus, "Стилус"),
            new(DeviceCategory.Other, "Другое устройство")
        };

        CategoryBox.ItemsSource = items;
        CategoryBox.SelectedValue = currentCustomCategory;
        if (CategoryBox.SelectedItem is null)
            CategoryBox.SelectedIndex = 0;

        ShowInHudCheckBox.IsChecked = currentShowInHud;
        MuteCheckBox.IsChecked = currentMuted;
        CustomThresholdCheckBox.IsChecked = currentCustomThreshold.HasValue;
        ThresholdSlider.Value = currentCustomThreshold ?? Math.Clamp(globalThreshold, 5, 50);
        ThresholdSliderPanel.IsEnabled = currentCustomThreshold.HasValue;
        ThresholdValueText.Text = $"{(int)ThresholdSlider.Value}%";

        Loaded += (_, _) => NameBox.Focus();
    }

    private void OnThresholdToggleChanged(object sender, RoutedEventArgs e)
    {
        if (ThresholdSliderPanel is not null)
            ThresholdSliderPanel.IsEnabled = CustomThresholdCheckBox.IsChecked == true;
    }

    private void OnThresholdSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ThresholdValueText is not null)
            ThresholdValueText.Text = $"{(int)Math.Round(e.NewValue)}%";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        CustomName = string.IsNullOrWhiteSpace(NameBox.Text) ? null : NameBox.Text.Trim();
        SelectedCategory = CategoryBox.SelectedValue is DeviceCategory cat ? cat : null;
        CustomLowThreshold = CustomThresholdCheckBox.IsChecked == true ? (int)Math.Round(ThresholdSlider.Value) : null;
        NotificationsMuted = MuteCheckBox.IsChecked == true;
        ShowInHud = ShowInHudCheckBox.IsChecked == true;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private static string FormatCategory(DeviceCategory cat) => cat switch
    {
        DeviceCategory.Mouse => "Мышь",
        DeviceCategory.Keyboard => "Клавиатура",
        DeviceCategory.Headphones => "Наушники",
        DeviceCategory.Earbuds => "TWS-наушники",
        DeviceCategory.Gamepad => "Геймпад",
        DeviceCategory.Speaker => "Колонка",
        DeviceCategory.Stylus => "Стилус",
        _ => "Устройство"
    };
}
