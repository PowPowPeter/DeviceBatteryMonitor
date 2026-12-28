using System.Windows;
using System.Windows.Media;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.DesignSystem.Controls;
using Microsoft.Win32;

namespace DeviceBatteryMonitor.App.Services;

public sealed class ThemeService
{
    private static readonly Uri DarkThemeUri = new("pack://application:,,,/DeviceBatteryMonitor.DesignSystem;component/Tokens/DarkTokens.xaml", UriKind.Absolute);
    private static readonly Uri LightThemeUri = new("pack://application:,,,/DeviceBatteryMonitor.DesignSystem;component/Tokens/LightTokens.xaml", UriKind.Absolute);

    public bool IsDarkActive { get; private set; } = true;
    public AppThemeMode CurrentMode { get; private set; } = AppThemeMode.Dark;
    public AccentPreset CurrentAccent { get; private set; } = AccentPreset.Sky;
    public CornerRadiusLevel CurrentRounding { get; private set; } = CornerRadiusLevel.Rounded;

    public event EventHandler<bool>? ThemeChanged;

    public bool DetectSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val == 0;
        }
        catch { }
        return true;
    }

    public void ApplyTheme(AppThemeMode mode, AccentPreset? accent = null, CornerRadiusLevel? rounding = null, bool? animationsEnabled = null)
    {
        CurrentMode = mode;
        if (accent.HasValue) CurrentAccent = accent.Value;
        if (rounding.HasValue) CurrentRounding = rounding.Value;
        if (animationsEnabled.HasValue) DbmBatteryRing.GlobalAnimationsEnabled = animationsEnabled.Value;

        bool isDark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => DetectSystemDarkTheme()
        };
        IsDarkActive = isDark;

        var app = Application.Current;
        if (app is null) return;

        var merged = app.Resources.MergedDictionaries;
        var existingTheme = merged.FirstOrDefault(d => d.Source == DarkThemeUri || d.Source == LightThemeUri);
        var newDict = new ResourceDictionary { Source = isDark ? DarkThemeUri : LightThemeUri };

        if (existingTheme is not null)
            merged[merged.IndexOf(existingTheme)] = newDict;
        else
            merged.Insert(0, newDict);

        ApplyAccentResources(app.Resources, CurrentAccent, isDark);
        ApplyCornerRadiusTokens(app.Resources, CurrentRounding);

        foreach (Window win in app.Windows)
            DwmInterop.UpdateDarkMode(win, isDark);

        ThemeChanged?.Invoke(this, isDark);
    }

    public void ApplyAccent(AccentPreset accent) => ApplyTheme(CurrentMode, accent, CurrentRounding);
    public void ApplyRounding(CornerRadiusLevel level) => ApplyTheme(CurrentMode, CurrentAccent, level);

    public static void ApplyCornerRadiusTokens(ResourceDictionary resources, CornerRadiusLevel level)
    {
        var (card, ctrl, pill, badge) = level switch
        {
            CornerRadiusLevel.Sharp => (2, 2, 2, 2),
            CornerRadiusLevel.Subtle => (8, 6, 5, 4),
            CornerRadiusLevel.Extra => (20, 14, 12, 10),
            _ => (14, 9, 8, 6)
        };

        resources["RadiusCard"] = new CornerRadius(card);
        resources["RadiusControl"] = new CornerRadius(ctrl);
        resources["RadiusPill"] = new CornerRadius(pill);
        resources["RadiusBadge"] = new CornerRadius(badge);
        resources["RadiusInput"] = new CornerRadius(ctrl);
    }

    public static (Color Accent, Color Hover, Color Soft, Color TextOn) GetAccentColors(AccentPreset preset, bool isDark)
    {
        var baseDark = preset switch
        {
            AccentPreset.Emerald => (Color.FromRgb(52, 211, 153), Color.FromRgb(110, 231, 183), Color.FromArgb(38, 52, 211, 153), Color.FromRgb(6, 28, 22)),
            AccentPreset.Violet => (Color.FromRgb(167, 139, 250), Color.FromRgb(196, 181, 253), Color.FromArgb(40, 167, 139, 250), Color.FromRgb(22, 12, 46)),
            AccentPreset.Amber => (Color.FromRgb(251, 191, 36), Color.FromRgb(252, 211, 77), Color.FromArgb(38, 251, 191, 36), Color.FromRgb(34, 22, 4)),
            AccentPreset.Rose => (Color.FromRgb(251, 113, 133), Color.FromRgb(253, 164, 175), Color.FromArgb(38, 251, 113, 133), Color.FromRgb(38, 9, 16)),
            _ => (Color.FromRgb(92, 200, 255), Color.FromRgb(128, 214, 255), Color.FromArgb(38, 92, 200, 255), Color.FromRgb(8, 19, 34))
        };

        var baseLight = preset switch
        {
            AccentPreset.Emerald => (Color.FromRgb(5, 150, 105), Color.FromRgb(4, 120, 87), Color.FromArgb(26, 5, 150, 105), Colors.White),
            AccentPreset.Violet => (Color.FromRgb(124, 58, 237), Color.FromRgb(109, 40, 217), Color.FromArgb(24, 124, 58, 237), Colors.White),
            AccentPreset.Amber => (Color.FromRgb(217, 119, 6), Color.FromRgb(180, 83, 9), Color.FromArgb(26, 217, 119, 6), Colors.White),
            AccentPreset.Rose => (Color.FromRgb(225, 29, 72), Color.FromRgb(190, 18, 60), Color.FromArgb(24, 225, 29, 72), Colors.White),
            _ => (Color.FromRgb(0, 103, 192), Color.FromRgb(26, 120, 204), Color.FromArgb(26, 0, 103, 192), Colors.White)
        };

        return isDark ? baseDark : baseLight;
    }

    private static void ApplyAccentResources(ResourceDictionary resources, AccentPreset preset, bool isDark)
    {
        var (accent, hover, soft, textOn) = GetAccentColors(preset, isDark);
        resources["AccentColor"] = accent;
        resources["AccentHoverColor"] = hover;
        resources["AccentSoftColor"] = soft;
        resources["AccentTextOnColor"] = textOn;
        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();
        var hoverBrush = new SolidColorBrush(hover);
        hoverBrush.Freeze();
        var softBrush = new SolidColorBrush(soft);
        softBrush.Freeze();
        var textOnBrush = new SolidColorBrush(textOn);
        textOnBrush.Freeze();

        resources["AccentBrush"] = accentBrush;
        resources["AccentHoverBrush"] = hoverBrush;
        resources["AccentSoftBrush"] = softBrush;
        resources["AccentTextOnBrush"] = textOnBrush;

        var (gStart, gEnd) = preset switch
        {
            AccentPreset.Emerald => (Color.FromRgb(5, 150, 105), Color.FromRgb(16, 185, 129)),
            AccentPreset.Sky => (Color.FromRgb(2, 132, 199), Color.FromRgb(56, 189, 248)),
            AccentPreset.Amber => (Color.FromRgb(217, 119, 6), Color.FromRgb(245, 158, 11)),
            AccentPreset.Rose => (Color.FromRgb(225, 29, 72), Color.FromRgb(244, 63, 94)),
            _ => (Color.FromRgb(124, 58, 237), Color.FromRgb(168, 85, 247))
        };
        var navGrad = new LinearGradientBrush(gStart, gEnd, new Point(0, 0), new Point(1, 0.2));
        navGrad.Freeze();
        var brandGrad = new LinearGradientBrush(gStart, gEnd, new Point(0, 0), new Point(1, 1));
        brandGrad.Freeze();
        resources["NavActiveGradientBrush"] = navGrad;
        resources["BrandTileGradientBrush"] = brandGrad;
    }
}
