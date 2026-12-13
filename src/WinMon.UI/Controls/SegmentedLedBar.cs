using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class SegmentedLedBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(SegmentedLedBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(int), typeof(SegmentedLedBar),
        new FrameworkPropertyMetadata(10, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EnableNeonGlowProperty = DependencyProperty.Register(
        nameof(EnableNeonGlow), typeof(bool), typeof(SegmentedLedBar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int Segments
    {
        get => (int)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public bool EnableNeonGlow
    {
        get => (bool)GetValue(EnableNeonGlowProperty);
        set => SetValue(EnableNeonGlowProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var count = Math.Max(4, Segments);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= count * 2 || h <= 2) return;

        const double gap = 2.0;
        var segW = (w - gap * (count - 1)) / count;
        if (segW < 1.5) return;

        var inactive = TryFindResource("BrushStep5") as Brush ?? Brushes.DimGray;
        var accent = TryFindResource("BrushAccent9") as Brush ?? Brushes.DeepSkyBlue;
        var warn = TryFindResource("BrushWarning9") as Brush ?? Brushes.Orange;
        var danger = TryFindResource("BrushDanger9") as Brush ?? Brushes.Red;

        var pct = Math.Clamp(Value, 0.0, 100.0);
        var activeCount = pct > 0.5 ? Math.Max(1, (int)Math.Round(pct / 100.0 * count)) : 0;
        var radius = EnableNeonGlow ? 1.0 : 1.5;

        for (var i = 0; i < count; i++)
        {
            var x = i * (segW + gap);
            var rect = new Rect(x, 0, segW, h);
            if (i < activeCount)
            {
                var segRatio = (i + 1.0) / count;
                var segBrush = segRatio > 0.82 ? danger : segRatio > 0.60 ? warn : accent;
                dc.DrawRoundedRectangle(segBrush, null, rect, radius, radius);
            }
            else
            {
                dc.DrawRoundedRectangle(inactive, null, rect, radius, radius);
            }
        }
    }
}
