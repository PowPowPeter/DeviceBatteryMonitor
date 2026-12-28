using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.App.Services;

/// <summary>
/// Создаёт иконку для системного трея Windows: встроенный многоразмерный ресурс Assets/app.ico
/// (без чтения с диска) либо динамический векторный бейдж заряда в эстетике Fluent dark-navy/cyan.
/// </summary>
public static class TrayIconRenderer
{
    private static readonly Uri EmbeddedIconUri = new("pack://application:,,,/Assets/app.ico", UriKind.Absolute);

    public static IntPtr CreateAppIcon()
    {
        try
        {
            var resourceInfo = Application.GetResourceStream(EmbeddedIconUri);
            if (resourceInfo?.Stream is null)
                return IntPtr.Zero;

            using var stream = resourceInfo.Stream;
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
                return IntPtr.Zero;

            int desiredSize = Math.Clamp(TrayNative.GetSystemMetrics(TrayNative.SM_CXSMICON), 16, 32);
            BitmapFrame frame = decoder.Frames
                .OrderBy(f => f.PixelWidth == desiredSize ? 0 : f.PixelWidth > desiredSize ? 1 : 2)
                .ThenBy(f => Math.Abs(f.PixelWidth - desiredSize))
                .First();

            if (frame.PixelWidth == desiredSize && frame.PixelHeight == desiredSize && frame.Format == PixelFormats.Bgra32)
                return CreateHIconFromBitmap(frame);

            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            using (var dc = dv.RenderOpen())
            {
                dc.DrawImage(frame, new Rect(0, 0, desiredSize, desiredSize));
            }

            var rtb = new RenderTargetBitmap(desiredSize, desiredSize, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            return CreateHIconFromBitmap(rtb);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    public static IntPtr CreateBatteryIcon(int? percentage, bool isCharging, bool isDarkTaskbar, bool hasDevices, BatteryLevelCategory levelFallback = BatteryLevelCategory.Unknown)
    {
        // Рендерим в >= 32x32 для идеального сглаживания на DPI 100-200%
        int size = Math.Max(32, TrayNative.GetSystemMetrics(TrayNative.SM_CXSMICON) * 2);
        var dv = new DrawingVisual();

        using (var dc = dv.RenderOpen())
        {
            var fgColor = isDarkTaskbar ? Color.FromRgb(248, 250, 252) : Color.FromRgb(13, 27, 42);
            Brush bgBrush = isDarkTaskbar
                ? new LinearGradientBrush(
                    Color.FromRgb(23, 58, 102),
                    Color.FromRgb(13, 27, 42),
                    new Point(0, 0),
                    new Point(1, 1))
                : new LinearGradientBrush(
                    Color.FromRgb(248, 250, 252),
                    Color.FromRgb(226, 238, 252),
                    new Point(0, 0),
                    new Point(1, 1));

            Color accent;
            if (!hasDevices)
                accent = Color.FromRgb(34, 211, 238);
            else if (isCharging)
                accent = Color.FromRgb(34, 211, 238);
            else if (percentage.HasValue)
                accent = percentage.Value <= 20
                    ? Color.FromRgb(248, 113, 113)
                    : percentage.Value <= 45
                        ? Color.FromRgb(251, 191, 36)
                        : Color.FromRgb(34, 211, 238);
            else
                accent = levelFallback switch
                {
                    BatteryLevelCategory.Empty or BatteryLevelCategory.Low => Color.FromRgb(248, 113, 113),
                    BatteryLevelCategory.Medium => Color.FromRgb(251, 191, 36),
                    BatteryLevelCategory.Full => Color.FromRgb(34, 211, 238),
                    _ => Color.FromRgb(34, 211, 238)
                };

            double pad = size * 0.05;
            double rectW = size - pad * 2;
            double rectH = size - pad * 2;

            // Закруглённый Fluent squircle-бейдж в палитре app.ico (#0D1B2A / #173A66 / #22D3EE)
            var cardRect = new Rect(pad, pad, rectW, rectH);
            double radius = size * 0.24;
            dc.DrawRoundedRectangle(
                bgBrush,
                new Pen(new SolidColorBrush(Color.FromArgb(isDarkTaskbar ? (byte)135 : (byte)160, accent.R, accent.G, accent.B)), size * 0.055),
                cardRect,
                radius,
                radius);

            if (isDarkTaskbar)
            {
                var sheenRect = new Rect(pad + size * 0.08, pad + size * 0.04, rectW - size * 0.16, rectH * 0.34);
                dc.DrawRoundedRectangle(
                    new LinearGradientBrush(
                        Color.FromArgb(42, 248, 250, 252),
                        Color.FromArgb(0, 248, 250, 252),
                        new Point(0, 0),
                        new Point(0, 1)),
                    null,
                    sheenRect,
                    radius * 0.65,
                    radius * 0.65);
            }

            // Полоса заряда внизу бейджа
            double barMargin = size * 0.16;
            double barW = size - barMargin * 2;
            double barH = size * 0.13;
            double barY = size - pad - barH - size * 0.11;
            var trackRect = new Rect(barMargin, barY, barW, barH);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(isDarkTaskbar ? (byte)75 : (byte)55, fgColor.R, fgColor.G, fgColor.B)), null, trackRect, barH / 2, barH / 2);

            double ratio = percentage.HasValue
                ? Math.Clamp(percentage.Value / 100.0, 0.06, 1.0)
                : levelFallback switch
                {
                    BatteryLevelCategory.Empty => 0.10,
                    BatteryLevelCategory.Low => 0.25,
                    BatteryLevelCategory.Medium => 0.60,
                    BatteryLevelCategory.Full => 1.0,
                    _ => 0.0
                };

            if (ratio > 0.01)
            {
                var fillRect = new Rect(barMargin, barY, Math.Max(barH, barW * ratio), barH);
                dc.DrawRoundedRectangle(new SolidColorBrush(accent), null, fillRect, barH / 2, barH / 2);
            }

            // Цифры процента или символ
            string label;
            if (!hasDevices)
                label = "—";
            else if (percentage.HasValue)
                label = percentage.Value == 100 ? "100" : percentage.Value.ToString(CultureInfo.InvariantCulture);
            else if (isCharging)
                label = "⚡";
            else
                label = levelFallback switch
                {
                    BatteryLevelCategory.Full => "F",
                    BatteryLevelCategory.Medium => "M",
                    BatteryLevelCategory.Low => "L",
                    BatteryLevelCategory.Empty => "!",
                    _ => "?"
                };

            double fontSize = label.Length >= 3 ? size * 0.36 : size * 0.44;
            var text = new FormattedText(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                fontSize,
                new SolidColorBrush(percentage.HasValue && percentage.Value <= 20 && !isCharging ? accent : fgColor),
                1.0);

            double tx = (size - text.Width) / 2.0;
            double ty = size * 0.15;
            dc.DrawText(text, new Point(tx, ty));
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        return CreateHIconFromBitmap(rtb);
    }

    private static IntPtr CreateHIconFromBitmap(BitmapSource source)
    {
        int w = source.PixelWidth;
        int h = source.PixelHeight;
        int stride = w * 4;
        byte[] pixels = new byte[h * stride];
        source.CopyPixels(pixels, stride, 0);

        var bmi = new TrayNative.BitmapInfo
        {
            BmiHeader = new TrayNative.BitmapInfoHeader
            {
                BiSize = (uint)Marshal.SizeOf<TrayNative.BitmapInfoHeader>(),
                BiWidth = w,
                BiHeight = -h, // top-down DIB
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = 0
            }
        };

        IntPtr screenDc = TrayNative.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return IntPtr.Zero;

        IntPtr hColor = IntPtr.Zero;
        IntPtr hMask = IntPtr.Zero;
        try
        {
            hColor = TrayNative.CreateDIBSection(screenDc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (hColor == IntPtr.Zero || bits == IntPtr.Zero)
                return IntPtr.Zero;

            Marshal.Copy(pixels, 0, bits, pixels.Length);
            hMask = TrayNative.CreateBitmap(w, h, 1, 1, IntPtr.Zero);
            if (hMask == IntPtr.Zero)
                return IntPtr.Zero;

            var info = new TrayNative.IconInfo
            {
                FIcon = true,
                XHotspot = 0,
                YHotspot = 0,
                HbmMask = hMask,
                HbmColor = hColor
            };

            return TrayNative.CreateIconIndirect(ref info);
        }
        finally
        {
            if (hColor != IntPtr.Zero) TrayNative.DeleteObject(hColor);
            if (hMask != IntPtr.Zero) TrayNative.DeleteObject(hMask);
            TrayNative.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
