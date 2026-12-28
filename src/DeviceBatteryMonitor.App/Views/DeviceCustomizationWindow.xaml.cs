using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.App.ViewModels;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.App.Views;

public partial class DeviceCustomizationWindow : Window
{
    private static readonly string[] SwatchHexPalette =
    [
        "#5CC8FF", "#34D399", "#A78BFA", "#FBBF24",
        "#FB7185", "#F97316", "#FFFFFF", "#1E293B"
    ];

    private static readonly (AccentPreset Preset, string Label)[] AccentChoices =
    [
        (AccentPreset.Sky, "Небесный"),
        (AccentPreset.Emerald, "Изумрудный"),
        (AccentPreset.Violet, "Фиолетовый"),
        (AccentPreset.Amber, "Янтарный"),
        (AccentPreset.Rose, "Розовый")
    ];

    private readonly DeviceInfo _device;
    private readonly AppSettings _settings;
    private readonly Action<DeviceCustomizationUpdate> _applyDeviceCustomization;
    private readonly Action<string, int> _moveDeviceSortOrder;
    private readonly Action<Action<AppSettings>> _updateAppSettings;
    private readonly Action<AppThemeMode, AccentPreset>? _applyTheme;
    private readonly bool _animationsEnabled;

    private readonly AppThemeMode _initialTheme;
    private readonly AccentPreset _initialAccent;
    private AppThemeMode _selectedTheme;
    private AccentPreset _selectedAccent;
    private bool _saved;

    private int? _customWarning;
    private int? _customLow;
    private int? _customCritical;

    private bool _suppressUiEvents;
    private bool _isLoaded;
    private bool _isClosing;
    private bool _revertApplied;

    private readonly List<(string Hex, Border Ring)> _iconSwatches = [];
    private readonly List<(string Hex, Border Ring)> _batterySwatches = [];
    private readonly List<(AccentPreset Preset, Border Ring, Ellipse Dot)> _accentChips = [];

    public DeviceCustomizationWindow(
        DeviceInfo device,
        AppSettings settings,
        Action<DeviceCustomizationUpdate> applyDeviceCustomization,
        Action<string, int> moveDeviceSortOrder,
        Action<Action<AppSettings>> updateAppSettings,
        Action<AppThemeMode, AccentPreset>? applyTheme = null,
        bool startOnAnalytics = false)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(applyDeviceCustomization);
        ArgumentNullException.ThrowIfNull(moveDeviceSortOrder);
        ArgumentNullException.ThrowIfNull(updateAppSettings);

        _device = device;
        _settings = settings;
        _applyDeviceCustomization = applyDeviceCustomization;
        _moveDeviceSortOrder = moveDeviceSortOrder;
        _updateAppSettings = updateAppSettings;
        _applyTheme = applyTheme;
        _animationsEnabled = settings.AnimationsEnabled;

        _initialTheme = settings.Theme;
        _initialAccent = settings.AccentPreset;
        _selectedTheme = settings.Theme;
        _selectedAccent = settings.AccentPreset;

        _suppressUiEvents = true;
        InitializeComponent();

        PopulateComboBoxes();
        BuildSwatchRow(IconSwatchesPanel, _iconSwatches, OnIconSwatchClicked);
        BuildSwatchRow(BatterySwatchesPanel, _batterySwatches, OnBatterySwatchClicked);
        BuildAccentPresetRow();
        LoadInitialState();
        _suppressUiEvents = false;

        if (startOnAnalytics)
        {
            AnalyticsTabRadio.IsChecked = true;
            ApplyTabVisual(isAnalytics: true, animate: false);
        }
        else
        {
            DevicesTabRadio.IsChecked = true;
            ApplyTabVisual(isAnalytics: false, animate: false);
        }

        UpdateThemeAwareVisuals();
        RefreshLivePreview();

        if (_animationsEnabled)
        {
            PanelRoot.Opacity = 0;
            EntranceScale.ScaleX = 0.965;
            EntranceScale.ScaleY = 0.965;
            EntranceShift.Y = 8;
        }

        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_isClosing)
            return;

        _isLoaded = true;
        ClampWindowToScreen();

        if (_animationsEnabled)
            PlayEntranceAnimation();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isClosing = true;
        Loaded -= OnWindowLoaded;
        Closing -= OnWindowClosing;

        if (!_revertApplied && !_saved && (_selectedTheme != _initialTheme || _selectedAccent != _initialAccent))
        {
            _revertApplied = true;
            _applyTheme?.Invoke(_initialTheme, _initialAccent);
        }
    }

    private void ClampWindowToScreen()
    {
        var workArea = SystemParameters.WorkArea;
        MaxHeight = Math.Min(720, Math.Max(420, workArea.Height - 24));
        UpdateLayout();

        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Math.Min(MaxHeight, 640);

        Rect bounds;
        if (Owner is { IsVisible: true } owner)
        {
            double ownerLeft = owner.WindowState == WindowState.Maximized ? workArea.Left : owner.Left;
            double ownerTop = owner.WindowState == WindowState.Maximized ? workArea.Top : owner.Top;
            double ownerWidth = owner.WindowState == WindowState.Maximized ? workArea.Width : owner.ActualWidth;
            double ownerHeight = owner.WindowState == WindowState.Maximized ? workArea.Height : owner.ActualHeight;

            Left = ownerLeft + (ownerWidth - w) / 2.0;
            Top = ownerTop + (ownerHeight - h) / 2.0;

            var ownerRect = new Rect(ownerLeft, ownerTop, Math.Max(1, ownerWidth), Math.Max(1, ownerHeight));
            bounds = ownerRect.IntersectsWith(workArea)
                ? workArea
                : new Rect(
                    SystemParameters.VirtualScreenLeft,
                    SystemParameters.VirtualScreenTop,
                    SystemParameters.VirtualScreenWidth,
                    SystemParameters.VirtualScreenHeight);
        }
        else
        {
            Left = workArea.Left + (workArea.Width - w) / 2.0;
            Top = workArea.Top + (workArea.Height - h) / 2.0;
            bounds = workArea;
        }

        double maxLeft = Math.Max(bounds.Left, bounds.Right - w);
        double maxTop = Math.Max(bounds.Top, bounds.Bottom - h);
        Left = Math.Clamp(Left, bounds.Left, maxLeft);
        Top = Math.Clamp(Top, bounds.Top, maxTop);
    }

    private void PlayEntranceAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(190);

        PanelRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        EntranceScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, duration) { EasingFunction = ease });
        EntranceScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, duration) { EasingFunction = ease });
        EntranceShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = ease });
    }

    private void PopulateComboBoxes()
    {
        var categories = new List<SelectOption<DeviceCategory?>>
        {
            new(null, $"Авто ({FormatCategory(_device.AutoCategory)})"),
            new(DeviceCategory.Mouse, "Мышь"),
            new(DeviceCategory.Keyboard, "Клавиатура"),
            new(DeviceCategory.Headphones, "Наушники"),
            new(DeviceCategory.Earbuds, "TWS-наушники"),
            new(DeviceCategory.Gamepad, "Геймпад"),
            new(DeviceCategory.Controller, "Контроллер")
        };

        if (_device.CustomCategory == DeviceCategory.Speaker)
            categories.Add(new(DeviceCategory.Speaker, "Колонка"));
        if (_device.CustomCategory == DeviceCategory.Stylus)
            categories.Add(new(DeviceCategory.Stylus, "Стилус"));

        categories.Add(new(DeviceCategory.Other, "Универсальное устройство"));

        CategoryBox.ItemsSource = categories;

        AnalyticsRangeBox.ItemsSource = new List<SelectOption<HistoryTimeRange>>
        {
            new(HistoryTimeRange.Day, "За сутки"),
            new(HistoryTimeRange.Week, "За неделю"),
            new(HistoryTimeRange.Month, "За месяц"),
            new(HistoryTimeRange.All, "За всё время")
        };
    }

    private void LoadInitialState()
    {
        NameBox.Text = _device.CustomName ?? string.Empty;

        CategoryBox.SelectedValue = _device.CustomCategory;
        if (CategoryBox.SelectedItem is null)
            CategoryBox.SelectedIndex = 0;

        IconHexBox.Text = _device.CustomIconColorHex ?? string.Empty;
        BatteryHexBox.Text = _device.CustomBatteryColorHex ?? string.Empty;

        ShowInTrayCheck.IsChecked = _device.ShowInTrayPanel;
        ShowInCompactCheck.IsChecked = _device.ShowInCompactPanel;
        ShowInHudCheck.IsChecked = _device.ShowInHud;
        MuteNotificationsCheck.IsChecked = _device.NotificationsMuted;

        _customWarning = _device.CustomWarningThreshold;
        _customLow = _device.CustomLowBatteryThreshold;
        _customCritical = _device.CustomCriticalThreshold;
        SyncThresholdSlidersFromState();

        ZoneGoodHexBox.Text = _device.CustomGoodColorHex ?? string.Empty;
        ZoneMediumHexBox.Text = _device.CustomMediumColorHex ?? string.Empty;
        ZoneLowHexBox.Text = _device.CustomLowZoneColorHex ?? string.Empty;
        ZoneCriticalHexBox.Text = _device.CustomCriticalColorHex ?? string.Empty;

        AnalyticsRangeBox.SelectedValue = _settings.DefaultAnalyticsRange;
        if (AnalyticsRangeBox.SelectedItem is null)
            AnalyticsRangeBox.SelectedIndex = 3;

        ShowDrainRateCheck.IsChecked = _settings.AnalyticsShowDrainRate;
        ShowRuntimeCheck.IsChecked = _settings.AnalyticsShowRuntime;
        ShowEventsCheck.IsChecked = _settings.AnalyticsShowEvents;
        ShowGridLinesCheck.IsChecked = _settings.AnalyticsShowGridLines;

        TrayCompactCheck.IsChecked = _settings.TrayCompactMode;
        TrayHideDisconnectedCheck.IsChecked = _settings.TrayHideDisconnected;

        SyncThemeRadios();
    }

    private void BuildSwatchRow(Panel host, List<(string Hex, Border Ring)> list, Action<string> onSelected)
    {
        host.Children.Clear();
        list.Clear();

        foreach (string hex in SwatchHexPalette)
        {
            var color = ParseColor(hex) ?? Colors.White;
            var swatchBrush = FreezeBrush(color);

            var dot = new Ellipse
            {
                Width = 16,
                Height = 16,
                Fill = swatchBrush,
                Stroke = FreezeBrush(hex.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase)
                    ? Color.FromArgb(110, 100, 116, 139)
                    : Color.FromArgb(90, 255, 255, 255)),
                StrokeThickness = 0.8
            };

            var ring = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1.8),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(0, 0, 3, 0),
                Background = Brushes.Transparent,
                Child = dot,
                Cursor = Cursors.Hand,
                ToolTip = hex
            };

            string captured = hex;
            var btn = new Button
            {
                Content = ring,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Focusable = true,
                Cursor = Cursors.Hand,
                ToolTip = hex,
                Template = CreateBareButtonTemplate()
            };
            btn.Click += (_, _) => onSelected(captured);

            host.Children.Add(btn);
            list.Add((hex, ring));
        }
    }

    private void BuildAccentPresetRow()
    {
        AccentPresetsPanel.Children.Clear();
        _accentChips.Clear();

        foreach (var (preset, label) in AccentChoices)
        {
            var (accentColor, _, _, _) = ThemeService.GetAccentColors(preset, IsDarkActive());
            var dot = new Ellipse
            {
                Width = 16,
                Height = 16,
                Fill = FreezeBrush(accentColor)
            };

            var ring = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1.8),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(4, 0, 0, 0),
                Child = dot,
                Cursor = Cursors.Hand
            };

            var captured = preset;
            var btn = new Button
            {
                Content = ring,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = label,
                Template = CreateBareButtonTemplate()
            };
            btn.Click += (_, _) => ApplyLiveTheme(_selectedTheme, captured);

            AccentPresetsPanel.Children.Add(btn);
            _accentChips.Add((preset, ring, dot));
        }
    }

    private static ControlTemplate CreateBareButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        template.VisualTree = presenter;
        return template;
    }

    // ==================== TAB NAVIGATION ====================

    private void OnTabChanged(object sender, RoutedEventArgs e)
    {
        if (!_isLoaded)
            return;

        bool isAnalytics = AnalyticsTabRadio.IsChecked == true;
        ApplyTabVisual(isAnalytics, animate: _animationsEnabled);
    }

    private void ApplyTabVisual(bool isAnalytics, bool animate)
    {
        if (DevicesTabPanel is null || AnalyticsTabPanel is null || TabIndicatorShift is null)
            return;

        DevicesTabPanel.Visibility = isAnalytics ? Visibility.Collapsed : Visibility.Visible;
        AnalyticsTabPanel.Visibility = isAnalytics ? Visibility.Visible : Visibility.Collapsed;

        double targetX = isAnalytics ? 128.0 : 0.0;
        if (animate)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TabIndicatorShift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(185)) { EasingFunction = ease });
        }
        else
        {
            TabIndicatorShift.BeginAnimation(TranslateTransform.XProperty, null);
            TabIndicatorShift.X = targetX;
        }
    }

    // ==================== LIVE PREVIEW & COLORS ====================

    private void OnNameTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressUiEvents && !_isClosing)
            RefreshLivePreview();
    }

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressUiEvents)
            RefreshLivePreview();
    }

    private void OnIconSwatchClicked(string hex)
    {
        _suppressUiEvents = true;
        IconHexBox.Text = hex;
        _suppressUiEvents = false;
        HideValidationError();
        RefreshLivePreview();
    }

    private void OnBatterySwatchClicked(string hex)
    {
        _suppressUiEvents = true;
        BatteryHexBox.Text = hex;
        _suppressUiEvents = false;
        HideValidationError();
        RefreshLivePreview();
    }

    private void OnIconHexChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressUiEvents)
            RefreshLivePreview();
    }

    private void OnBatteryHexChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressUiEvents)
            RefreshLivePreview();
    }

    private void OnZoneHexChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressUiEvents)
            RefreshLivePreview();
    }

    private void OnResetIconColor(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        IconHexBox.Text = string.Empty;
        _suppressUiEvents = false;
        RefreshLivePreview();
    }

    private void OnResetBatteryColor(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        BatteryHexBox.Text = string.Empty;
        _suppressUiEvents = false;
        RefreshLivePreview();
    }

    private void OnResetZones(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        ZoneGoodHexBox.Text = string.Empty;
        ZoneMediumHexBox.Text = string.Empty;
        ZoneLowHexBox.Text = string.Empty;
        ZoneCriticalHexBox.Text = string.Empty;
        _suppressUiEvents = false;
        RefreshLivePreview();
    }

    private void OnResetAllColors(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        IconHexBox.Text = string.Empty;
        BatteryHexBox.Text = string.Empty;
        ZoneGoodHexBox.Text = string.Empty;
        ZoneMediumHexBox.Text = string.Empty;
        ZoneLowHexBox.Text = string.Empty;
        ZoneCriticalHexBox.Text = string.Empty;
        _suppressUiEvents = false;
        HideValidationError();
        RefreshLivePreview();
    }

    private void RefreshLivePreview()
    {
        if (_isClosing)
            return;

        string displayName = string.IsNullOrWhiteSpace(NameBox.Text) ? _device.OriginalName : NameBox.Text.Trim();
        PreviewNameText.Text = string.IsNullOrWhiteSpace(displayName) ? "Устройство" : displayName;

        var selectedCat = CategoryBox.SelectedValue is DeviceCategory c ? c : _device.AutoCategory;
        string catLabel = FormatCategory(selectedCat);
        string connLabel = FormatConnection(_device.ConnectionKind);
        PreviewSubtitleText.Text = $"{catLabel} · {connLabel}";

        var accentBrush = GetDynamicBrush("AccentBrush", Color.FromRgb(92, 200, 255));
        var dangerBrush = GetDynamicBrush("DangerBrush", Color.FromRgb(251, 113, 133));
        var goodBrush = GetDynamicBrush("GoodBrush", Color.FromRgb(52, 211, 153));
        var warnBrush = GetDynamicBrush("WarningBrush", Color.FromRgb(251, 191, 36));
        var borderStrong = GetDynamicBrush("BorderStrongBrush", Color.FromArgb(80, 148, 163, 184));
        var textTertiary = GetDynamicBrush("TextTertiaryBrush", Color.FromRgb(120, 128, 150));

        // Icon color validation + swatch highlight
        string? iconHex = ValidateAndStyleHexBox(IconHexBox, out bool iconInvalid, borderStrong, dangerBrush);
        var resolvedIconBrush = iconHex is not null ? FreezeBrush(ParseColor(iconHex)!.Value) : accentBrush;
        IconHexDot.Fill = resolvedIconBrush;
        HighlightActiveSwatch(_iconSwatches, iconHex, accentBrush);

        // Battery indicator color validation + swatch highlight
        string? batHex = ValidateAndStyleHexBox(BatteryHexBox, out bool batInvalid, borderStrong, dangerBrush);
        HighlightActiveSwatch(_batterySwatches, batHex, accentBrush);

        // Zone color validation + dots
        string? goodHex = ValidateAndStyleHexBox(ZoneGoodHexBox, out bool goodInv, borderStrong, dangerBrush);
        string? medHex = ValidateAndStyleHexBox(ZoneMediumHexBox, out bool medInv, borderStrong, dangerBrush);
        string? lowHex = ValidateAndStyleHexBox(ZoneLowHexBox, out bool lowInv, borderStrong, dangerBrush);
        string? critHex = ValidateAndStyleHexBox(ZoneCriticalHexBox, out bool critInv, borderStrong, dangerBrush);

        var zoneGoodBrush = goodHex is not null ? FreezeBrush(ParseColor(goodHex)!.Value) : goodBrush;
        var zoneMedBrush = medHex is not null ? FreezeBrush(ParseColor(medHex)!.Value) : warnBrush;
        var zoneLowBrush = lowHex is not null ? FreezeBrush(ParseColor(lowHex)!.Value) : FreezeBrush(Color.FromRgb(249, 115, 22));
        var zoneCritBrush = critHex is not null ? FreezeBrush(ParseColor(critHex)!.Value) : dangerBrush;

        ZoneGoodDot.Fill = zoneGoodBrush;
        ZoneMediumDot.Fill = zoneMedBrush;
        ZoneLowDot.Fill = zoneLowBrush;
        ZoneCriticalDot.Fill = zoneCritBrush;
        LowThresholdDot.Fill = zoneLowBrush;

        if (!iconInvalid && !batInvalid && !goodInv && !medInv && !lowInv && !critInv)
            HideValidationError();

        // Device art preview
        PreviewArt.Category = selectedCat;
        PreviewArt.GlowBrush = resolvedIconBrush;
        PreviewArt.DimWhenDisconnected = !_device.IsConnected;

        // Battery ring & status preview (NEVER fabricate a percentage!)
        int? realPct = _device.DisplayPercentage;
        int effWarn = _customWarning ?? Math.Clamp(_settings.WarningBatteryThreshold, 10, 80);
        int effLow = _customLow ?? Math.Clamp(_settings.LowBatteryThreshold, 5, 50);
        int effCrit = _customCritical ?? Math.Clamp(_settings.CriticalBatteryThreshold, 5, 30);

        Brush resolvedRingBrush;
        if (batHex is not null)
        {
            resolvedRingBrush = FreezeBrush(ParseColor(batHex)!.Value);
        }
        else if (realPct.HasValue)
        {
            int p = realPct.Value;
            resolvedRingBrush = p <= effCrit ? zoneCritBrush
                : p <= effLow ? zoneLowBrush
                : p <= effWarn ? zoneMedBrush
                : zoneGoodBrush;
        }
        else
        {
            resolvedRingBrush = zoneGoodBrush;
        }

        BatteryHexDot.Fill = resolvedRingBrush;
        if (batHex is not null)
        {
            PreviewChargeDot.Fill = resolvedRingBrush;
            PreviewChargeHexLabel.Text = $"Индикатор: {batHex}";
            PreviewChargeColorPill.Visibility = Visibility.Visible;
        }
        else
        {
            PreviewChargeColorPill.Visibility = Visibility.Collapsed;
        }

        PreviewRing.AccentBrush = resolvedRingBrush;
        PreviewRing.TrackBrush = GetDynamicBrush("TrackBgBrush", Color.FromArgb(40, 148, 163, 184));
        PreviewRing.IsCharging = _device.IsCharging;
        PreviewRing.Percentage = realPct;
        PreviewRing.ValueText = realPct.HasValue ? $"{realPct.Value}%" : "—";

        if (_device.IsConnected)
        {
            PreviewStatusDot.Fill = _device.IsCharging ? GetDynamicBrush("ChargingBrush", Color.FromRgb(56, 189, 248)) : goodBrush;
            PreviewStatusText.Text = _device.IsCharging ? "Заряжается"
                : realPct.HasValue ? (_device.IsBatteryFromCache ? $"Подключено · кэш {realPct}%" : "Подключено")
                : "Подключено · нет данных";
        }
        else
        {
            PreviewStatusDot.Fill = textTertiary;
            PreviewStatusText.Text = realPct.HasValue ? $"Отключено · посл. {realPct}%" : "Отключено";
        }
    }

    private static string? ValidateAndStyleHexBox(TextBox box, out bool isInvalid, Brush normalBorder, Brush errorBorder)
    {
        string raw = box.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            isInvalid = false;
            box.BorderBrush = normalBorder;
            return null;
        }

        string? normalized = DeviceInfo.NormalizeHexColor(raw);
        isInvalid = normalized is null;
        box.BorderBrush = isInvalid ? errorBorder : normalBorder;
        return normalized;
    }

    private static void HighlightActiveSwatch(List<(string Hex, Border Ring)> swatches, string? normalizedHex, Brush accentBrush)
    {
        foreach (var (hex, ring) in swatches)
        {
            bool active = normalizedHex is not null && hex.Equals(normalizedHex, StringComparison.OrdinalIgnoreCase);
            ring.BorderBrush = active ? accentBrush : Brushes.Transparent;
        }
    }

    // ==================== ORDER & THRESHOLDS ====================

    private void OnMoveUp(object sender, RoutedEventArgs e)
    {
        if (_isClosing) return;
        _moveDeviceSortOrder(_device.Id, -1);
        OrderStatusText.Text = "↑ Порядок обновлён";
    }

    private void OnMoveDown(object sender, RoutedEventArgs e)
    {
        if (_isClosing) return;
        _moveDeviceSortOrder(_device.Id, 1);
        OrderStatusText.Text = "↓ Порядок обновлён";
    }

    private void SyncThresholdSlidersFromState()
    {
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;

        int warn = _customWarning ?? Math.Clamp(_settings.WarningBatteryThreshold, 10, 80);
        int low = _customLow ?? Math.Clamp(_settings.LowBatteryThreshold, 5, 50);
        int crit = _customCritical ?? Math.Clamp(_settings.CriticalBatteryThreshold, 5, 30);

        WarningSlider.Value = warn;
        LowSlider.Value = low;
        CriticalSlider.Value = crit;

        WarningValueText.Text = $"{warn}%";
        LowValueText.Text = $"{low}%";
        CriticalValueText.Text = $"{crit}%";

        WarningModeText.Text = _customWarning.HasValue ? "свой" : "авто";
        LowModeText.Text = _customLow.HasValue ? "свой" : "авто";
        CriticalModeText.Text = _customCritical.HasValue ? "свой" : "авто";

        var accent = GetDynamicBrush("AccentBrush", Color.FromRgb(92, 200, 255));
        var muted = GetDynamicBrush("TextTertiaryBrush", Color.FromRgb(120, 128, 150));
        WarningModeText.Foreground = _customWarning.HasValue ? accent : muted;
        LowModeText.Foreground = _customLow.HasValue ? accent : muted;
        CriticalModeText.Foreground = _customCritical.HasValue ? accent : muted;

        _suppressUiEvents = prev;
    }

    private void OnWarningSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !_isLoaded) return;
        int clamped = Math.Clamp((int)Math.Round(e.NewValue), 10, 80);
        if (Math.Abs(WarningSlider.Value - clamped) > 0.01)
        {
            _suppressUiEvents = true;
            WarningSlider.Value = clamped;
            _suppressUiEvents = false;
        }
        _customWarning = clamped;
        WarningValueText.Text = $"{clamped}%";
        WarningModeText.Text = "свой";
        WarningModeText.Foreground = GetDynamicBrush("AccentBrush", Color.FromRgb(92, 200, 255));
        RefreshLivePreview();
    }

    private void OnLowSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !_isLoaded) return;
        int clamped = Math.Clamp((int)Math.Round(e.NewValue), 5, 50);
        if (Math.Abs(LowSlider.Value - clamped) > 0.01)
        {
            _suppressUiEvents = true;
            LowSlider.Value = clamped;
            _suppressUiEvents = false;
        }
        _customLow = clamped;
        LowValueText.Text = $"{clamped}%";
        LowModeText.Text = "свой";
        LowModeText.Foreground = GetDynamicBrush("AccentBrush", Color.FromRgb(92, 200, 255));
        RefreshLivePreview();
    }

    private void OnCriticalSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !_isLoaded) return;
        int clamped = Math.Clamp((int)Math.Round(e.NewValue), 5, 30);
        if (Math.Abs(CriticalSlider.Value - clamped) > 0.01)
        {
            _suppressUiEvents = true;
            CriticalSlider.Value = clamped;
            _suppressUiEvents = false;
        }
        _customCritical = clamped;
        CriticalValueText.Text = $"{clamped}%";
        CriticalModeText.Text = "свой";
        CriticalModeText.Foreground = GetDynamicBrush("AccentBrush", Color.FromRgb(92, 200, 255));
        RefreshLivePreview();
    }

    private void OnResetThresholds(object sender, RoutedEventArgs e)
    {
        _customWarning = null;
        _customLow = null;
        _customCritical = null;
        SyncThresholdSlidersFromState();
        RefreshLivePreview();
    }

    // ==================== LIVE THEME & ACCENT ====================

    private void SyncThemeRadios()
    {
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        ThemeDarkRadio.IsChecked = _selectedTheme == AppThemeMode.Dark;
        ThemeLightRadio.IsChecked = _selectedTheme == AppThemeMode.Light;
        ThemeSystemRadio.IsChecked = _selectedTheme == AppThemeMode.System;
        _suppressUiEvents = prev;
    }

    private void OnThemeRadioChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var mode = ThemeLightRadio.IsChecked == true ? AppThemeMode.Light
            : ThemeSystemRadio.IsChecked == true ? AppThemeMode.System
            : AppThemeMode.Dark;

        ApplyLiveTheme(mode, _selectedAccent);
    }

    private void OnQuickThemeToggle(object sender, RoutedEventArgs e)
    {
        var next = IsDarkActive() ? AppThemeMode.Light : AppThemeMode.Dark;
        ApplyLiveTheme(next, _selectedAccent);
    }

    private void ApplyLiveTheme(AppThemeMode mode, AccentPreset accent)
    {
        if (_isClosing) return;
        _selectedTheme = mode;
        _selectedAccent = accent;
        SyncThemeRadios();
        _applyTheme?.Invoke(mode, accent);
        UpdateThemeAwareVisuals();
        RefreshLivePreview();
    }

    private void UpdateThemeAwareVisuals()
    {
        bool isDark = IsDarkActive();
        // Sun glyph when dark (switch to light), moon glyph when light (switch to dark)
        QuickThemeIcon.Text = isDark ? "\uE706" : "\uE708";
        QuickThemeBtn.ToolTip = isDark ? "Переключить на светлую тему" : "Переключить на тёмную тему";

        PanelShadow.Opacity = isDark ? 0.40 : 0.19;
        PanelShadow.Color = isDark ? Color.FromRgb(4, 3, 12) : Color.FromRgb(15, 23, 42);

        var accentBrush = GetDynamicBrush("AccentBrush", Color.FromRgb(92, 200, 255));
        if (accentBrush is SolidColorBrush scb)
            TabIndicatorGlow.Color = scb.Color;
        TabIndicatorGlow.Opacity = isDark ? 0.72 : 0.35;

        foreach (var (preset, ring, dot) in _accentChips)
        {
            var (c, _, _, _) = ThemeService.GetAccentColors(preset, isDark);
            dot.Fill = FreezeBrush(c);
            ring.BorderBrush = preset == _selectedAccent ? accentBrush : Brushes.Transparent;
        }
    }

    private bool IsDarkActive()
    {
        if (TryFindResource("SurfaceElevatedColor") is Color c)
        {
            double luma = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            return luma < 128;
        }
        return _selectedTheme != AppThemeMode.Light;
    }

    // ==================== SAVE / CANCEL / CHROME ====================

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_isClosing)
            return;

        if (!TryNormalizeOptionalHex(IconHexBox, "Цвет иконки", out string? iconHex) ||
            !TryNormalizeOptionalHex(BatteryHexBox, "Цвет заряда", out string? batteryHex) ||
            !TryNormalizeOptionalHex(ZoneGoodHexBox, "Зона «Хороший»", out string? goodHex) ||
            !TryNormalizeOptionalHex(ZoneMediumHexBox, "Зона «Средний»", out string? mediumHex) ||
            !TryNormalizeOptionalHex(ZoneLowHexBox, "Зона «Низкий»", out string? lowHex) ||
            !TryNormalizeOptionalHex(ZoneCriticalHexBox, "Зона «Крит.»", out string? criticalHex))
        {
            return;
        }

        var update = new DeviceCustomizationUpdate
        {
            DeviceId = _device.Id,
            CustomName = string.IsNullOrWhiteSpace(NameBox.Text) ? null : NameBox.Text.Trim(),
            CustomCategory = CategoryBox.SelectedValue is DeviceCategory cat ? cat : null,
            CustomIconColorHex = iconHex,
            CustomBatteryColorHex = batteryHex,
            ShowInTrayPanel = ShowInTrayCheck.IsChecked == true,
            ShowInCompactPanel = ShowInCompactCheck.IsChecked == true,
            ShowInHud = ShowInHudCheck.IsChecked == true,
            NotificationsMuted = MuteNotificationsCheck.IsChecked == true,
            SortOrder = _device.SortOrder,
            CustomWarningThreshold = _customWarning,
            CustomLowBatteryThreshold = _customLow,
            CustomCriticalThreshold = _customCritical,
            CustomGoodColorHex = goodHex,
            CustomMediumColorHex = mediumHex,
            CustomLowZoneColorHex = lowHex,
            CustomCriticalColorHex = criticalHex
        };

        var selectedRange = AnalyticsRangeBox.SelectedValue is HistoryTimeRange range
            ? range
            : _settings.DefaultAnalyticsRange;
        bool showDrain = ShowDrainRateCheck.IsChecked == true;
        bool showRuntime = ShowRuntimeCheck.IsChecked == true;
        bool showEvents = ShowEventsCheck.IsChecked == true;
        bool showGrid = ShowGridLinesCheck.IsChecked == true;
        bool trayCompact = TrayCompactCheck.IsChecked == true;
        bool trayHideDisc = TrayHideDisconnectedCheck.IsChecked == true;
        var theme = _selectedTheme;
        var accent = _selectedAccent;

        _saved = true;
        _applyDeviceCustomization(update);
        _updateAppSettings(s =>
        {
            s.DefaultAnalyticsRange = selectedRange;
            s.AnalyticsShowDrainRate = showDrain;
            s.AnalyticsShowRuntime = showRuntime;
            s.AnalyticsShowEvents = showEvents;
            s.AnalyticsShowGridLines = showGrid;
            s.TrayCompactMode = trayCompact;
            s.TrayHideDisconnected = trayHideDisc;
            if (theme != _initialTheme)
                s.Theme = theme;
            if (accent != _initialAccent)
                s.AccentPreset = accent;
        });

        CloseSafely();
    }

    private bool TryNormalizeOptionalHex(TextBox box, string fieldName, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(box.Text))
        {
            normalized = null;
            return true;
        }

        normalized = DeviceInfo.NormalizeHexColor(box.Text);
        if (normalized is not null)
            return true;

        DevicesTabRadio.IsChecked = true;
        ApplyTabVisual(isAnalytics: false, animate: _animationsEnabled);
        ValidationText.Text = $"{fieldName}: некорректный HEX-цвет (пример: #5CC8FF или #ABC)";
        ValidationBanner.Visibility = Visibility.Visible;
        box.Focus();
        box.SelectAll();
        return false;
    }

    private void HideValidationError()
    {
        if (ValidationBanner is not null)
            ValidationBanner.Visibility = Visibility.Collapsed;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => CloseSafely();

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseSafely();
        }
    }

    private void CloseSafely()
    {
        if (_isClosing)
            return;

        Close();
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    // ==================== HELPERS ====================

    private Brush GetDynamicBrush(string key, Color fallback) =>
        TryFindResource(key) as Brush ?? FreezeBrush(fallback);

    private static SolidColorBrush FreezeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color? ParseColor(string hex)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return null;
        }
    }

    private static string FormatCategory(DeviceCategory cat) => cat switch
    {
        DeviceCategory.Mouse => "Мышь",
        DeviceCategory.Keyboard => "Клавиатура",
        DeviceCategory.Headphones => "Наушники",
        DeviceCategory.Earbuds => "TWS-наушники",
        DeviceCategory.Gamepad => "Геймпад",
        DeviceCategory.Controller => "Контроллер",
        DeviceCategory.Speaker => "Колонка",
        DeviceCategory.Stylus => "Стилус",
        _ => "Универсальное устройство"
    };

    private static string FormatConnection(ConnectionKind kind) => kind switch
    {
        ConnectionKind.Bluetooth => "Bluetooth",
        ConnectionKind.BluetoothLe => "Bluetooth LE",
        ConnectionKind.UsbReceiver => "USB-ресивер 2.4 ГГц",
        ConnectionKind.UsbWired => "Проводное USB",
        _ => "Неизвестное подключение"
    };
}
