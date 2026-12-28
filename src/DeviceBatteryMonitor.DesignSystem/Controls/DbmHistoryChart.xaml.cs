using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.DesignSystem.Controls;

public partial class DbmHistoryChart : UserControl
{
    private static readonly DoubleCollection GridDashArray = CreateFrozenDashArray();

    private static DoubleCollection CreateFrozenDashArray()
    {
        var dc = new DoubleCollection([4, 4]);
        dc.Freeze();
        return dc;
    }

    public static readonly DependencyProperty PointsProperty =
        DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<BatteryHistoryPoint>), typeof(DbmHistoryChart),
            new PropertyMetadata(null, OnDataChanged));

    public static readonly DependencyProperty AccentBrushProperty =
        DependencyProperty.Register(nameof(AccentBrush), typeof(Brush), typeof(DbmHistoryChart),
            new PropertyMetadata(Brushes.DeepSkyBlue, OnDataChanged));

    public static readonly DependencyProperty GridBrushProperty =
        DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(DbmHistoryChart),
            new PropertyMetadata(Brushes.Gray, OnDataChanged));

    public static readonly DependencyProperty LabelBrushProperty =
        DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(DbmHistoryChart),
            new PropertyMetadata(Brushes.LightGray, OnDataChanged));

    public static readonly DependencyProperty ShowGridLinesProperty =
        DependencyProperty.Register(nameof(ShowGridLines), typeof(bool), typeof(DbmHistoryChart),
            new PropertyMetadata(true, OnDataChanged));

    public IReadOnlyList<BatteryHistoryPoint>? Points { get => (IReadOnlyList<BatteryHistoryPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public Brush AccentBrush { get => (Brush)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public bool ShowGridLines { get => (bool)GetValue(ShowGridLinesProperty); set => SetValue(ShowGridLinesProperty, value); }

    public DbmHistoryChart()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DbmHistoryChart c) c.Redraw();
    }

    private void Redraw()
    {
        ChartCanvas.Children.Clear();
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 90 || h < 90) return;

        var pts = Points;
        if (pts is null || pts.Count < 2)
        {
            EmptyState.Visibility = Visibility.Visible;
            return;
        }

        EmptyState.Visibility = Visibility.Collapsed;

        const double padL = 40, padR = 16, padT = 16, padB = 28;
        double plotW = w - padL - padR;
        double plotH = h - padT - padB;
        if (plotW <= 20 || plotH <= 20) return;

        var ordered = pts.OrderBy(p => p.TimestampUtc).ToList();
        var minT = ordered[0].TimestampUtc;
        var maxT = ordered[^1].TimestampUtc;
        double spanSec = Math.Max(1.0, (maxT - minT).TotalSeconds);

        for (int pct = 0; pct <= 100; pct += 25)
        {
            double y = padT + plotH * (1.0 - pct / 100.0);
            if (ShowGridLines)
            {
                ChartCanvas.Children.Add(new Line
                {
                    X1 = padL, X2 = padL + plotW, Y1 = y, Y2 = y,
                    Stroke = GridBrush, StrokeThickness = 1,
                    Opacity = pct == 0 ? 0.42 : 0.18,
                    StrokeDashArray = pct == 0 ? null : GridDashArray
                });
            }
            var tb = new TextBlock { Text = $"{pct}%", FontSize = 10.5, Foreground = LabelBrush };
            Canvas.SetLeft(tb, 0);
            Canvas.SetTop(tb, y - 7);
            ChartCanvas.Children.Add(tb);
        }

        DrawTime(minT, padL, padT + plotH + 8);
        if (spanSec >= 60)
        {
            DrawTime(minT.AddSeconds(spanSec * 0.33), padL + plotW * 0.33 - 18, padT + plotH + 8);
            DrawTime(minT.AddSeconds(spanSec * 0.66), padL + plotW * 0.66 - 18, padT + plotH + 8);
        }
        DrawTime(maxT, padL + plotW - 44, padT + plotH + 8);

        var coords = new List<Point>(ordered.Count);
        foreach (var p in ordered)
        {
            double x = padL + ((p.TimestampUtc - minT).TotalSeconds / spanSec) * plotW;
            double y = padT + plotH * (1.0 - Math.Clamp(p.Percentage, 0, 100) / 100.0);
            coords.Add(new Point(x, y));
        }

        Color col = AccentBrush is SolidColorBrush scb ? scb.Color : Color.FromRgb(92, 200, 255);

        // Glowing gradient fill
        var areaFig = new PathFigure { StartPoint = new Point(coords[0].X, padT + plotH), IsClosed = true };
        foreach (var c in coords) areaFig.Segments.Add(new LineSegment(c, true));
        areaFig.Segments.Add(new LineSegment(new Point(coords[^1].X, padT + plotH), true));
        var areaGeom = new PathGeometry { Figures = { areaFig } };
        areaGeom.Freeze();

        var areaFill = new LinearGradientBrush(
            Color.FromArgb(115, col.R, col.G, col.B),
            Color.FromArgb(4, col.R, col.G, col.B),
            90);
        areaFill.Freeze();

        ChartCanvas.Children.Add(new Path
        {
            Data = areaGeom,
            Fill = areaFill
        });

        // Soft glow line underneath
        var lineFig = new PathFigure { StartPoint = coords[0], IsClosed = false };
        for (int i = 1; i < coords.Count; i++) lineFig.Segments.Add(new LineSegment(coords[i], true));
        var lineGeom = new PathGeometry { Figures = { lineFig } };
        lineGeom.Freeze();

        var glowStroke = new SolidColorBrush(Color.FromArgb(80, col.R, col.G, col.B));
        glowStroke.Freeze();

        ChartCanvas.Children.Add(new Path
        {
            Data = lineGeom,
            Stroke = glowStroke,
            StrokeThickness = 6,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        ChartCanvas.Children.Add(new Path
        {
            Data = lineGeom,
            Stroke = AccentBrush,
            StrokeThickness = 2.4,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        var dotFill = new SolidColorBrush(col);
        dotFill.Freeze();

        int step = Math.Max(1, ordered.Count / 36);
        for (int i = 0; i < ordered.Count; i += step)
            DrawDot(coords[i], ordered[i], dotFill);
        if ((ordered.Count - 1) % step != 0)
            DrawDot(coords[^1], ordered[^1], dotFill);
    }

    private void DrawDot(Point pos, BatteryHistoryPoint pt, Brush fill)
    {
        var dot = new Ellipse
        {
            Width = 8, Height = 8,
            Fill = fill,
            Stroke = Brushes.White,
            StrokeThickness = 1.4,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"{pt.TimestampUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}  ·  {pt.Percentage}%"
        };
        Canvas.SetLeft(dot, pos.X - 4);
        Canvas.SetTop(dot, pos.Y - 4);
        ChartCanvas.Children.Add(dot);
    }

    private void DrawTime(DateTimeOffset utc, double x, double y)
    {
        var local = utc.ToLocalTime();
        var tb = new TextBlock
        {
            Text = local.ToString(local.Date == DateTime.Today ? "HH:mm" : "dd.MM HH:mm", CultureInfo.InvariantCulture),
            FontSize = 10,
            Foreground = LabelBrush
        };
        Canvas.SetLeft(tb, Math.Max(0, x));
        Canvas.SetTop(tb, y);
        ChartCanvas.Children.Add(tb);
    }
}
