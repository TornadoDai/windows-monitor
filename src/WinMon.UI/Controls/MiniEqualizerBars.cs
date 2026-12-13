using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class MiniEqualizerBars : FrameworkElement
{
    private IReadOnlyList<double> _values = [35, 55, 42, 78, 60, 88, 52, 70];
    private bool _enableNeonGlow;

    public IReadOnlyList<double> Values
    {
        get => _values;
        set { _values = value; InvalidateVisual(); }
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
        var count = _values.Count;
        if (w <= count * 4 || h <= 10 || count == 0) return;

        const double gap = 3.0;
        var barW = (w - gap * (count - 1)) / count;
        if (barW < 2.0) return;

        var track = TryFindResource("BrushStep4") as Brush ?? Brushes.DimGray;
        var accent = TryFindResource("BrushAccent9") as Brush ?? Brushes.Cyan;
        var accentTop = TryFindResource("BrushAccent12") as Brush ?? Brushes.White;
        Brush fill = accent;
        if (accent is SolidColorBrush ab && accentTop is SolidColorBrush atb)
        {
            fill = new LinearGradientBrush(atb.Color, ab.Color, 90);
        }

        for (var i = 0; i < count; i++)
        {
            var x = i * (barW + gap);
            dc.DrawRoundedRectangle(track, null, new Rect(x, 0, barW, h), 1.5, 1.5);

            var pct = Math.Clamp(_values[i], 6.0, 100.0) / 100.0;
            var bh = Math.Max(4.0, pct * h);
            var barRect = new Rect(x, h - bh, barW, bh);
            if (_enableNeonGlow)
            {
                dc.PushOpacity(0.25);
                dc.DrawRoundedRectangle(accent, null, new Rect(x - 1, h - bh - 1, barW + 2, bh + 1), 2, 2);
                dc.Pop();
            }
            dc.DrawRoundedRectangle(fill, null, barRect, 1.5, 1.5);
        }
    }
}
