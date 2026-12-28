using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

/// <summary>
/// Утилиты расчёта относительной яркости и контраста по WCAG 2.1.
/// Используются для адаптации пользовательских цветов при отображении на светлой и тёмной темах
/// без изменения сохранённых HEX-значений пользователя.
/// </summary>
public static class ColorContrastHelper
{
    public const double DefaultMinContrast = 3.0;
    public const double CustomIconMinContrast = 3.5;
    public const double CustomAccentMinContrast = 4.0;

    // Эффективные цвета фона карточек из LightTokens.xaml (#F2FFFFFF) и DarkTokens.xaml (#E615133B).
    public static readonly (byte R, byte G, byte B) LightCardBackground = (0xFF, 0xFF, 0xFF);
    public static readonly (byte R, byte G, byte B) DarkCardBackground = (0x15, 0x13, 0x3B);

    public static bool TryParseHexRgb(string? raw, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        string? norm = DeviceInfo.NormalizeHexColor(raw);
        if (norm is null)
            return false;

        r = Convert.ToByte(norm.Substring(1, 2), 16);
        g = Convert.ToByte(norm.Substring(3, 2), 16);
        b = Convert.ToByte(norm.Substring(5, 2), 16);
        return true;
    }

    public static double RelativeLuminance(byte r, byte g, byte b) =>
        0.2126 * LinearizeChannel(r) +
        0.7152 * LinearizeChannel(g) +
        0.0722 * LinearizeChannel(b);

    public static double ContrastRatio(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
    {
        double l1 = RelativeLuminance(r1, g1, b1);
        double l2 = RelativeLuminance(r2, g2, b2);
        return ContrastFromLuminance(l1, l2);
    }

    public static (byte R, byte G, byte B) EnsureContrastForTheme(
        byte r,
        byte g,
        byte b,
        bool isDarkTheme,
        double minContrastRatio = DefaultMinContrast)
    {
        var bg = isDarkTheme ? DarkCardBackground : LightCardBackground;
        return EnsureContrast(r, g, b, bg.R, bg.G, bg.B, minContrastRatio);
    }

    /// <summary>
    /// Если контраст цвета к фону ниже minContrastRatio, сдвигает яркость HSL (затемняет на светлом фоне,
    /// осветляет на тёмном), сохраняя оттенок и насыщенность.
    /// </summary>
    public static (byte R, byte G, byte B) EnsureContrast(
        byte r,
        byte g,
        byte b,
        byte bgR,
        byte bgG,
        byte bgB,
        double minContrastRatio = DefaultMinContrast)
    {
        double target = Math.Clamp(minContrastRatio, 1.0, 21.0);
        double bgLum = RelativeLuminance(bgR, bgG, bgB);
        double fgLum = RelativeLuminance(r, g, b);

        if (ContrastFromLuminance(fgLum, bgLum) >= target)
            return (r, g, b);

        var (h, s, l) = RgbToHsl(r, g, b);
        bool darken = bgLum > 0.179;

        // Проверяем, достижим ли нужный контраст в выбранном направлении; если нет (например, серый фон), выбираем более контрастный полюс.
        double targetRatio = darken
            ? ContrastFromLuminance(0.0, bgLum)
            : ContrastFromLuminance(1.0, bgLum);
        if (targetRatio < target)
            darken = ContrastFromLuminance(0.0, bgLum) >= ContrastFromLuminance(1.0, bgLum);

        if (darken)
        {
            double lo = 0.0;
            double hi = l;
            var best = HslToRgb(h, s, 0.0);

            for (int i = 0; i < 16; i++)
            {
                double mid = (lo + hi) * 0.5;
                var candidate = HslToRgb(h, s, mid);
                double ratio = ContrastFromLuminance(RelativeLuminance(candidate.R, candidate.G, candidate.B), bgLum);
                if (ratio >= target)
                {
                    best = candidate;
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            return best;
        }
        else
        {
            double lo = l;
            double hi = 1.0;
            var best = HslToRgb(h, s, 1.0);

            for (int i = 0; i < 16; i++)
            {
                double mid = (lo + hi) * 0.5;
                var candidate = HslToRgb(h, s, mid);
                double ratio = ContrastFromLuminance(RelativeLuminance(candidate.R, candidate.G, candidate.B), bgLum);
                if (ratio >= target)
                {
                    best = candidate;
                    hi = mid;
                }
                else
                {
                    lo = mid;
                }
            }

            return best;
        }
    }

    public static (double H, double S, double L) RgbToHsl(byte r, byte g, byte b)
    {
        double rf = r / 255.0;
        double gf = g / 255.0;
        double bf = b / 255.0;

        double max = Math.Max(rf, Math.Max(gf, bf));
        double min = Math.Min(rf, Math.Min(gf, bf));
        double l = (max + min) * 0.5;

        if (Math.Abs(max - min) < 1e-12)
            return (0.0, 0.0, l);

        double d = max - min;
        double s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);

        double h;
        if (Math.Abs(max - rf) < 1e-12)
            h = (gf - bf) / d + (gf < bf ? 6.0 : 0.0);
        else if (Math.Abs(max - gf) < 1e-12)
            h = (bf - rf) / d + 2.0;
        else
            h = (rf - gf) / d + 4.0;

        h *= 60.0;
        return (h, s, l);
    }

    public static (byte R, byte G, byte B) HslToRgb(double h, double s, double l)
    {
        double normH = ((h % 360.0) + 360.0) % 360.0;
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs((normH / 60.0) % 2.0 - 1.0));
        double m = l - c * 0.5;

        double rf, gf, bf;
        if (normH < 60.0) (rf, gf, bf) = (c, x, 0);
        else if (normH < 120.0) (rf, gf, bf) = (x, c, 0);
        else if (normH < 180.0) (rf, gf, bf) = (0, c, x);
        else if (normH < 240.0) (rf, gf, bf) = (0, x, c);
        else if (normH < 300.0) (rf, gf, bf) = (x, 0, c);
        else (rf, gf, bf) = (c, 0, x);

        return (
            (byte)Math.Clamp((int)Math.Round((rf + m) * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round((gf + m) * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round((bf + m) * 255.0), 0, 255));
    }

    private static double LinearizeChannel(byte channel)
    {
        double s = channel / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    private static double ContrastFromLuminance(double l1, double l2) =>
        (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
}
