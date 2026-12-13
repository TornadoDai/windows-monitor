using System.Windows;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class MultiWaveScope : FrameworkElement
{
    public const int DefaultCapacity = 48;

    public static readonly DependencyProperty EnableNeonGlowProperty = DependencyProperty.Register(
        nameof(EnableNeonGlow), typeof(bool), typeof(MultiWaveScope),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnStylePropertyChanged));

    public static readonly DependencyProperty Channel0BrushProperty = DependencyProperty.Register(
        nameof(Channel0Brush), typeof(Brush), typeof(MultiWaveScope),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnStylePropertyChanged));

    public static readonly DependencyProperty Channel1BrushProperty = DependencyProperty.Register(
        nameof(Channel1Brush), typeof(Brush), typeof(MultiWaveScope),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnStylePropertyChanged));

    public static readonly DependencyProperty Channel2BrushProperty = DependencyProperty.Register(
        nameof(Channel2Brush), typeof(Brush), typeof(MultiWaveScope),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnStylePropertyChanged));

    public static readonly DependencyProperty Channel3BrushProperty = DependencyProperty.Register(
        nameof(Channel3Brush), typeof(Brush), typeof(MultiWaveScope),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnStylePropertyChanged));

    private readonly double[] _ch0 = new double[DefaultCapacity];
    private readonly double[] _ch1 = new double[DefaultCapacity];
    private readonly double[] _ch2 = new double[DefaultCapacity];
    private readonly double[] _ch3 = new double[DefaultCapacity];
    private int _head;
    private int _count;

    private readonly Point[] _ptsScratch = new Point[DefaultCapacity];
    private readonly double[] _secantScratch = new double[DefaultCapacity];
    private readonly double[] _slopeScratch = new double[DefaultCapacity];

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;
    private bool _penCacheDirty = true;

    private Brush _gridBrush = Brushes.DimGray;
    private Brush _dotHighlightBrush = Brushes.White;
    private Brush _themeCh0Brush = Brushes.Cyan;
    private Brush _themeCh1Brush = Brushes.MediumPurple;
    private Brush _themeCh2Brush = Brushes.Orange;
    private Brush _themeCh3Brush = Brushes.LimeGreen;

    private Pen _gridPen = null!;
    private Pen _centerAxisPen = null!;
    private Pen _standbyBaselinePen = null!;
    private Pen _standbyGlowPen = null!;

    private readonly ChannelRenderSet[] _channelSets = new ChannelRenderSet[4];

    private double _cachedW = -1;
    private double _cachedH = -1;
    private StreamGeometry? _gridGeom;
    private StreamGeometry? _reticleGeom;
    private RectangleGeometry? _clipGeom;

    private readonly struct ChannelRenderSet(Brush coreBrush, Brush haloBrush, Pen corePen, Pen glowOuterPen, Pen glowInnerPen)
    {
        public Brush CoreBrush { get; } = coreBrush;
        public Brush HaloBrush { get; } = haloBrush;
        public Pen CorePen { get; } = corePen;
        public Pen GlowOuterPen { get; } = glowOuterPen;
        public Pen GlowInnerPen { get; } = glowInnerPen;
    }

    public MultiWaveScope()
    {
        ClipToBounds = true;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public int SampleCapacity => DefaultCapacity;
    public int SampleCount => _count;

    public bool EnableNeonGlow
    {
        get => (bool)GetValue(EnableNeonGlowProperty);
        set => SetValue(EnableNeonGlowProperty, value);
    }

    public Brush? Channel0Brush
    {
        get => (Brush?)GetValue(Channel0BrushProperty);
        set => SetValue(Channel0BrushProperty, value);
    }

    public Brush? Channel1Brush
    {
        get => (Brush?)GetValue(Channel1BrushProperty);
        set => SetValue(Channel1BrushProperty, value);
    }

    public Brush? Channel2Brush
    {
        get => (Brush?)GetValue(Channel2BrushProperty);
        set => SetValue(Channel2BrushProperty, value);
    }

    public Brush? Channel3Brush
    {
        get => (Brush?)GetValue(Channel3BrushProperty);
        set => SetValue(Channel3BrushProperty, value);
    }

    public void PushSample(double ch0, double ch1, double ch2, double ch3)
    {
        _ch0[_head] = ClampSample(ch0);
        _ch1[_head] = ClampSample(ch1);
        _ch2[_head] = ClampSample(ch2);
        _ch3[_head] = ClampSample(ch3);

        _head = (_head + 1) % DefaultCapacity;
        if (_count < DefaultCapacity)
        {
            _count++;
        }

        InvalidateVisual();
    }

    public void ClearSamples()
    {
        _head = 0;
        _count = 0;
        Array.Clear(_ch0);
        Array.Clear(_ch1);
        Array.Clear(_ch2);
        Array.Clear(_ch3);
        InvalidateVisual();
    }

    // Backwards-compatible alias forwarding directly into the live 4-channel oscilloscope buffer
    public void UpdateAmplitudes(double cpuPct, double gpuPct, double diskScore, double netScore)
        => PushSample(cpuPct, gpuPct, diskScore, netScore);

    private static double ClampSample(double value)
        => double.IsFinite(value) ? Math.Clamp(value, 0.0, 100.0) : 0.0;

    private static void OnStylePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MultiWaveScope scope)
        {
            scope._penCacheDirty = true;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_isThemeSubscribed)
        {
            ThemeManager.SkinChanged += OnThemeSkinChanged;
            _isThemeSubscribed = true;
        }
        _themeCacheDirty = true;
        _penCacheDirty = true;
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
            _penCacheDirty = true;
            InvalidateVisual();
        }
        else
        {
            Dispatcher.BeginInvoke(() =>
            {
                _themeCacheDirty = true;
                _penCacheDirty = true;
                InvalidateVisual();
            });
        }
    }

    private void EnsureCaches()
    {
        if (_themeCacheDirty)
        {
            _gridBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep6", Brushes.DimGray);
            _dotHighlightBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep12", Brushes.White);

            // Ch0 CPU (Cyan), Ch1 GPU (Purple), Ch2 Disk I/O (Amber), Ch3 Network (Emerald)
            _themeCh0Brush = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent9", Brushes.Cyan);
            _themeCh1Brush = ControlRenderResources.ResolveFrozenBrush(this, "BrushSecondary9", Brushes.MediumPurple);
            _themeCh2Brush = ControlRenderResources.ResolveFrozenBrush(this, "BrushWarning9", Brushes.Orange);
            _themeCh3Brush = ControlRenderResources.ResolveFrozenBrush(this, "BrushSuccess9", Brushes.LimeGreen);

            _gridPen = ControlRenderResources.CreateFrozenPen(_gridBrush, 0.5, opacity: 0.28);
            _centerAxisPen = ControlRenderResources.CreateFrozenPen(_gridBrush, 0.8, opacity: 0.55);

            _themeCacheDirty = false;
            _penCacheDirty = true;
        }

        if (_penCacheDirty)
        {
            var glow = EnableNeonGlow;
            var b0 = Channel0Brush is not null ? ControlRenderResources.FreezeBrush(Channel0Brush) : _themeCh0Brush;
            var b1 = Channel1Brush is not null ? ControlRenderResources.FreezeBrush(Channel1Brush) : _themeCh1Brush;
            var b2 = Channel2Brush is not null ? ControlRenderResources.FreezeBrush(Channel2Brush) : _themeCh2Brush;
            var b3 = Channel3Brush is not null ? ControlRenderResources.FreezeBrush(Channel3Brush) : _themeCh3Brush;

            _channelSets[0] = BuildChannelSet(b0, glow, coreWidth: 1.55);
            _channelSets[1] = BuildChannelSet(b1, glow, coreWidth: 1.45);
            _channelSets[2] = BuildChannelSet(b2, glow, coreWidth: 1.35);
            _channelSets[3] = BuildChannelSet(b3, glow, coreWidth: 1.35);

            _standbyBaselinePen = ControlRenderResources.CreateFrozenPen(b0, 1.15, lineCap: PenLineCap.Round, opacity: 0.55);
            _standbyGlowPen = ControlRenderResources.CreateFrozenPen(b0, glow ? 4.2 : 2.6, lineCap: PenLineCap.Round, opacity: glow ? 0.20 : 0.12);

            _penCacheDirty = false;
        }
    }

    private static ChannelRenderSet BuildChannelSet(Brush brush, bool glow, double coreWidth)
    {
        var haloBrush = ControlRenderResources.CreateFrozenBrushWithOpacity(brush, glow ? 0.36 : 0.22);
        var corePen = ControlRenderResources.CreateFrozenPen(
            brush,
            coreWidth,
            lineCap: PenLineCap.Round,
            lineJoin: PenLineJoin.Round,
            opacity: 0.92);
        var glowOuterPen = ControlRenderResources.CreateFrozenPen(
            brush,
            glow ? 4.8 : 3.0,
            lineCap: PenLineCap.Round,
            lineJoin: PenLineJoin.Round,
            opacity: glow ? 0.18 : 0.10);
        var glowInnerPen = ControlRenderResources.CreateFrozenPen(
            brush,
            2.6,
            lineCap: PenLineCap.Round,
            lineJoin: PenLineJoin.Round,
            opacity: 0.34);

        return new ChannelRenderSet(brush, haloBrush, corePen, glowOuterPen, glowInnerPen);
    }

    private void EnsureGridGeometry(double w, double h)
    {
        if (Math.Abs(_cachedW - w) < 0.01 &&
            Math.Abs(_cachedH - h) < 0.01 &&
            _gridGeom is not null &&
            _reticleGeom is not null &&
            _clipGeom is not null)
        {
            return;
        }

        _cachedW = w;
        _cachedH = h;

        var grid = new StreamGeometry();
        using (var ctx = grid.Open())
        {
            for (double x = 0; x <= w; x += 18.0)
            {
                ctx.BeginFigure(new Point(x, 0), isFilled: false, isClosed: false);
                ctx.LineTo(new Point(x, h), isStroked: true, isSmoothJoin: false);
            }
            for (double y = 0; y <= h; y += 18.0)
            {
                ctx.BeginFigure(new Point(0, y), isFilled: false, isClosed: false);
                ctx.LineTo(new Point(w, y), isStroked: true, isSmoothJoin: false);
            }
        }
        grid.Freeze();
        _gridGeom = grid;

        var cy = h * 0.5;
        var reticle = new StreamGeometry();
        using (var ctx = reticle.Open())
        {
            ctx.BeginFigure(new Point(0, cy), isFilled: false, isClosed: false);
            ctx.LineTo(new Point(w, cy), isStroked: true, isSmoothJoin: false);

            for (double x = 18.0; x < w - 4.0; x += 18.0)
            {
                ctx.BeginFigure(new Point(x, cy - 2.5), isFilled: false, isClosed: false);
                ctx.LineTo(new Point(x, cy + 2.5), isStroked: true, isSmoothJoin: false);
            }
        }
        reticle.Freeze();
        _reticleGeom = reticle;

        var clip = new RectangleGeometry(new Rect(0, 0, w, h));
        clip.Freeze();
        _clipGeom = clip;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 40 || h < 32) return;

        EnsureCaches();
        EnsureGridGeometry(w, h);

        if (_clipGeom is not null) dc.PushClip(_clipGeom);
        try
        {
            if (_gridGeom is not null) dc.DrawGeometry(null, _gridPen, _gridGeom);
            if (_reticleGeom is not null) dc.DrawGeometry(null, _centerAxisPen, _reticleGeom);

            const double padLeft = 4.0;
            const double padRight = 8.0;
            const double padTop = 6.0;
            const double padBottom = 6.0;
            var plotW = Math.Max(4.0, w - padLeft - padRight);
            var plotH = Math.Max(4.0, h - padTop - padBottom);
            var plotBottom = padTop + plotH;

            if (_count < 2)
            {
                // Crisp standby flat baseline (zero synthetic sine waves)
                var baseLeft = new Point(padLeft, plotBottom);
                var baseRight = new Point(padLeft + plotW, plotBottom);
                dc.DrawLine(_standbyGlowPen, baseLeft, baseRight);
                dc.DrawLine(_standbyBaselinePen, baseLeft, baseRight);

                var ch0 = _channelSets[0];
                dc.DrawEllipse(ch0.HaloBrush, null, baseRight, 3.8, 3.8);
                dc.DrawEllipse(ch0.CoreBrush, null, baseRight, 2.0, 2.0);
                return;
            }

            var glow = EnableNeonGlow;
            // Render Ch3 -> Ch2 -> Ch1 -> Ch0 so primary CPU/GPU traces stay on top
            DrawChannelTrace(dc, _ch3, _channelSets[3], padLeft, padTop, plotW, plotH, plotBottom, glow);
            DrawChannelTrace(dc, _ch2, _channelSets[2], padLeft, padTop, plotW, plotH, plotBottom, glow);
            DrawChannelTrace(dc, _ch1, _channelSets[1], padLeft, padTop, plotW, plotH, plotBottom, glow);
            DrawChannelTrace(dc, _ch0, _channelSets[0], padLeft, padTop, plotW, plotH, plotBottom, glow);
        }
        finally
        {
            if (_clipGeom is not null) dc.Pop();
        }
    }

    private void DrawChannelTrace(
        DrawingContext dc,
        double[] ringBuffer,
        ChannelRenderSet style,
        double plotLeft,
        double plotTop,
        double plotW,
        double plotH,
        double plotBottom,
        bool glow)
    {
        var n = _count;
        var oldest = (_head - n + DefaultCapacity) % DefaultCapacity;
        var invSpan = 1.0 / (n - 1);

        for (var i = 0; i < n; i++)
        {
            var val = ringBuffer[(oldest + i) % DefaultCapacity];
            var x = plotLeft + i * invSpan * plotW;
            var y = plotBottom - (val / 100.0) * plotH;
            _ptsScratch[i] = new Point(x, y);
        }

        var geom = BuildMonotoneBezierGeometry(n, plotTop, plotBottom);

        dc.DrawGeometry(null, style.GlowOuterPen, geom);
        if (glow)
        {
            dc.DrawGeometry(null, style.GlowInnerPen, geom);
        }
        dc.DrawGeometry(null, style.CorePen, geom);

        // Glowing leading-edge dot on newest sample
        var lead = _ptsScratch[n - 1];
        dc.DrawEllipse(style.HaloBrush, null, lead, glow ? 5.2 : 3.8, glow ? 5.2 : 3.8);
        dc.DrawEllipse(style.CoreBrush, null, lead, 2.4, 2.4);
        dc.DrawEllipse(_dotHighlightBrush, null, lead, 1.0, 1.0);
    }

    private StreamGeometry BuildMonotoneBezierGeometry(int n, double minY, double maxY)
    {
        for (var i = 0; i < n - 1; i++)
        {
            var dx = Math.Max(0.001, _ptsScratch[i + 1].X - _ptsScratch[i].X);
            _secantScratch[i] = (_ptsScratch[i + 1].Y - _ptsScratch[i].Y) / dx;
        }

        _slopeScratch[0] = _secantScratch[0];
        _slopeScratch[n - 1] = _secantScratch[n - 2];
        for (var i = 1; i < n - 1; i++)
        {
            var dPrev = _secantScratch[i - 1];
            var dNext = _secantScratch[i];
            _slopeScratch[i] = dPrev * dNext <= 0 ? 0.0 : (dPrev + dNext) * 0.5;
        }

        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(_ptsScratch[0], isFilled: false, isClosed: false);
            for (var i = 0; i < n - 1; i++)
            {
                var p0 = _ptsScratch[i];
                var p1 = _ptsScratch[i + 1];
                var dx = (p1.X - p0.X) / 3.0;
                var segMinY = Math.Max(minY, Math.Min(p0.Y, p1.Y));
                var segMaxY = Math.Min(maxY, Math.Max(p0.Y, p1.Y));
                var c1y = Math.Clamp(p0.Y + _slopeScratch[i] * dx, segMinY, segMaxY);
                var c2y = Math.Clamp(p1.Y - _slopeScratch[i + 1] * dx, segMinY, segMaxY);
                ctx.BezierTo(new Point(p0.X + dx, c1y), new Point(p1.X - dx, c2y), p1, isStroked: true, isSmoothJoin: true);
            }
        }
        geom.Freeze();
        return geom;
    }
}
