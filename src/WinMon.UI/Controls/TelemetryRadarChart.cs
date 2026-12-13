using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class TelemetryRadarChart : FrameworkElement
{
    private IReadOnlyList<double> _values = [20, 15, 45, 30, 15, 25];
    private IReadOnlyList<string> _labels = ["CPU", "GPU", "MEM", "VRAM", "DISK", "NET"];
    private bool _enableNeonGlow;

    public IReadOnlyList<double> Values
    {
        get => _values;
        set { _values = value; InvalidateVisual(); }
    }

    public IReadOnlyList<string> Labels
    {
        get => _labels;
        set { _labels = value; InvalidateVisual(); }
    }

    public bool EnableNeonGlow
    {
        get => _enableNeonGlow;
        set { _enableNeonGlow = value; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 80 || h < 80 || _values.Count < 3) return;

        var count = _values.Count;
        var center = new Point(w / 2.0, h / 2.0);
        var radius = Math.Min(w, h) / 2.0 - 26.0;
        if (radius <= 14) return;

        var gridBrush = TryFindResource("BrushStep6") as Brush ?? Brushes.DimGray;
        var mutedBrush = TryFindResource("BrushStep11") as Brush ?? Brushes.Gray;
        var strokeBrush = TryFindResource("BrushWarning9") as Brush ?? Brushes.Orange;
        var fillBrush = TryFindResource("BrushThermalArea") as Brush ?? new SolidColorBrush(Color.FromArgb(64, 255, 140, 26));
        var font = TryFindResource("ThemeHeroFont") as FontFamily ?? new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tf = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        // 4 concentric polygon web rings
        var webPen = new Pen(gridBrush, 0.7);
        for (var ring = 1; ring <= 4; ring++)
        {
            var r = radius * (ring / 4.0);
            var fig = new PathFigure { IsClosed = true, IsFilled = false };
            for (var i = 0; i < count; i++)
            {
                var pt = AxisPoint(center, r, i, count);
                if (i == 0) fig.StartPoint = pt;
                else fig.Segments.Add(new LineSegment(pt, true));
            }
            dc.PushOpacity(ring == 4 ? 0.75 : 0.45);
            dc.DrawGeometry(null, webPen, new PathGeometry([fig]));
            dc.Pop();
        }

        // Radial axes & outer axis labels
        for (var i = 0; i < count; i++)
        {
            var outer = AxisPoint(center, radius, i, count);
            dc.PushOpacity(0.5);
            dc.DrawLine(webPen, center, outer);
            dc.Pop();

            if (i < _labels.Count)
            {
                var labelPt = AxisPoint(center, radius + 13.0, i, count);
                var ft = new FormattedText(_labels[i], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 11.5, mutedBrush, dpi);
                dc.DrawText(ft, new Point(labelPt.X - ft.Width / 2.0, labelPt.Y - ft.Height / 2.0));
            }
        }

        // Data polygon
        var dataPts = new List<Point>(count);
        var dataFig = new PathFigure { IsClosed = true, IsFilled = true };
        for (var i = 0; i < count; i++)
        {
            var ratio = Math.Clamp(_values[i], 4.0, 100.0) / 100.0;
            var pt = AxisPoint(center, radius * ratio, i, count);
            dataPts.Add(pt);
            if (i == 0) dataFig.StartPoint = pt;
            else dataFig.Segments.Add(new LineSegment(pt, true));
        }

        var dataGeom = new PathGeometry([dataFig]);
        dc.DrawGeometry(fillBrush, null, dataGeom);

        if (_enableNeonGlow)
        {
            dc.PushOpacity(0.28);
            dc.DrawGeometry(null, new Pen(strokeBrush, 4.5) { LineJoin = PenLineJoin.Round }, dataGeom);
            dc.Pop();
        }
        dc.DrawGeometry(null, new Pen(strokeBrush, 1.6) { LineJoin = PenLineJoin.Round }, dataGeom);

        foreach (var pt in dataPts)
        {
            dc.DrawEllipse(strokeBrush, null, pt, 2.5, 2.5);
        }
    }

    private static Point AxisPoint(Point center, double radius, int index, int total)
    {
        var angle = (index * (360.0 / total) - 90.0) * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
    }
}
