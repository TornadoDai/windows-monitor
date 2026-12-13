using System.Windows;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class CircuitTraceBackdrop : FrameworkElement
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(CircuitTraceBackdrop),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly double[] TraceOffsets = [-68, -42, -16, 16, 42, 68];

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;

    private Pen _tracePen = null!;
    private Brush _nodeBrush = Brushes.Cyan;

    private double _cachedW = -1;
    private double _cachedH = -1;
    private StreamGeometry? _tracesGeom;
    private GeometryGroup? _nodesGeom;

    public CircuitTraceBackdrop()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_isThemeSubscribed)
        {
            ThemeManager.SkinChanged += OnThemeSkinChanged;
            _isThemeSubscribed = true;
        }
        _themeCacheDirty = true;
        InvalidateVisual();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_isThemeSubscribed)
        {
            ThemeManager.SkinChanged -= OnThemeSkinChanged;
            _isThemeSubscribed = false;
        }
    }

    private void OnThemeSkinChanged(WinMon.Contracts.Config.SkinId _)
    {
        if (Dispatcher.CheckAccess())
        {
            _themeCacheDirty = true;
            InvalidateVisual();
        }
        else
        {
            Dispatcher.BeginInvoke(() =>
            {
                _themeCacheDirty = true;
                InvalidateVisual();
            });
        }
    }

    private void EnsureThemeCache()
    {
        if (!_themeCacheDirty) return;

        var traceBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent6", Brushes.DeepSkyBlue);
        var nodeBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent9", Brushes.Cyan);

        _tracePen = ControlRenderResources.CreateFrozenPen(traceBrush, 1.0, opacity: 0.28);
        _nodeBrush = ControlRenderResources.CreateFrozenBrushWithOpacity(nodeBrush, 0.28);

        _themeCacheDirty = false;
    }

    private void EnsureGeometryCache(double w, double h)
    {
        if (Math.Abs(_cachedW - w) < 0.01 &&
            Math.Abs(_cachedH - h) < 0.01 &&
            _tracesGeom is not null &&
            _nodesGeom is not null)
        {
            return;
        }

        _cachedW = w;
        _cachedH = h;

        var cy = h * 0.5;
        var cx = w * 0.5;

        var traces = new StreamGeometry();
        var nodes = new GeometryGroup();
        using (var ctx = traces.Open())
        {
            foreach (var off in TraceOffsets)
            {
                var y0 = cy + off * 0.55;
                var y1 = cy + off;
                var bend = Math.Abs(off) * 0.65;

                // Left PCB branch
                var lx0 = cx - 70.0;
                ctx.BeginFigure(new Point(lx0, y0), isFilled: false, isClosed: false);
                ctx.LineTo(new Point(lx0 - 38.0, y0), isStroked: true, isSmoothJoin: false);
                ctx.LineTo(new Point(lx0 - 38.0 - bend, y1), isStroked: true, isSmoothJoin: false);
                ctx.LineTo(new Point(4.0, y1), isStroked: true, isSmoothJoin: false);
                nodes.Children.Add(new EllipseGeometry(new Point(12.0, y1), 2.0, 2.0));

                // Right PCB branch
                var rx0 = cx + 70.0;
                ctx.BeginFigure(new Point(rx0, y0), isFilled: false, isClosed: false);
                ctx.LineTo(new Point(rx0 + 38.0, y0), isStroked: true, isSmoothJoin: false);
                ctx.LineTo(new Point(rx0 + 38.0 + bend, y1), isStroked: true, isSmoothJoin: false);
                ctx.LineTo(new Point(w - 4.0, y1), isStroked: true, isSmoothJoin: false);
                nodes.Children.Add(new EllipseGeometry(new Point(w - 12.0, y1), 2.0, 2.0));
            }
        }

        traces.Freeze();
        nodes.Freeze();
        _tracesGeom = traces;
        _nodesGeom = nodes;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (!IsActive || w < 120 || h < 120) return;

        EnsureThemeCache();
        EnsureGeometryCache(w, h);

        if (_tracesGeom is not null)
        {
            dc.DrawGeometry(null, _tracePen, _tracesGeom);
        }
        if (_nodesGeom is not null)
        {
            dc.DrawGeometry(_nodeBrush, null, _nodesGeom);
        }
    }
}
