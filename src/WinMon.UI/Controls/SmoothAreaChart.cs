using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class ChartSeries
{
    public required string Name { get; init; }
    public string Unit { get; init; } = "%";
    public required IReadOnlyList<double> Values { get; init; }
    public required Brush Stroke { get; init; }
    public required Brush Fill { get; init; }
    public bool IsVisible { get; init; } = true;
    public bool ShowPointDots { get; init; }
}

public sealed class SmoothAreaChart : FrameworkElement
{
    private int? _hoverIndex;
    private IReadOnlyList<ChartSeries> _series = [];
    private double _minY;
    private double _maxY = 100;
    private bool _autoScaleY;
    private string _yAxisUnit = "%";
    private IReadOnlyList<string> _xAxisLabels = [];
    private double? _verticalMarkerRatio;
    private string? _verticalMarkerText;
    private bool _enableNeonGlow;
    private bool _showSquareGrid;
    private bool _compactMode;

    public SmoothAreaChart()
    {
        ClipToBounds = true;
    }

    public IReadOnlyList<ChartSeries> Series
    {
        get => _series;
        set { _series = value; InvalidateVisual(); }
    }

    public double MinY
    {
        get => _minY;
        set { _minY = value; InvalidateVisual(); }
    }

    public double MaxY
    {
        get => _maxY;
        set { _maxY = value; InvalidateVisual(); }
    }

    public bool AutoScaleY
    {
        get => _autoScaleY;
        set { _autoScaleY = value; InvalidateVisual(); }
    }

    public string YAxisUnit
    {
        get => _yAxisUnit;
        set { _yAxisUnit = value; InvalidateVisual(); }
    }

    public IReadOnlyList<string> XAxisLabels
    {
        get => _xAxisLabels;
        set { _xAxisLabels = value; InvalidateVisual(); }
    }

    public double? VerticalMarkerRatio
    {
        get => _verticalMarkerRatio;
        set { _verticalMarkerRatio = value; InvalidateVisual(); }
    }

    public string? VerticalMarkerText
    {
        get => _verticalMarkerText;
        set { _verticalMarkerText = value; InvalidateVisual(); }
    }

    public bool EnableNeonGlow
    {
        get => _enableNeonGlow;
        set { _enableNeonGlow = value; InvalidateVisual(); }
    }

    public bool ShowSquareGrid
    {
        get => _showSquareGrid;
        set { _showSquareGrid = value; InvalidateVisual(); }
    }

    public bool CompactMode
    {
        get => _compactMode;
        set { _compactMode = value; InvalidateVisual(); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        var plot = GetPlotRect();
        var maxCount = _series.Where(s => s.IsVisible).Select(s => s.Values.Count).DefaultIfEmpty(0).Max();
        if (maxCount < 2 || plot.Width <= 4 || pos.X < plot.Left || pos.X > plot.Right || pos.Y < plot.Top || pos.Y > plot.Bottom)
        {
            if (_hoverIndex is not null)
            {
                _hoverIndex = null;
                InvalidateVisual();
            }
            return;
        }

        var ratio = Math.Clamp((pos.X - plot.Left) / plot.Width, 0, 1);
        var idx = (int)Math.Round(ratio * (maxCount - 1));
        if (_hoverIndex != idx)
        {
            _hoverIndex = idx;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex is not null)
        {
            _hoverIndex = null;
            InvalidateVisual();
        }
    }

    private Rect GetPlotRect()
    {
        var leftMargin = _compactMode ? 34.0 : 46.0;
        var rightMargin = _compactMode ? 8.0 : 14.0;
        var topMargin = _compactMode ? 8.0 : 12.0;
        var bottomMargin = _compactMode ? (_xAxisLabels.Count >= 2 ? 18.0 : 6.0) : 24.0;
        var w = Math.Max(0, ActualWidth - leftMargin - rightMargin);
        var h = Math.Max(0, ActualHeight - topMargin - bottomMargin);
        return new Rect(leftMargin, topMargin, w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var plot = GetPlotRect();
        if (plot.Width <= 12 || plot.Height <= 12) return;

        // Transparent hit-test backdrop so MouseMove fires anywhere on chart
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var gridBrush = TryFindResource("BrushStep6") as Brush ?? Brushes.DimGray;
        var mutedBrush = TryFindResource("BrushStep11") as Brush ?? Brushes.Gray;
        var textBrush = TryFindResource("BrushStep12") as Brush ?? Brushes.White;
        var cardBrush = TryFindResource("BrushStep2") as Brush ?? Brushes.Black;
        var cardBorder = TryFindResource("BrushCardBorder") as Brush ?? gridBrush;
        var warnBrush = TryFindResource("BrushWarning9") as Brush ?? Brushes.Gold;
        var fontFamily = TryFindResource("ThemeHeroFont") as FontFamily ?? new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        var typeface = new Typeface(fontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var boldTypeface = new Typeface(fontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        ComputeRange(out var minY, out var maxY);
        var spanY = Math.Max(0.001, maxY - minY);

        // Horizontal gridlines (4 divisions) + optional square oscilloscope grid
        var dashedPen = new Pen(gridBrush, 0.5) { DashStyle = new DashStyle([3, 4], 0) };
        var baselinePen = new Pen(gridBrush, 0.75);
        if (_showSquareGrid)
        {
            var sqPen = new Pen(gridBrush, 0.45);
            dc.PushOpacity(0.28);
            for (var x = plot.Left + 20; x < plot.Right; x += 20)
            {
                dc.DrawLine(sqPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            }
            for (var y = plot.Top + 20; y < plot.Bottom; y += 20)
            {
                dc.DrawLine(sqPen, new Point(plot.Left, y), new Point(plot.Right, y));
            }
            dc.Pop();
        }
        for (var step = 0; step <= 4; step++)
        {
            var ratio = step / 4.0;
            var y = plot.Bottom - ratio * plot.Height;
            dc.DrawLine(step == 0 ? baselinePen : dashedPen, new Point(plot.Left, y), new Point(plot.Right, y));

            if (step is 0 or 2 or 4)
            {
                var val = minY + ratio * spanY;
                var label = FormatYLabel(val);
                var ft = MakeText(label, typeface, 12, mutedBrush, dpi);
                var ly = step == 4 ? y - 2 : step == 0 ? y - ft.Height + 2 : y - ft.Height / 2.0;
                dc.DrawText(ft, new Point(Math.Max(0, plot.Left - ft.Width - 8), ly));
            }
        }

        // X-axis vertical guide ticks & labels
        if (_xAxisLabels.Count >= 2)
        {
            var vertPen = new Pen(gridBrush, 0.5) { DashStyle = new DashStyle([2, 5], 0) };
            for (var i = 0; i < _xAxisLabels.Count; i++)
            {
                var xr = i / (double)(_xAxisLabels.Count - 1);
                var x = plot.Left + xr * plot.Width;
                if (i > 0 && i < _xAxisLabels.Count - 1)
                {
                    dc.PushOpacity(0.55);
                    dc.DrawLine(vertPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
                    dc.Pop();
                }

                var ft = MakeText(_xAxisLabels[i], typeface, 12, mutedBrush, dpi);
                var tx = i == 0 ? x : i == _xAxisLabels.Count - 1 ? x - ft.Width : x - ft.Width / 2.0;
                dc.DrawText(ft, new Point(Math.Clamp(tx, 0, Math.Max(0, ActualWidth - ft.Width)), plot.Bottom + 5));
            }
        }

        // Plot each visible series with monotone smooth cubic Bezier curves
        var visibleSeries = _series.Where(s => s.IsVisible && s.Values.Count >= 2).ToList();
        var mappedSeries = new List<(ChartSeries Series, List<Point> Points)>(visibleSeries.Count);

        dc.PushClip(new RectangleGeometry(new Rect(plot.Left - 8, plot.Top - 8, plot.Width + 16, plot.Height + 16)));
        foreach (var series in visibleSeries)
        {
            var pts = MapPoints(series.Values, plot, minY, maxY);
            mappedSeries.Add((series, pts));

            BuildSmoothGeometries(pts, plot.Bottom, out var lineGeom, out var areaGeom);
            dc.DrawGeometry(series.Fill, null, areaGeom);

            if (_enableNeonGlow)
            {
                dc.PushOpacity(0.18);
                dc.DrawGeometry(null, new Pen(series.Stroke, 6.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, lineGeom);
                dc.Pop();

                dc.PushOpacity(0.42);
                dc.DrawGeometry(null, new Pen(series.Stroke, 3.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, lineGeom);
                dc.Pop();
            }

            var corePen = new Pen(series.Stroke, 1.9)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            dc.DrawGeometry(null, corePen, lineGeom);

            if (series.ShowPointDots)
            {
                foreach (var pt in pts)
                {
                    dc.DrawEllipse(cardBrush, new Pen(series.Stroke, 1.8), pt, 3.6, 3.6);
                }
            }
            else if (pts.Count > 0)
            {
                var last = pts[^1];
                dc.PushOpacity(_enableNeonGlow ? 0.42 : 0.25);
                dc.DrawEllipse(series.Stroke, null, last, 6.5, 6.5);
                dc.Pop();
                dc.DrawEllipse(series.Stroke, null, last, 3.2, 3.2);
                dc.DrawEllipse(textBrush, null, last, 1.3, 1.3);
            }
        }
        dc.Pop();

        // Optional live vertical reference marker (e.g. current CPU temp on Fan Curve)
        if (_verticalMarkerRatio is double mr)
        {
            var mx = plot.Left + Math.Clamp(mr, 0, 1) * plot.Width;
            var markerPen = new Pen(warnBrush, 1.2) { DashStyle = new DashStyle([4, 3], 0) };
            dc.DrawLine(markerPen, new Point(mx, plot.Top), new Point(mx, plot.Bottom));

            if (!string.IsNullOrWhiteSpace(_verticalMarkerText))
            {
                var ft = MakeText(_verticalMarkerText, boldTypeface, 12, warnBrush, dpi);
                var bx = Math.Clamp(mx - ft.Width / 2.0 - 6, plot.Left, Math.Max(plot.Left, plot.Right - ft.Width - 12));
                var pill = new Rect(bx, plot.Top + 2, ft.Width + 12, ft.Height + 4);
                dc.DrawRoundedRectangle(cardBrush, new Pen(warnBrush, 0.8), pill, 4, 4);
                dc.DrawText(ft, new Point(pill.Left + 6, pill.Top + 2));
            }
        }

        // Interactive hover crosshair & tooltip readout
        if (_hoverIndex is int hi && mappedSeries.Count > 0)
        {
            var firstPts = mappedSeries[0].Points;
            if (hi >= 0 && hi < firstPts.Count)
            {
                var hx = firstPts[hi].X;
                var crossPen = new Pen(mutedBrush, 0.8) { DashStyle = new DashStyle([3, 3], 0) };
                dc.DrawLine(crossPen, new Point(hx, plot.Top), new Point(hx, plot.Bottom));

                foreach (var (s, pts) in mappedSeries)
                {
                    if (hi < pts.Count)
                    {
                        dc.DrawEllipse(cardBrush, new Pen(s.Stroke, 2.0), pts[hi], 4.2, 4.2);
                    }
                }

                DrawTooltip(dc, plot, hx, hi, mappedSeries, cardBrush, cardBorder, textBrush, typeface, boldTypeface, dpi);
            }
        }
    }

    private void DrawTooltip(
        DrawingContext dc,
        Rect plot,
        double hx,
        int index,
        List<(ChartSeries Series, List<Point> Points)> mappedSeries,
        Brush cardBrush,
        Brush cardBorder,
        Brush textBrush,
        Typeface typeface,
        Typeface boldTypeface,
        double dpi)
    {
        var lines = new List<(Brush Dot, FormattedText NameFt, FormattedText ValFt)>();
        double maxNameW = 0;
        double maxValW = 0;

        foreach (var (s, _) in mappedSeries)
        {
            if (index >= s.Values.Count) continue;
            var nameFt = MakeText(s.Name, typeface, 12, textBrush, dpi);
            var valText = $"{s.Values[index]:F1}{s.Unit}";
            var valFt = MakeText(valText, boldTypeface, 12, textBrush, dpi);
            maxNameW = Math.Max(maxNameW, nameFt.Width);
            maxValW = Math.Max(maxValW, valFt.Width);
            lines.Add((s.Stroke, nameFt, valFt));
        }
        if (lines.Count == 0) return;

        const double padX = 10;
        const double padY = 7;
        const double rowH = 18;
        var boxW = padX * 2 + 12 + maxNameW + 14 + maxValW;
        var boxH = padY * 2 + lines.Count * rowH;

        var preferRight = hx + 12 + boxW <= plot.Right;
        var boxX = preferRight ? hx + 12 : Math.Max(plot.Left + 4, hx - boxW - 12);
        var boxY = plot.Top + 8;

        var radius = _enableNeonGlow ? 2.0 : 8.0;
        dc.PushOpacity(0.95);
        dc.DrawRoundedRectangle(cardBrush, new Pen(cardBorder, 0.75), new Rect(boxX, boxY, boxW, boxH), radius, radius);
        dc.Pop();

        for (var i = 0; i < lines.Count; i++)
        {
            var y = boxY + padY + i * rowH;
            dc.DrawEllipse(lines[i].Dot, null, new Point(boxX + padX + 3, y + rowH / 2.0), 3.2, 3.2);
            dc.DrawText(lines[i].NameFt, new Point(boxX + padX + 12, y + 1));
            dc.DrawText(lines[i].ValFt, new Point(boxX + boxW - padX - lines[i].ValFt.Width, y + 1));
        }
    }

    private void ComputeRange(out double minY, out double maxY)
    {
        if (!_autoScaleY)
        {
            minY = _minY;
            maxY = _maxY;
            return;
        }

        var all = _series.Where(s => s.IsVisible).SelectMany(s => s.Values).ToList();
        if (all.Count == 0)
        {
            minY = _minY;
            maxY = _maxY;
            return;
        }

        var rawMin = all.Min();
        var rawMax = all.Max();
        var pad = Math.Max(1.0, (rawMax - rawMin) * 0.14);
        minY = rawMin >= 0 ? Math.Max(0, rawMin - pad) : rawMin - pad;
        maxY = rawMax + pad;
        if (maxY <= minY) maxY = minY + 1;
    }

    private string FormatYLabel(double value)
    {
        if (Math.Abs(value) >= 100 || Math.Abs(value - Math.Round(value)) < 0.05)
            return $"{value:F0}{_yAxisUnit}";
        return $"{value:F1}{_yAxisUnit}";
    }

    private static FormattedText MakeText(string text, Typeface typeface, double size, Brush brush, double dpi) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush, dpi);

    private static List<Point> MapPoints(IReadOnlyList<double> values, Rect plot, double minY, double maxY)
    {
        var pts = new List<Point>(values.Count);
        var span = Math.Max(0.001, maxY - minY);
        for (var i = 0; i < values.Count; i++)
        {
            var x = values.Count > 1 ? plot.Left + (i / (double)(values.Count - 1)) * plot.Width : plot.Left + plot.Width / 2.0;
            var norm = Math.Clamp((values[i] - minY) / span, 0, 1);
            var y = plot.Bottom - norm * (plot.Height - 4) - 2;
            pts.Add(new Point(x, y));
        }
        return pts;
    }

    private static void BuildSmoothGeometries(
        IReadOnlyList<Point> pts,
        double baselineY,
        out PathGeometry lineGeom,
        out PathGeometry areaGeom)
    {
        var n = pts.Count;
        var minCurveY = pts.Min(p => p.Y);
        var maxCurveY = Math.Max(baselineY, pts.Max(p => p.Y));

        var slopes = new double[n];
        if (n >= 2)
        {
            var d = new double[n - 1];
            for (var i = 0; i < n - 1; i++)
            {
                var dx = Math.Max(0.001, pts[i + 1].X - pts[i].X);
                d[i] = (pts[i + 1].Y - pts[i].Y) / dx;
            }
            slopes[0] = d[0];
            slopes[n - 1] = d[n - 2];
            for (var i = 1; i < n - 1; i++)
            {
                slopes[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) * 0.5;
            }
        }

        var lineFig = new PathFigure { StartPoint = pts[0], IsClosed = false, IsFilled = false };
        var areaFig = new PathFigure { StartPoint = new Point(pts[0].X, baselineY), IsClosed = true, IsFilled = true };
        areaFig.Segments.Add(new LineSegment(pts[0], false));

        for (var i = 0; i < n - 1; i++)
        {
            var p0 = pts[i];
            var p1 = pts[i + 1];
            var dx = (p1.X - p0.X) / 3.0;
            var c1y = Math.Clamp(p0.Y + slopes[i] * dx, minCurveY - 4, baselineY);
            var c2y = Math.Clamp(p1.Y - slopes[i + 1] * dx, minCurveY - 4, baselineY);
            var c1 = new Point(p0.X + dx, c1y);
            var c2 = new Point(p1.X - dx, c2y);

            lineFig.Segments.Add(new BezierSegment(c1, c2, p1, true));
            areaFig.Segments.Add(new BezierSegment(c1, c2, p1, true));
        }

        areaFig.Segments.Add(new LineSegment(new Point(pts[^1].X, baselineY), false));

        lineGeom = new PathGeometry([lineFig]);
        areaGeom = new PathGeometry([areaFig]);
    }
}
