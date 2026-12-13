using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class CircuitTraceBackdrop : FrameworkElement
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(CircuitTraceBackdrop),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!IsActive || ActualWidth < 120 || ActualHeight < 120) return;

        var traceBrush = TryFindResource("BrushAccent6") as Brush ?? Brushes.DeepSkyBlue;
        var nodeBrush = TryFindResource("BrushAccent9") as Brush ?? Brushes.Cyan;
        var w = ActualWidth;
        var h = ActualHeight;
        var cy = h * 0.5;
        var cx = w * 0.5;

        var tracePen = new Pen(traceBrush, 1.0);
        dc.PushOpacity(0.28);

        // Symmetric left & right PCB traces branching out from behind center dial
        double[] offsets = [-68, -42, -16, 16, 42, 68];
        foreach (var off in offsets)
        {
            var y0 = cy + off * 0.55;
            var y1 = cy + off;
            var bend = Math.Abs(off) * 0.65;

            // Left branch
            var lx0 = cx - 70;
            dc.DrawLine(tracePen, new Point(lx0, y0), new Point(lx0 - 38, y0));
            dc.DrawLine(tracePen, new Point(lx0 - 38, y0), new Point(lx0 - 38 - bend, y1));
            dc.DrawLine(tracePen, new Point(lx0 - 38 - bend, y1), new Point(4, y1));
            dc.DrawEllipse(nodeBrush, null, new Point(12, y1), 2.0, 2.0);

            // Right branch
            var rx0 = cx + 70;
            dc.DrawLine(tracePen, new Point(rx0, y0), new Point(rx0 + 38, y0));
            dc.DrawLine(tracePen, new Point(rx0 + 38, y0), new Point(rx0 + 38 + bend, y1));
            dc.DrawLine(tracePen, new Point(rx0 + 38 + bend, y1), new Point(w - 4, y1));
            dc.DrawEllipse(nodeBrush, null, new Point(w - 12, y1), 2.0, 2.0);
        }

        dc.Pop();
    }
}
