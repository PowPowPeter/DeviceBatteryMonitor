using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DeviceBatteryMonitor.DesignSystem.Controls;

public partial class DbmBatteryRing : UserControl
{
    public static bool GlobalAnimationsEnabled { get; set; } = true;

    public static readonly DependencyProperty PercentageProperty =
        DependencyProperty.Register(nameof(Percentage), typeof(double?), typeof(DbmBatteryRing),
            new PropertyMetadata(null, OnPercentageChanged));

    public static readonly DependencyProperty AnimatedPercentageProperty =
        DependencyProperty.Register(nameof(AnimatedPercentage), typeof(double), typeof(DbmBatteryRing),
            new PropertyMetadata(0.0, OnGeometryChanged));

    public static readonly DependencyProperty ValueTextProperty =
        DependencyProperty.Register(nameof(ValueText), typeof(string), typeof(DbmBatteryRing),
            new PropertyMetadata("—", OnTextChanged));

    public static readonly DependencyProperty SubtitleTextProperty =
        DependencyProperty.Register(nameof(SubtitleText), typeof(string), typeof(DbmBatteryRing),
            new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty AccentBrushProperty =
        DependencyProperty.Register(nameof(AccentBrush), typeof(Brush), typeof(DbmBatteryRing),
            new PropertyMetadata(Brushes.DeepSkyBlue, OnBrushChanged));

    public static readonly DependencyProperty TrackBrushProperty =
        DependencyProperty.Register(nameof(TrackBrush), typeof(Brush), typeof(DbmBatteryRing),
            new PropertyMetadata(Brushes.Gray, OnBrushChanged));

    public static readonly DependencyProperty StrokeThicknessProperty =
        DependencyProperty.Register(nameof(StrokeThickness), typeof(double), typeof(DbmBatteryRing),
            new PropertyMetadata(6.0, OnGeometryChanged));

    public static readonly DependencyProperty IsChargingProperty =
        DependencyProperty.Register(nameof(IsCharging), typeof(bool), typeof(DbmBatteryRing),
            new PropertyMetadata(false, OnChargingChanged));

    public static readonly DependencyProperty FullCircleProperty =
        DependencyProperty.Register(nameof(FullCircle), typeof(bool), typeof(DbmBatteryRing),
            new PropertyMetadata(true, OnGeometryChanged));

    public double? Percentage { get => (double?)GetValue(PercentageProperty); set => SetValue(PercentageProperty, value); }
    public double AnimatedPercentage { get => (double)GetValue(AnimatedPercentageProperty); set => SetValue(AnimatedPercentageProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string SubtitleText { get => (string)GetValue(SubtitleTextProperty); set => SetValue(SubtitleTextProperty, value); }
    public Brush AccentBrush { get => (Brush)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public bool IsCharging { get => (bool)GetValue(IsChargingProperty); set => SetValue(IsChargingProperty, value); }
    public bool FullCircle { get => (bool)GetValue(FullCircleProperty); set => SetValue(FullCircleProperty, value); }

    public DbmBatteryRing()
    {
        InitializeComponent();
        SizeChanged += (_, _) => { ApplyText(); Redraw(); };
        Loaded += (_, _) => { ApplyBrushes(); ApplyText(); Redraw(); };
    }

    private static void OnPercentageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DbmBatteryRing ring) return;
        double target = e.NewValue is double v ? Math.Clamp(v, 0, 100) : 0;

        if (!GlobalAnimationsEnabled)
        {
            ring.BeginAnimation(AnimatedPercentageProperty, null);
            ring.AnimatedPercentage = target;
            return;
        }

        ring.BeginAnimation(AnimatedPercentageProperty, new DoubleAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(480),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private static void OnGeometryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmBatteryRing r) r.Redraw();
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmBatteryRing r) r.ApplyText();
    }

    private static void OnBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmBatteryRing r) r.ApplyBrushes();
    }

    private static void OnChargingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmBatteryRing r)
            r.BoltText.Visibility = e.NewValue is true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyBrushes()
    {
        TrackPath.Stroke = TrackBrush;
        ProgressPath.Stroke = AccentBrush;
        BoltText.Foreground = AccentBrush;
        if (AccentBrush is SolidColorBrush scb)
            GlowStop.Color = scb.Color;
    }

    private void ApplyText()
    {
        string txt = ValueText ?? "—";
        double size = Math.Min(ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
        if (double.IsNaN(size) || size <= 0) size = 44;

        ValueTextBlock.Text = txt;
        double baseFont = size < 46 ? 11.5 : size < 70 ? 15 : size < 115 ? 24 : 32;
        if (txt.Length >= 5 && size < 115) baseFont *= 0.72;
        ValueTextBlock.FontSize = baseFont;

        SubTextBlock.Text = SubtitleText ?? string.Empty;
        SubTextBlock.Visibility = string.IsNullOrWhiteSpace(SubtitleText) || size < 90 ? Visibility.Collapsed : Visibility.Visible;
        BoltText.FontSize = size < 60 ? 8.5 : 12;
        GlowEllipse.Opacity = size < 50 ? 0.08 : 0.18;
    }

    private void Redraw()
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= StrokeThickness + 4) return;

        double thickness = StrokeThickness;
        TrackPath.StrokeThickness = thickness;
        ProgressPath.StrokeThickness = thickness;

        double cx = ActualWidth / 2.0;
        double cy = ActualHeight / 2.0;
        double radius = (size - thickness) / 2.0 - 1.5;

        double startDeg = FullCircle ? -90 : 135;
        double fullSweep = FullCircle ? 359.95 : 270;

        TrackPath.Data = CreateArc(cx, cy, radius, startDeg, fullSweep);

        double pct = Math.Clamp(AnimatedPercentage, 0, 100);
        if (pct <= 0.4)
        {
            ProgressPath.Data = null;
            return;
        }

        double sweep = fullSweep * (pct / 100.0);
        ProgressPath.Data = CreateArc(cx, cy, radius, startDeg, Math.Min(sweep, 359.95));
    }

    private static Geometry CreateArc(double cx, double cy, double r, double startDeg, double sweepDeg)
    {
        double s = startDeg * Math.PI / 180.0;
        double e = (startDeg + sweepDeg) * Math.PI / 180.0;
        var sp = new Point(cx + r * Math.Cos(s), cy + r * Math.Sin(s));
        var ep = new Point(cx + r * Math.Cos(e), cy + r * Math.Sin(e));

        var geom = new PathGeometry
        {
            Figures =
            {
                new PathFigure
                {
                    StartPoint = sp,
                    IsClosed = false,
                    Segments = { new ArcSegment(ep, new Size(r, r), 0, sweepDeg > 180.0, SweepDirection.Clockwise, true) }
                }
            }
        };
        geom.Freeze();
        return geom;
    }
}
