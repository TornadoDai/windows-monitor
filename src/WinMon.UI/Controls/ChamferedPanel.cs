using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class ChamferedPanel : Decorator
{
    public static readonly DependencyProperty IsChamferedProperty = DependencyProperty.Register(
        nameof(IsChamfered), typeof(bool), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ChamferSizeProperty = DependencyProperty.Register(
        nameof(ChamferSize), typeof(double), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(
        nameof(BorderBrush), typeof(Brush), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(
        nameof(BorderThickness), typeof(double), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TopAccentBrushProperty = DependencyProperty.Register(
        nameof(TopAccentBrush), typeof(Brush), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsChamfered { get => (bool)GetValue(IsChamferedProperty); set => SetValue(IsChamferedProperty, value); }
    public double ChamferSize { get => (double)GetValue(ChamferSizeProperty); set => SetValue(ChamferSizeProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? BorderBrush { get => (Brush?)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public double BorderThickness { get => (double)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public Brush? TopAccentBrush { get => (Brush?)GetValue(TopAccentBrushProperty); set => SetValue(TopAccentBrushProperty, value); }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) return new Size(0, 0);
        Child.Measure(constraint);
        return Child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(0, 0, arrangeSize.Width, arrangeSize.Height));
        return arrangeSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 6 || h <= 6) return;

        var fill = Fill ?? TryFindResource("BrushCardBg") as Brush ?? Brushes.Black;
        var border = BorderBrush ?? TryFindResource("BrushCardBorder") as Brush ?? Brushes.Gray;
        var innerBorder = TryFindResource("BrushCardInnerBorder") as Brush;
        var sheen = TopAccentBrush ?? TryFindResource("BrushCardTopSheen") as Brush;
        var cyberCorner = TryFindResource("BrushCyberCorner") as Brush ?? border;

        if (!IsChamfered)
        {
            var r = Math.Min(CornerRadius, Math.Min(w, h) / 2.0);
            var rect = new Rect(0.25, 0.25, w - 0.5, h - 0.5);
            dc.DrawRoundedRectangle(fill, new Pen(border, 0.5), rect, r, r);
            if (sheen is not null)
            {
                dc.DrawLine(new Pen(sheen, 1.0), new Point(r, 1), new Point(w - r, 1));
            }
            return;
        }

        var c = Math.Min(ChamferSize, Math.Min(w, h) * 0.20);
        var outerGeom = BuildChamferedGeom(0.5, 0.5, w - 1.0, h - 1.0, c);
        dc.DrawGeometry(fill, new Pen(border, BorderThickness), outerGeom);

        if (innerBorder is not null)
        {
            var innerGeom = BuildChamferedGeom(3.5, 3.5, w - 7.0, h - 7.0, Math.Max(4, c - 2.5));
            dc.DrawGeometry(null, new Pen(innerBorder, 0.6), innerGeom);
        }

        if (sheen is not null)
        {
            dc.DrawLine(new Pen(sheen, 1.4), new Point(c + 10, 1.2), new Point(w - c - 10, 1.2));
        }

        // Architectural stepped neon bevel ticks on corners
        var tickPen = new Pen(cyberCorner, 1.8) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        dc.DrawLine(tickPen, new Point(0.5, c + 12), new Point(0.5, c));
        dc.DrawLine(tickPen, new Point(0.5, c), new Point(c, 0.5));
        dc.DrawLine(tickPen, new Point(c, 0.5), new Point(c + 12, 0.5));

        dc.DrawLine(tickPen, new Point(w - c - 12, 0.5), new Point(w - c, 0.5));
        dc.DrawLine(tickPen, new Point(w - c, 0.5), new Point(w - 0.5, c));
        dc.DrawLine(tickPen, new Point(w - 0.5, c), new Point(w - 0.5, c + 12));

        dc.DrawLine(tickPen, new Point(0.5, h - c - 12), new Point(0.5, h - c));
        dc.DrawLine(tickPen, new Point(0.5, h - c), new Point(c, h - 0.5));
        dc.DrawLine(tickPen, new Point(c, h - 0.5), new Point(c + 12, h - 0.5));

        dc.DrawLine(tickPen, new Point(w - c - 12, h - 0.5), new Point(w - c, h - 0.5));
        dc.DrawLine(tickPen, new Point(w - c, h - 0.5), new Point(w - 0.5, h - c));
        dc.DrawLine(tickPen, new Point(w - 0.5, h - c), new Point(w - 0.5, h - c - 12));
    }

    private static PathGeometry BuildChamferedGeom(double x, double y, double w, double h, double c)
    {
        var fig = new PathFigure { StartPoint = new Point(x + c, y), IsClosed = true, IsFilled = true };
        fig.Segments.Add(new LineSegment(new Point(x + w - c, y), true));
        fig.Segments.Add(new LineSegment(new Point(x + w, y + c), true));
        fig.Segments.Add(new LineSegment(new Point(x + w, y + h - c), true));
        fig.Segments.Add(new LineSegment(new Point(x + w - c, y + h), true));
        fig.Segments.Add(new LineSegment(new Point(x + c, y + h), true));
        fig.Segments.Add(new LineSegment(new Point(x, y + h - c), true));
        fig.Segments.Add(new LineSegment(new Point(x, y + c), true));
        return new PathGeometry([fig]);
    }
}
