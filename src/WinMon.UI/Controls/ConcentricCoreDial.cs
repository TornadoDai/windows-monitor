using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class ConcentricCoreDial : FrameworkElement
{
    public static readonly DependencyProperty CpuValueProperty = DependencyProperty.Register(
        nameof(CpuValue), typeof(double), typeof(ConcentricCoreDial),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GpuValueProperty = DependencyProperty.Register(
        nameof(GpuValue), typeof(double), typeof(ConcentricCoreDial),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MemValueProperty = DependencyProperty.Register(
        nameof(MemValue), typeof(double), typeof(ConcentricCoreDial),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThermalValueProperty = DependencyProperty.Register(
        nameof(ThermalValue), typeof(double), typeof(ConcentricCoreDial),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TotalLoadValueProperty = DependencyProperty.Register(
        nameof(TotalLoadValue), typeof(double), typeof(ConcentricCoreDial),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EnableNeonGlowProperty = DependencyProperty.Register(
        nameof(EnableNeonGlow), typeof(bool), typeof(ConcentricCoreDial),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double CpuValue { get => (double)GetValue(CpuValueProperty); set => SetValue(CpuValueProperty, value); }
    public double GpuValue { get => (double)GetValue(GpuValueProperty); set => SetValue(GpuValueProperty, value); }
    public double MemValue { get => (double)GetValue(MemValueProperty); set => SetValue(MemValueProperty, value); }
    public double ThermalValue { get => (double)GetValue(ThermalValueProperty); set => SetValue(ThermalValueProperty, value); }
    public double TotalLoadValue { get => (double)GetValue(TotalLoadValueProperty); set => SetValue(TotalLoadValueProperty, value); }
    public bool EnableNeonGlow { get => (bool)GetValue(EnableNeonGlowProperty); set => SetValue(EnableNeonGlowProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size < 100) return;

        var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
        var outerR = size / 2.0 - 6.0;

        var voidBrush = TryFindResource("BrushStep1") as Brush ?? Brushes.Black;
        var trackBrush = TryFindResource("BrushStep4") as Brush ?? Brushes.DimGray;
        var accent = TryFindResource("BrushAccent9") as Brush ?? Brushes.Cyan;
        var accentLight = TryFindResource("BrushAccent11") as Brush ?? Brushes.Cyan;
        var secondary = TryFindResource("BrushSecondary9") as Brush ?? Brushes.MediumPurple;
        var success = TryFindResource("BrushSuccess9") as Brush ?? Brushes.LimeGreen;
        var warn = TryFindResource("BrushWarning9") as Brush ?? Brushes.Orange;
        var textBrush = TryFindResource("BrushStep12") as Brush ?? Brushes.White;
        var mutedBrush = TryFindResource("BrushStep11") as Brush ?? Brushes.Gray;
        var borderBrush = TryFindResource("BrushCardBorder") as Brush ?? Brushes.DimGray;
        var cardBrush = TryFindResource("BrushStep2") as Brush ?? Brushes.Black;
        var font = TryFindResource("ThemeHeroFont") as FontFamily ?? new FontFamily("Segoe UI Variable Display, Segoe UI");

        // Layer 1: Ambient radial halo behind reactor
        if (accent is SolidColorBrush acb)
        {
            var c = acb.Color;
            var haloAlpha = EnableNeonGlow ? (byte)55 : (byte)28;
            var halo = new RadialGradientBrush(Color.FromArgb(haloAlpha, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
            dc.DrawEllipse(halo, null, center, outerR, outerR);
        }

        // Layer 2: Outer dashed orbital bezel + directional arc brackets
        var dashPen = new Pen(borderBrush, 1.0) { DashStyle = new DashStyle([4, 5], 0) };
        dc.PushOpacity(0.5);
        dc.DrawEllipse(null, dashPen, center, outerR - 1.0, outerR - 1.0);
        dc.Pop();
        DrawBracketArc(dc, center, outerR + 1.5, -35, 70, accent);
        DrawBracketArc(dc, center, outerR + 1.5, 145, 70, accent);

        // Layer 3: Outer 72-tick precision compass ring
        var tickOuter = outerR - 5.0;
        for (var i = 0; i < 72; i++)
        {
            var isMajor = i % 6 == 0;
            var angle = (i * 5.0 - 90.0) * Math.PI / 180.0;
            var len = isMajor ? 7.5 : 3.8;
            var p0 = new Point(center.X + (tickOuter - len) * Math.Cos(angle), center.Y + (tickOuter - len) * Math.Sin(angle));
            var p1 = new Point(center.X + tickOuter * Math.Cos(angle), center.Y + tickOuter * Math.Sin(angle));
            dc.PushOpacity(isMajor ? 0.85 : 0.35);
            dc.DrawLine(new Pen(isMajor ? accent : borderBrush, isMajor ? 1.5 : 0.8), p0, p1);
            dc.Pop();
        }

        // Layer 4: Chunky segmented multi-arc power/load ring (11px thick)
        var mainArcR = outerR - 21.0;
        dc.PushOpacity(0.45);
        dc.DrawEllipse(null, new Pen(trackBrush, 11.0), center, mainArcR, mainArcR);
        dc.Pop();

        // CPU arc (left/top quadrant), Thermal arc (top-right), GPU arc (bottom-right), MEM arc (bottom-left)
        DrawSectorArc(dc, center, mainArcR, 11.0, -210, 125 * Clamp01(CpuValue), accent);
        DrawSectorArc(dc, center, mainArcR, 11.0, -75, 110 * Clamp01(ThermalValue), warn);
        DrawSectorArc(dc, center, mainArcR, 11.0, 45, 95 * Clamp01(GpuValue), secondary);
        DrawSectorArc(dc, center, mainArcR, 11.0, 150, 75 * Clamp01(MemValue), success);

        // Overlay radial dark slits every 10 deg to give authentic segmented HUD LED look
        var slitPen = new Pen(voidBrush, 1.5);
        for (var deg = 0; deg < 360; deg += 10)
        {
            var a = deg * Math.PI / 180.0;
            var p0 = new Point(center.X + (mainArcR - 6.0) * Math.Cos(a), center.Y + (mainArcR - 6.0) * Math.Sin(a));
            var p1 = new Point(center.X + (mainArcR + 6.0) * Math.Cos(a), center.Y + (mainArcR + 6.0) * Math.Sin(a));
            dc.DrawLine(slitPen, p0, p1);
        }

        // Layer 5: Parallel inner luminous echo ring
        var innerArcR = mainArcR - 11.5;
        dc.PushOpacity(0.4);
        dc.DrawEllipse(null, new Pen(trackBrush, 3.0), center, innerArcR, innerArcR);
        dc.Pop();
        DrawSectorArc(dc, center, innerArcR, 3.0, -90, 355 * Clamp01(TotalLoadValue), accent);

        // Layer 6: Inner 48-tick micro-bezel
        var microR = innerArcR - 5.5;
        for (var i = 0; i < 48; i++)
        {
            var angle = (i * 7.5 - 90.0) * Math.PI / 180.0;
            var p0 = new Point(center.X + (microR - 3.0) * Math.Cos(angle), center.Y + (microR - 3.0) * Math.Sin(angle));
            var p1 = new Point(center.X + microR * Math.Cos(angle), center.Y + microR * Math.Sin(angle));
            dc.PushOpacity(i % 4 == 0 ? 0.7 : 0.25);
            dc.DrawLine(new Pen(borderBrush, 1.0), p0, p1);
            dc.Pop();
        }

        // Layer 7: Metallic recessed core hub + centered typography
        var hubR = Math.Max(28.0, microR - 6.0);
        dc.DrawEllipse(cardBrush, new Pen(borderBrush, 1.4), center, hubR, hubR);
        if (accent is SolidColorBrush acbInner)
        {
            var c = acbInner.Color;
            var innerGlow = new RadialGradientBrush(Color.FromArgb(EnableNeonGlow ? (byte)48 : (byte)20, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
            dc.DrawEllipse(innerGlow, null, center, hubR, hubR);
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var valSize = Math.Clamp(hubR * 0.62, 20.0, 38.0);
        var valTf = new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var valFt = new FormattedText($"{TotalLoadValue:F0}%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, valTf, valSize, EnableNeonGlow ? accentLight : textBrush, dpi);

        var topSize = Math.Clamp(hubR * 0.16, 8.0, 10.5);
        var subTf = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var topFt = new FormattedText("SYSTEM LOAD", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, subTf, topSize, mutedBrush, dpi);
        var botFt = new FormattedText("WORKLOAD", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, subTf, topSize, mutedBrush, dpi);

        var totalH = topFt.Height + valFt.Height + botFt.Height - 8;
        var y0 = center.Y - totalH / 2.0;
        dc.DrawText(topFt, new Point(center.X - topFt.Width / 2.0, y0));
        dc.DrawText(valFt, new Point(center.X - valFt.Width / 2.0, y0 + topFt.Height - 4));
        dc.DrawText(botFt, new Point(center.X - botFt.Width / 2.0, y0 + topFt.Height + valFt.Height - 8));
    }

    private static double Clamp01(double v) => Math.Clamp(v, 5.0, 100.0) / 100.0;

    private void DrawSectorArc(DrawingContext dc, Point center, double radius, double thickness, double startDeg, double sweepDeg, Brush brush)
    {
        if (radius <= 6 || sweepDeg < 1.5) return;
        var geom = BuildArc(center, radius, startDeg, sweepDeg);
        if (EnableNeonGlow)
        {
            dc.PushOpacity(0.24);
            dc.DrawGeometry(null, new Pen(brush, thickness + 5.0), geom);
            dc.Pop();
        }
        dc.DrawGeometry(null, new Pen(brush, thickness), geom);
    }

    private void DrawBracketArc(DrawingContext dc, Point center, double radius, double startDeg, double sweepDeg, Brush brush)
    {
        dc.PushOpacity(0.60);
        dc.DrawGeometry(null, new Pen(brush, 1.5), BuildArc(center, radius, startDeg, sweepDeg));
        dc.Pop();
    }

    private static PathGeometry BuildArc(Point center, double radius, double startDeg, double sweepDeg)
    {
        var sRad = startDeg * Math.PI / 180.0;
        var eRad = (startDeg + sweepDeg) * Math.PI / 180.0;
        var p0 = new Point(center.X + radius * Math.Cos(sRad), center.Y + radius * Math.Sin(sRad));
        var p1 = new Point(center.X + radius * Math.Cos(eRad), center.Y + radius * Math.Sin(eRad));

        var fig = new PathFigure { StartPoint = p0, IsClosed = false, IsFilled = false };
        fig.Segments.Add(new ArcSegment(p1, new Size(radius, radius), 0, sweepDeg > 180.0, SweepDirection.Clockwise, true));
        return new PathGeometry([fig]);
    }
}
