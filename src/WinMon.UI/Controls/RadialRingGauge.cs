using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class RadialRingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(double),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingThicknessProperty = DependencyProperty.Register(
        nameof(RingThickness),
        typeof(double),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(5.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush),
        typeof(Brush),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ArcBrushProperty = DependencyProperty.Register(
        nameof(ArcBrush),
        typeof(Brush),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EnableNeonGlowProperty = DependencyProperty.Register(
        nameof(EnableNeonGlow),
        typeof(bool),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double RingThickness
    {
        get => (double)GetValue(RingThicknessProperty);
        set => SetValue(RingThicknessProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush ArcBrush
    {
        get => (Brush)GetValue(ArcBrushProperty);
        set => SetValue(ArcBrushProperty, value);
    }

    public bool EnableNeonGlow
    {
        get => (bool)GetValue(EnableNeonGlowProperty);
        set => SetValue(EnableNeonGlowProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= RingThickness * 2) return;

        var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
        var radius = (size - RingThickness) / 2.0 - 1.0;
        if (radius <= 2) return;

        // Track ring
        var trackPen = new Pen(TrackBrush, RingThickness);
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        var clamped = Math.Clamp(Value, 0.0, 100.0);
        if (clamped < 0.3) return;

        if (clamped >= 99.7)
        {
            DrawCircleArc(dc, center, radius);
            return;
        }

        const double startDeg = -90.0;
        var sweepDeg = clamped * 3.6;
        var geom = BuildArcGeometry(center, radius, startDeg, sweepDeg);

        if (EnableNeonGlow)
        {
            dc.PushOpacity(0.28);
            dc.DrawGeometry(null, new Pen(ArcBrush, RingThickness + 4.5)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            }, geom);
            dc.Pop();
        }

        dc.DrawGeometry(null, new Pen(ArcBrush, RingThickness)
        {
            StartLineCap = EnableNeonGlow ? PenLineCap.Square : PenLineCap.Round,
            EndLineCap = EnableNeonGlow ? PenLineCap.Square : PenLineCap.Round
        }, geom);
    }

    private void DrawCircleArc(DrawingContext dc, Point center, double radius)
    {
        if (EnableNeonGlow)
        {
            dc.PushOpacity(0.28);
            dc.DrawEllipse(null, new Pen(ArcBrush, RingThickness + 4.5), center, radius, radius);
            dc.Pop();
        }
        dc.DrawEllipse(null, new Pen(ArcBrush, RingThickness), center, radius, radius);
    }

    private static PathGeometry BuildArcGeometry(Point center, double radius, double startDeg, double sweepDeg)
    {
        var startRad = startDeg * Math.PI / 180.0;
        var endRad = (startDeg + sweepDeg) * Math.PI / 180.0;

        var startPt = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
        var endPt = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

        var fig = new PathFigure { StartPoint = startPt, IsClosed = false, IsFilled = false };
        fig.Segments.Add(new ArcSegment(
            endPt,
            new Size(radius, radius),
            0,
            sweepDeg > 180.0,
            SweepDirection.Clockwise,
            true));

        return new PathGeometry([fig]);
    }
}
