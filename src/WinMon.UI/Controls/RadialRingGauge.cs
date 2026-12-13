using System.Globalization;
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

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue),
        typeof(double),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingThicknessProperty = DependencyProperty.Register(
        nameof(RingThickness),
        typeof(double),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender));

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

    public static readonly DependencyProperty ShowTicksProperty = DependencyProperty.Register(
        nameof(ShowTicks),
        typeof(bool),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(
        nameof(CenterText),
        typeof(string),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterSubTextProperty = DependencyProperty.Register(
        nameof(CenterSubText),
        typeof(string),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterTextBrushProperty = DependencyProperty.Register(
        nameof(CenterTextBrush),
        typeof(Brush),
        typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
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

    public bool ShowTicks
    {
        get => (bool)GetValue(ShowTicksProperty);
        set => SetValue(ShowTicksProperty, value);
    }

    public string CenterText
    {
        get => (string)GetValue(CenterTextProperty);
        set => SetValue(CenterTextProperty, value);
    }

    public string CenterSubText
    {
        get => (string)GetValue(CenterSubTextProperty);
        set => SetValue(CenterSubTextProperty, value);
    }

    public Brush? CenterTextBrush
    {
        get => (Brush?)GetValue(CenterTextBrushProperty);
        set => SetValue(CenterTextBrushProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= RingThickness * 2) return;

        var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
        var tickInset = ShowTicks ? 5.5 : 1.0;
        var radius = (size - RingThickness) / 2.0 - tickInset;
        if (radius <= 2) return;

        // Optional outer calibrated tick ring + subtle inner echo track
        if (ShowTicks)
        {
            var tickPen = new Pen(TrackBrush, 1.0);
            var tickInnerR = radius + RingThickness / 2.0 + 1.5;
            var tickOuterR = tickInnerR + 3.2;
            const int tickCount = 36;
            for (var i = 0; i < tickCount; i++)
            {
                var angle = (i * (360.0 / tickCount) - 90.0) * Math.PI / 180.0;
                var lenBoost = i % 3 == 0 ? 1.4 : 0.0;
                var p1 = new Point(center.X + tickInnerR * Math.Cos(angle), center.Y + tickInnerR * Math.Sin(angle));
                var p2 = new Point(center.X + (tickOuterR + lenBoost) * Math.Cos(angle), center.Y + (tickOuterR + lenBoost) * Math.Sin(angle));
                dc.PushOpacity(i % 3 == 0 ? 0.75 : 0.35);
                dc.DrawLine(tickPen, p1, p2);
                dc.Pop();
            }

            var innerEchoR = Math.Max(4, radius - RingThickness / 2.0 - 3.5);
            dc.PushOpacity(0.35);
            dc.DrawEllipse(null, new Pen(ArcBrush, 0.8), center, innerEchoR, innerEchoR);
            dc.Pop();
        }

        // Track ring
        var trackPen = new Pen(TrackBrush, RingThickness);
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        var max = MaxValue > 0 ? MaxValue : 100.0;
        var pct = Math.Clamp(Value / max * 100.0, 0.0, 100.0);
        if (pct >= 0.3)
        {
            if (pct >= 99.7)
            {
                DrawCircleArc(dc, center, radius);
            }
            else
            {
                const double startDeg = -90.0;
                var sweepDeg = pct * 3.6;
                var geom = BuildArcGeometry(center, radius, startDeg, sweepDeg);

                if (EnableNeonGlow)
                {
                    dc.PushOpacity(0.24);
                    dc.DrawGeometry(null, new Pen(ArcBrush, RingThickness + 5.0)
                    {
                        StartLineCap = PenLineCap.Round,
                        EndLineCap = PenLineCap.Round
                    }, geom);
                    dc.Pop();
                }

                dc.DrawGeometry(null, new Pen(ArcBrush, RingThickness)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                }, geom);
            }
        }

        // Centered digital telemetry readout inside dial
        if (!string.IsNullOrEmpty(CenterText))
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var font = TryFindResource("ThemeHeroFont") as FontFamily ?? new FontFamily("Segoe UI Variable Display, Segoe UI");
            var valBrush = CenterTextBrush ?? TryFindResource("BrushStep12") as Brush ?? Brushes.White;
            var mutedBrush = TryFindResource("BrushStep11") as Brush ?? Brushes.Gray;

            var mainFontSize = Math.Clamp(size * 0.21, 12.0, 26.0);
            var mainTf = new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var mainFt = new FormattedText(CenterText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, mainTf, mainFontSize, valBrush, dpi);

            if (!string.IsNullOrEmpty(CenterSubText))
            {
                var subFontSize = Math.Clamp(size * 0.10, 9.5, 12.0);
                var subTf = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                var subFt = new FormattedText(CenterSubText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, subTf, subFontSize, mutedBrush, dpi);

                var totalH = subFt.Height + mainFt.Height - 2;
                var topY = center.Y - totalH / 2.0;
                dc.DrawText(subFt, new Point(center.X - subFt.Width / 2.0, topY));
                dc.DrawText(mainFt, new Point(center.X - mainFt.Width / 2.0, topY + subFt.Height - 2));
            }
            else
            {
                dc.DrawText(mainFt, new Point(center.X - mainFt.Width / 2.0, center.Y - mainFt.Height / 2.0));
            }
        }
    }

    private void DrawCircleArc(DrawingContext dc, Point center, double radius)
    {
        if (EnableNeonGlow)
        {
            dc.PushOpacity(0.24);
            dc.DrawEllipse(null, new Pen(ArcBrush, RingThickness + 5.0), center, radius, radius);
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
