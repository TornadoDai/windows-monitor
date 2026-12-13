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
        if (size < 80) return;

        var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
        var outerR = size / 2.0 - 6.0;

        var trackBrush = TryFindResource("BrushStep4") as Brush ?? Brushes.DimGray;
        var accent = TryFindResource("BrushAccent9") as Brush ?? Brushes.Cyan;
        var secondary = TryFindResource("BrushSecondary9") as Brush ?? Brushes.MediumPurple;
        var success = TryFindResource("BrushSuccess9") as Brush ?? Brushes.LimeGreen;
        var warn = TryFindResource("BrushWarning9") as Brush ?? Brushes.Orange;
        var textBrush = TryFindResource("BrushStep12") as Brush ?? Brushes.White;
        var mutedBrush = TryFindResource("BrushStep11") as Brush ?? Brushes.Gray;
        var borderBrush = TryFindResource("BrushStep6") as Brush ?? Brushes.DimGray;
        var cardBrush = TryFindResource("BrushStep2") as Brush ?? Brushes.Black;
        var font = TryFindResource("ThemeHeroFont") as FontFamily ?? new FontFamily("Segoe UI Variable Display, Segoe UI");

        // Outer compass tick halo
        const int ticks = 60;
        for (var i = 0; i < ticks; i++)
        {
            var isMajor = i % 5 == 0;
            var angle = (i * 6.0 - 90.0) * Math.PI / 180.0;
            var r0 = outerR - (isMajor ? 7.0 : 4.0);
            var p0 = new Point(center.X + r0 * Math.Cos(angle), center.Y + r0 * Math.Sin(angle));
            var p1 = new Point(center.X + outerR * Math.Cos(angle), center.Y + outerR * Math.Sin(angle));
            dc.PushOpacity(isMajor ? 0.8 : 0.35);
            dc.DrawLine(new Pen(isMajor ? accent : borderBrush, isMajor ? 1.4 : 0.8), p0, p1);
            dc.Pop();
        }

        // Subtle segmented outer HUD brackets
        DrawBracketArc(dc, center, outerR + 3.0, -40, 80, accent);
        DrawBracketArc(dc, center, outerR + 3.0, 140, 80, secondary);

        // 4 concentric telemetry rings: CPU (outer), GPU, MEM, Thermal (inner)
        var ring1 = outerR - 15.0;
        var ring2 = outerR - 26.0;
        var ring3 = outerR - 37.0;
        var ring4 = outerR - 48.0;

        DrawRing(dc, center, ring1, 6.5, -135, 315, CpuValue, accent, trackBrush);
        DrawRing(dc, center, ring2, 6.0, -45, 300, GpuValue, secondary, trackBrush);
        DrawRing(dc, center, ring3, 5.5, 45, 290, MemValue, success, trackBrush);
        DrawRing(dc, center, ring4, 5.0, 135, 280, ThermalValue, warn, trackBrush);

        // Center recessed hub
        var hubR = Math.Max(22.0, ring4 - 11.0);
        dc.DrawEllipse(cardBrush, new Pen(borderBrush, 1.0), center, hubR, hubR);

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var valSize = Math.Clamp(hubR * 0.68, 16.0, 34.0);
        var valTf = new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var valFt = new FormattedText($"{TotalLoadValue:F0}%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, valTf, valSize, textBrush, dpi);

        var subSize = Math.Clamp(hubR * 0.24, 9.5, 12.0);
        var subTf = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var subFt = new FormattedText("SYSTEM", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, subTf, subSize, mutedBrush, dpi);

        var totalH = valFt.Height + subFt.Height - 4;
        var topY = center.Y - totalH / 2.0;
        dc.DrawText(valFt, new Point(center.X - valFt.Width / 2.0, topY));
        dc.DrawText(subFt, new Point(center.X - subFt.Width / 2.0, topY + valFt.Height - 4));
    }

    private void DrawRing(DrawingContext dc, Point center, double radius, double thickness, double startDeg, double maxSweep, double value, Brush brush, Brush trackBrush)
    {
        if (radius <= 6) return;
        var trackGeom = BuildArc(center, radius, startDeg, maxSweep);
        dc.PushOpacity(0.55);
        dc.DrawGeometry(null, new Pen(trackBrush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, trackGeom);
        dc.Pop();

        var pct = Math.Clamp(value, 0, 100) / 100.0;
        var sweep = pct * maxSweep;
        if (sweep < 1.5) return;

        var activeGeom = BuildArc(center, radius, startDeg, sweep);
        if (EnableNeonGlow)
        {
            dc.PushOpacity(0.24);
            dc.DrawGeometry(null, new Pen(brush, thickness + 4.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, activeGeom);
            dc.Pop();
        }
        dc.DrawGeometry(null, new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, activeGeom);
    }

    private void DrawBracketArc(DrawingContext dc, Point center, double radius, double startDeg, double sweepDeg, Brush brush)
    {
        dc.PushOpacity(0.45);
        dc.DrawGeometry(null, new Pen(brush, 1.3), BuildArc(center, radius, startDeg, sweepDeg));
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
