using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

public sealed class MultiWaveScope : FrameworkElement
{
    private double _cpuAmp = 0.45;
    private double _gpuAmp = 0.55;
    private double _diskAmp = 0.30;
    private double _netAmp = 0.25;
    private double _phase;
    private bool _enableNeonGlow;

    public bool EnableNeonGlow
    {
        get => _enableNeonGlow;
        set { _enableNeonGlow = value; InvalidateVisual(); }
    }

    public void UpdateAmplitudes(double cpuPct, double gpuPct, double diskScore, double netScore)
    {
        _cpuAmp = Math.Clamp(cpuPct / 100.0, 0.14, 0.92);
        _gpuAmp = Math.Clamp(gpuPct / 100.0, 0.12, 0.90);
        _diskAmp = Math.Clamp(diskScore / 100.0, 0.10, 0.85);
        _netAmp = Math.Clamp(netScore / 100.0, 0.10, 0.85);
        _phase += 0.42;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 40 || h < 40) return;

        var gridBrush = TryFindResource("BrushStep6") as Brush ?? Brushes.DimGray;
        var accent = TryFindResource("BrushAccent9") as Brush ?? Brushes.Cyan;
        var secondary = TryFindResource("BrushSecondary9") as Brush ?? Brushes.MediumPurple;
        var success = TryFindResource("BrushSuccess9") as Brush ?? Brushes.LimeGreen;
        var warn = TryFindResource("BrushWarning9") as Brush ?? Brushes.Orange;

        // Square oscilloscope grid + strong horizontal center baseline
        var gridPen = new Pen(gridBrush, 0.5);
        dc.PushOpacity(0.35);
        for (double x = 0; x <= w; x += 18) dc.DrawLine(gridPen, new Point(x, 0), new Point(x, h));
        for (double y = 0; y <= h; y += 18) dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));
        dc.Pop();

        var cy = h / 2.0;
        dc.PushOpacity(0.65);
        dc.DrawLine(new Pen(gridBrush, 0.9), new Point(0, cy), new Point(w, cy));
        dc.Pop();

        DrawHarmonicWave(dc, w, h, cy, _cpuAmp, 3.2, _phase, accent);
        DrawHarmonicWave(dc, w, h, cy, _gpuAmp, 4.1, _phase + 1.3, secondary);
        DrawHarmonicWave(dc, w, h, cy, _diskAmp, 5.0, _phase + 2.4, success);
        DrawHarmonicWave(dc, w, h, cy, _netAmp, 2.5, _phase + 3.6, warn);
    }

    private void DrawHarmonicWave(DrawingContext dc, double w, double h, double cy, double amp, double freq, double phase, Brush stroke)
    {
        const int steps = 42;
        var maxHalf = (h / 2.0 - 4.0) * amp;
        var fig = new PathFigure { IsClosed = false, IsFilled = false };
        var mirrorFig = new PathFigure { IsClosed = false, IsFilled = false };

        for (var i = 0; i <= steps; i++)
        {
            var xr = i / (double)steps;
            var env = Math.Sin(xr * Math.PI); // taper smoothly at left and right edges
            var yOff = Math.Sin(xr * Math.PI * freq + phase) * Math.Cos(xr * Math.PI * 1.4 - phase * 0.4) * maxHalf * env;
            var x = xr * w;
            var pTop = new Point(x, cy - yOff);
            var pBot = new Point(x, cy + yOff * 0.72);
            if (i == 0)
            {
                fig.StartPoint = pTop;
                mirrorFig.StartPoint = pBot;
            }
            else
            {
                fig.Segments.Add(new LineSegment(pTop, true));
                mirrorFig.Segments.Add(new LineSegment(pBot, true));
            }
        }

        var g1 = new PathGeometry([fig]);
        var g2 = new PathGeometry([mirrorFig]);

        if (_enableNeonGlow)
        {
            dc.PushOpacity(0.22);
            dc.DrawGeometry(null, new Pen(stroke, 3.4), g1);
            dc.Pop();
        }
        dc.PushOpacity(0.88);
        dc.DrawGeometry(null, new Pen(stroke, 1.3), g1);
        dc.Pop();
        dc.PushOpacity(0.40);
        dc.DrawGeometry(null, new Pen(stroke, 1.0), g2);
        dc.Pop();
    }
}
