using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;

namespace DeviceBatteryMonitor.App.ViewModels;

public sealed class DeviceCardViewModel : ObservableObject
{
    private static readonly Color GoodDark = Color.FromRgb(52, 211, 153);
    private static readonly Color GoodLight = Color.FromRgb(5, 150, 105);
    private static readonly Color MedDark = Color.FromRgb(251, 191, 36);
    private static readonly Color MedLight = Color.FromRgb(217, 119, 6);
    private static readonly Color LowDark = Color.FromRgb(248, 113, 113);
    private static readonly Color LowLight = Color.FromRgb(220, 38, 38);
    private static readonly Color ChargingDark = Color.FromRgb(56, 189, 248);
    private static readonly Color ChargingLight = Color.FromRgb(2, 132, 199);
    private static readonly Color UnknownColor = Color.FromRgb(128, 138, 156);

    public string Id { get; }
    public DeviceInfo Model { get; private set; }
    private bool _isDarkTheme;
    private int _lowThreshold;
    private int _warningThreshold = 30;
    private int _criticalThreshold = 10;
    private bool _isSelected;
    private readonly LocalizationService? _loc;
    private CardDensity _density = CardDensity.Comfortable;
    private bool _showProgressBar = true;
    private bool _showSource = true;
    private bool _showRuntimeEstimate = true;

    private Brush? _cachedAccentBrush;
    private Brush? _cachedIconAccentBrush;
    private Brush? _cachedStatusDotBrush;
    private Brush? _cachedSoftAccentBackground;
    private Brush? _cachedSoftIconBackground;
    private Brush? _cachedGaugeTrackBrush;
    private Color _lastAccentColor;
    private string? _lastCustomIconHex;
    private bool _lastBrushConnected;
    private bool _lastBrushDark;
    private bool _hasBrushes;
    private string? _lastStateSignature;
    private string? _lastRelativeTime;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public DeviceCardViewModel(
        DeviceInfo model,
        bool isDarkTheme,
        int lowThreshold,
        LocalizationService? loc = null,
        int warningThreshold = 30,
        int criticalThreshold = 10,
        CardDensity density = CardDensity.Comfortable,
        bool showProgressBar = true,
        bool showSource = true,
        bool showRuntimeEstimate = true)
    {
        Id = model.Id;
        Model = model;
        _isDarkTheme = isDarkTheme;
        _lowThreshold = lowThreshold;
        _warningThreshold = warningThreshold;
        _criticalThreshold = criticalThreshold;
        _density = density;
        _showProgressBar = showProgressBar;
        _showSource = showSource;
        _showRuntimeEstimate = showRuntimeEstimate;
        _loc = loc;
        RebuildFrozenBrushes();
        _lastStateSignature = BuildStateSignature();
        _lastRelativeTime = LastUpdatedText;
    }

    public void Update(
        DeviceInfo model,
        bool isDarkTheme,
        int lowThreshold,
        CardDensity density = CardDensity.Comfortable,
        bool showProgressBar = true,
        bool showSource = true,
        bool showRuntimeEstimate = true,
        int warningThreshold = 30,
        int criticalThreshold = 10)
    {
        Model = model;
        _isDarkTheme = isDarkTheme;
        _lowThreshold = lowThreshold;
        _warningThreshold = warningThreshold;
        _criticalThreshold = criticalThreshold;
        _density = density;
        _showProgressBar = showProgressBar;
        _showSource = showSource;
        _showRuntimeEstimate = showRuntimeEstimate;

        var accent = AccentColor;
        var normIconHex = DeviceInfo.NormalizeHexColor(model.CustomIconColorHex);
        if (!_hasBrushes || accent != _lastAccentColor || normIconHex != _lastCustomIconHex ||
            model.IsConnected != _lastBrushConnected || isDarkTheme != _lastBrushDark)
        {
            RebuildFrozenBrushes(accent, normIconHex);
        }

        string sig = BuildStateSignature();
        string rel = LastUpdatedText;
        if (sig != _lastStateSignature)
        {
            _lastStateSignature = sig;
            _lastRelativeTime = rel;
            OnPropertyChanged(string.Empty);
        }
        else if (rel != _lastRelativeTime)
        {
            _lastRelativeTime = rel;
            OnPropertyChanged(nameof(LastUpdatedText));
        }
    }

    private void RebuildFrozenBrushes() =>
        RebuildFrozenBrushes(AccentColor, DeviceInfo.NormalizeHexColor(Model.CustomIconColorHex));

    private void RebuildFrozenBrushes(Color accent, string? normIconHex)
    {
        _lastAccentColor = accent;
        _lastCustomIconHex = normIconHex;
        _lastBrushConnected = Model.IsConnected;
        _lastBrushDark = _isDarkTheme;
        _hasBrushes = true;

        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();
        _cachedAccentBrush = accentBrush;

        var customIcon = TryParseAdaptedHexColor(normIconHex, _isDarkTheme, ColorContrastHelper.CustomIconMinContrast);
        if (customIcon.HasValue)
        {
            var iconBrush = new SolidColorBrush(customIcon.Value);
            iconBrush.Freeze();
            _cachedIconAccentBrush = iconBrush;
        }
        else
        {
            _cachedIconAccentBrush = accentBrush;
        }

        var iconTint = customIcon ?? accent;
        var softIconBg = new SolidColorBrush(Color.FromArgb((byte)(_isDarkTheme ? 34 : 26), iconTint.R, iconTint.G, iconTint.B));
        softIconBg.Freeze();
        _cachedSoftIconBackground = softIconBg;

        var dotBrush = new SolidColorBrush(Model.IsConnected ? (_isDarkTheme ? GoodDark : GoodLight) : UnknownColor);
        dotBrush.Freeze();
        _cachedStatusDotBrush = dotBrush;

        var softBg = new SolidColorBrush(Color.FromArgb((byte)(_isDarkTheme ? 34 : 26), accent.R, accent.G, accent.B));
        softBg.Freeze();
        _cachedSoftAccentBackground = softBg;

        var track = new SolidColorBrush(_isDarkTheme ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(26, 15, 23, 42));
        track.Freeze();
        _cachedGaugeTrackBrush = track;
    }

    private string BuildStateSignature()
    {
        var m = Model;
        return string.Join("\u001F",
            m.OriginalName,
            m.CustomName ?? string.Empty,
            m.Manufacturer ?? string.Empty,
            (int)m.EffectiveCategory,
            (int)m.ConnectionKind,
            m.IsConnected ? "1" : "0",
            m.BatteryPercentage?.ToString() ?? string.Empty,
            m.LastKnownPercentage?.ToString() ?? string.Empty,
            (int)m.LevelCategory,
            (int)m.ChargingState,
            (int)m.Source,
            m.Diagnostics ?? string.Empty,
            m.ExtraInfo ?? string.Empty,
            m.VendorId?.ToString() ?? string.Empty,
            m.ProductId?.ToString() ?? string.Empty,
            m.BluetoothAddress ?? string.Empty,
            m.EstimatedRemainingHours.HasValue ? Math.Round(m.EstimatedRemainingHours.Value, 2).ToString(CultureInfo.InvariantCulture) : string.Empty,
            m.IsHidden ? "1" : "0",
            m.IsPinnedToTray ? "1" : "0",
            m.ShowInHud ? "1" : "0",
            m.ShowInTrayPanel ? "1" : "0",
            m.ShowInCompactPanel ? "1" : "0",
            m.SortOrder,
            m.NotificationsMuted ? "1" : "0",
            m.CustomWarningThreshold?.ToString() ?? string.Empty,
            m.CustomLowBatteryThreshold?.ToString() ?? string.Empty,
            m.CustomCriticalThreshold?.ToString() ?? string.Empty,
            m.CustomIconColorHex ?? string.Empty,
            m.CustomBatteryColorHex ?? string.Empty,
            m.CustomGoodColorHex ?? string.Empty,
            m.CustomMediumColorHex ?? string.Empty,
            m.CustomLowZoneColorHex ?? string.Empty,
            m.CustomCriticalColorHex ?? string.Empty,
            _isDarkTheme ? "1" : "0",
            _lowThreshold,
            _warningThreshold,
            _criticalThreshold,
            (int)_density,
            _showProgressBar ? "1" : "0",
            _showSource ? "1" : "0",
            _showRuntimeEstimate ? "1" : "0",
            (int)(_loc?.CurrentLanguage ?? AppLanguage.Ru));
    }

    public string DisplayName => Model.DisplayName;
    public override string ToString() => DisplayName;
    public string OriginalName => Model.OriginalName;
    public string Manufacturer => string.IsNullOrWhiteSpace(Model.Manufacturer) ? "—" : Model.Manufacturer;
    public DeviceCategory Category => Model.EffectiveCategory;
    public bool IsConnected => Model.IsConnected;
    public bool IsCharging => Model.IsCharging;
    public bool IsPinnedToTray => Model.IsPinnedToTray;
    public bool ShowInHud => Model.ShowInHud;
    public bool ShowInTrayPanel => Model.ShowInTrayPanel;
    public bool ShowInCompactPanel => Model.ShowInCompactPanel;
    public int SortOrder => Model.SortOrder;
    public bool IsHidden => Model.IsHidden;
    public string WindowsSettingsUri => Model.EffectiveCategory == DeviceCategory.Gamepad
        ? "ms-settings:gaming-gamebar"
        : Model.ConnectionKind is ConnectionKind.Bluetooth or ConnectionKind.BluetoothLe
            ? "ms-settings:bluetooth"
            : "ms-settings:connecteddevices";
    public bool NotificationsMuted => Model.NotificationsMuted;
    public int? CustomLowBatteryThreshold => Model.CustomLowBatteryThreshold;
    public bool IsLow => Model.IsLowBattery(_lowThreshold);
    public bool HasExactPercentage => Model.BatteryPercentage.HasValue;
    public bool HasCachedPercentage => !Model.BatteryPercentage.HasValue && Model.LastKnownPercentage.HasValue;
    public bool HasAnyBatteryData => Model.HasAnyBatteryData;
    public bool HasRuntimeEstimate => Model.IsConnected && Model.EstimatedRemainingHours.HasValue && Model.EstimatedRemainingHours.Value > 0;
    public bool ShowProgressBarOnCard => _showProgressBar;
    public bool ShowSourceOnCard => _showSource;
    public bool ShowRuntimeOnCard => _showRuntimeEstimate && HasRuntimeEstimate;

    public Thickness CardPadding => _density == CardDensity.Compact ? new Thickness(12, 9, 12, 9) : new Thickness(15, 13, 15, 13);
    public Thickness CardMargin => _density == CardDensity.Compact ? new Thickness(0, 0, 0, 6) : new Thickness(0, 0, 0, 9);

    public bool IsSmartBuyRushX14 =>
        (Model.VendorId == 0x1EA7 && Model.ProductId == 0x0064) ||
        Model.OriginalName.Contains("RUSH X14", StringComparison.OrdinalIgnoreCase) ||
        Model.OriginalName.Contains("SBM724AGK", StringComparison.OrdinalIgnoreCase) ||
        (Model.ExtraInfo?.Contains("SBM724AGK", StringComparison.OrdinalIgnoreCase) == true);

    public string RuntimeBadgeText =>
        HasRuntimeEstimate
            ? (_loc is not null ? _loc.FormatRuntimeHours(Model.EstimatedRemainingHours) : $"~{Model.EstimatedRemainingHours:0.#} ч")
            : "—";

    public double? GaugePercentage
    {
        get
        {
            if (Model.BatteryPercentage.HasValue)
                return Model.BatteryPercentage.Value;

            if (!Model.IsConnected && Model.LastKnownPercentage.HasValue)
                return Model.LastKnownPercentage.Value;

            return Model.LevelCategory switch
            {
                BatteryLevelCategory.Empty => 5,
                BatteryLevelCategory.Low => 20,
                BatteryLevelCategory.Medium => 55,
                BatteryLevelCategory.Full => 100,
                _ => null
            };
        }
    }

    public string PrimaryBatteryText
    {
        get
        {
            var lang = _loc?.CurrentLanguage ?? AppLanguage.Ru;
            if (Model.BatteryPercentage.HasValue)
                return $"{Model.BatteryPercentage.Value}%";

            if (Model.IsConnected && Model.ChargingState == ChargingState.Wired)
                return lang switch { AppLanguage.En => "Wired", AppLanguage.De => "Kabel", _ => "Кабель" };

            if (Model.IsConnected && Model.LevelCategory != BatteryLevelCategory.Unknown)
                return FormatLevelCategory(Model.LevelCategory, lang);

            if (!Model.IsConnected && Model.LastKnownPercentage.HasValue)
                return $"{Model.LastKnownPercentage.Value}%";

            return "—";
        }
    }

    public string ShortTrayText
    {
        get
        {
            var lang = _loc?.CurrentLanguage ?? AppLanguage.Ru;
            if (Model.BatteryPercentage.HasValue)
                return $"{Model.BatteryPercentage.Value}%";

            if (Model.IsConnected && Model.ChargingState == ChargingState.Wired)
                return lang switch { AppLanguage.En => "Wired", AppLanguage.De => "Kabel", _ => "Кабель" };

            if (Model.IsConnected && Model.LevelCategory != BatteryLevelCategory.Unknown)
                return FormatLevelCategory(Model.LevelCategory, lang);

            return _loc?.Get("Status_NoData") ?? "Нет данных";
        }
    }

    public string BatterySubtitle
    {
        get
        {
            var lang = _loc?.CurrentLanguage ?? AppLanguage.Ru;
            if (!Model.IsConnected)
            {
                return Model.LastKnownPercentage.HasValue
                    ? lang switch { AppLanguage.En => "Last known charge", AppLanguage.De => "Letzter bekannter Stand", _ => "Последний известный заряд" }
                    : lang switch { AppLanguage.En => "Device disconnected", AppLanguage.De => "Gerät getrennt", _ => "Устройство отключено" };
            }

            return Model.ChargingState switch
            {
                ChargingState.Charging => lang switch { AppLanguage.En => "Charging", AppLanguage.De => "Wird geladen", _ => "Заряжается" },
                ChargingState.Full => lang switch { AppLanguage.En => "Fully charged", AppLanguage.De => "Vollständig geladen", _ => "Заряжено полностью" },
                ChargingState.Wired => lang switch { AppLanguage.En => "USB wired power", AppLanguage.De => "USB-Stromversorgung", _ => "Питание по кабелю USB" },
                ChargingState.Error => lang switch { AppLanguage.En => "Charging error", AppLanguage.De => "Ladefehler", _ => "Ошибка зарядки" },
                _ when Model.BatteryPercentage.HasValue =>
                    Model.BatteryPercentage.Value <= Model.EffectiveLowThreshold(_lowThreshold)
                        ? lang switch { AppLanguage.En => "Low battery — charge soon", AppLanguage.De => "Niedrig — bald laden", _ => "Низкий заряд — пора зарядить" }
                        : lang switch { AppLanguage.En => "On battery", AppLanguage.De => "Akkubetrieb", _ => "Работает от батареи" },
                _ when Model.LevelCategory != BatteryLevelCategory.Unknown =>
                    lang switch { AppLanguage.En => "Windows estimate (no exact %)", AppLanguage.De => "Windows-Schätzung (ohne %)", _ => "Оценка Windows (без точного %)" },
                _ => lang switch { AppLanguage.En => "No battery data", AppLanguage.De => "Keine Akkudaten", _ => "Нет данных о заряде" }
            };
        }
    }

    public string ConnectionStatusText => _loc is not null
        ? _loc.Get(Model.IsConnected ? "Status_Connected" : "Status_Disconnected")
        : (Model.IsConnected ? "Подключено" : "Отключено");

    public string CategoryText => _loc is not null ? _loc.FormatCategory(Model.EffectiveCategory) : "Устройство";

    public string ConnectionKindText => _loc is not null ? _loc.FormatConnection(Model.ConnectionKind) : "Беспроводное";

    public string SourceText
    {
        get
        {
            var lang = _loc?.CurrentLanguage ?? AppLanguage.Ru;
            return Model.Source switch
            {
                BatteryDataSource.BluetoothPnp => "Windows PnP (Bluetooth)",
                BatteryDataSource.BleGatt => "BLE GATT (0x180F)",
                BatteryDataSource.WindowsGamingInput => "Windows Gaming Input",
                BatteryDataSource.XInput => lang switch { AppLanguage.En => "XInput (levels only)", AppLanguage.De => "XInput (nur Stufen)", _ => "XInput (уровни без %)" },
                BatteryDataSource.HidStandard => lang switch { AppLanguage.En => "Standard HID", AppLanguage.De => "Standard-HID", _ => "Стандартный HID" },
                BatteryDataSource.LogitechHidpp => "Logitech HID++ 2.0",
                BatteryDataSource.SonyDualShock => "Sony PlayStation HID",
                BatteryDataSource.Cached => lang switch { AppLanguage.En => "Cached", AppLanguage.De => "Zwischengespeichert", _ => "Сохранено ранее" },
                _ => lang switch { AppLanguage.En => "Not supported by Windows", AppLanguage.De => "Nicht von Windows unterstützt", _ => "Не поддерживается Windows" }
            };
        }
    }

    public string LastUpdatedText => _loc is not null
        ? _loc.FormatRelativeTime(Model.IsConnected ? (Model.LastBatteryUpdateUtc ?? Model.LastSeenUtc) : Model.LastSeenUtc)
        : "—";

    public string DiagnosticsText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Model.Diagnostics))
                return Model.Diagnostics;

            var lang = _loc?.CurrentLanguage ?? AppLanguage.Ru;
            return Model.HasLiveBattery
                ? lang switch { AppLanguage.En => "Data read directly via Windows API.", AppLanguage.De => "Daten direkt über Windows-API gelesen.", _ => "Данные получены напрямую через Windows API." }
                : lang switch { AppLanguage.En => "Windows does not expose battery telemetry for this device.", AppLanguage.De => "Windows stellt keine Akkudaten für dieses Gerät bereit.", _ => "Windows не предоставляет данные о заряде для этого устройства." };
        }
    }

    public string ExtraInfoText => string.IsNullOrWhiteSpace(Model.ExtraInfo) ? "—" : Model.ExtraInfo;

    public string HardwareIdText
    {
        get
        {
            if (Model.VendorId.HasValue && Model.ProductId.HasValue)
                return $"VID:{Model.VendorId.Value:X4}  PID:{Model.ProductId.Value:X4}";
            if (!string.IsNullOrWhiteSpace(Model.BluetoothAddress))
                return FormatMac(Model.BluetoothAddress);
            return "—";
        }
    }

    public Color AccentColor
    {
        get
        {
            if (!Model.IsConnected)
                return UnknownColor;

            var customBattery = TryParseAdaptedHexColor(Model.CustomBatteryColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast);

            if (Model.IsCharging)
                return customBattery ?? (_isDarkTheme ? ChargingDark : ChargingLight);

            if (Model.BatteryPercentage.HasValue)
            {
                int pct = Model.BatteryPercentage.Value;
                int crit = Model.EffectiveCriticalThreshold(_criticalThreshold);
                int low = Model.EffectiveLowThreshold(_lowThreshold);
                int warn = Model.EffectiveWarningThreshold(_warningThreshold);

                if (pct <= crit)
                    return TryParseAdaptedHexColor(Model.CustomCriticalColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                           ?? customBattery ?? (_isDarkTheme ? LowDark : LowLight);
                if (pct <= low)
                    return TryParseAdaptedHexColor(Model.CustomLowZoneColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                           ?? customBattery ?? (_isDarkTheme ? LowDark : LowLight);
                if (pct <= warn)
                    return TryParseAdaptedHexColor(Model.CustomMediumColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                           ?? customBattery ?? (_isDarkTheme ? MedDark : MedLight);
                return TryParseAdaptedHexColor(Model.CustomGoodColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                       ?? customBattery ?? (_isDarkTheme ? GoodDark : GoodLight);
            }

            return Model.LevelCategory switch
            {
                BatteryLevelCategory.Empty =>
                    TryParseAdaptedHexColor(Model.CustomCriticalColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                    ?? TryParseAdaptedHexColor(Model.CustomLowZoneColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                    ?? customBattery ?? (_isDarkTheme ? LowDark : LowLight),
                BatteryLevelCategory.Low =>
                    TryParseAdaptedHexColor(Model.CustomLowZoneColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                    ?? customBattery ?? (_isDarkTheme ? LowDark : LowLight),
                BatteryLevelCategory.Medium =>
                    TryParseAdaptedHexColor(Model.CustomMediumColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                    ?? customBattery ?? (_isDarkTheme ? MedDark : MedLight),
                BatteryLevelCategory.Full =>
                    TryParseAdaptedHexColor(Model.CustomGoodColorHex, _isDarkTheme, ColorContrastHelper.CustomAccentMinContrast)
                    ?? customBattery ?? (_isDarkTheme ? GoodDark : GoodLight),
                _ => UnknownColor
            };
        }
    }

    public Brush AccentBrush => _cachedAccentBrush!;

    public Brush IconAccentBrush => _cachedIconAccentBrush!;

    public Brush StatusDotBrush => _cachedStatusDotBrush!;

    public Brush SoftAccentBackground => _cachedSoftAccentBackground!;

    public Brush SoftIconBackground => _cachedSoftIconBackground!;

    public Brush GaugeTrackBrush => _cachedGaugeTrackBrush!;

    private static Color? TryParseAdaptedHexColor(string? raw, bool isDarkTheme, double minContrastRatio)
    {
        if (!ColorContrastHelper.TryParseHexRgb(raw, out byte r, out byte g, out byte b))
            return null;

        var adapted = ColorContrastHelper.EnsureContrastForTheme(r, g, b, isDarkTheme, minContrastRatio);
        return Color.FromRgb(adapted.R, adapted.G, adapted.B);
    }

    private static string FormatLevelCategory(BatteryLevelCategory level, AppLanguage lang) => (level, lang) switch
    {
        (BatteryLevelCategory.Empty, AppLanguage.En) => "Empty",
        (BatteryLevelCategory.Empty, AppLanguage.De) => "Leer",
        (BatteryLevelCategory.Empty, _) => "Пусто",
        (BatteryLevelCategory.Low, AppLanguage.En) => "Low",
        (BatteryLevelCategory.Low, AppLanguage.De) => "Niedrig",
        (BatteryLevelCategory.Low, _) => "Низкий",
        (BatteryLevelCategory.Medium, AppLanguage.En) => "Medium",
        (BatteryLevelCategory.Medium, AppLanguage.De) => "Mittel",
        (BatteryLevelCategory.Medium, _) => "Средний",
        (BatteryLevelCategory.Full, AppLanguage.En) => "Full",
        (BatteryLevelCategory.Full, AppLanguage.De) => "Voll",
        (BatteryLevelCategory.Full, _) => "Полный",
        _ => "—"
    };

    private static string FormatMac(string hex) =>
        hex.Length == 12
            ? string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)))
            : hex;
}
