using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WinMon.UI.Services;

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
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnGlowChanged));

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;

    private Brush _accentLightBrush = Brushes.Cyan;
    private Brush _textBrush = Brushes.White;
    private Brush _mutedBrush = Brushes.Gray;
    private Brush _cardBrush = Brushes.Black;
    private RadialGradientBrush? _outerHaloBrush;
    private RadialGradientBrush? _innerHubGlowBrush;

    private Pen _outerDashPen = null!;
    private Pen _bracketPen = null!;
    private Pen _compassMajorPen = null!;
    private Pen _compassMinorPen = null!;
    private Pen _mainTrackPen = null!;
    private Pen _cpuMainPen = null!;
    private Pen _cpuMainGlowPen = null!;
    private Pen _thermalMainPen = null!;
    private Pen _thermalMainGlowPen = null!;
    private Pen _gpuMainPen = null!;
    private Pen _gpuMainGlowPen = null!;
    private Pen _memMainPen = null!;
    private Pen _memMainGlowPen = null!;
    private Pen _slitPen = null!;
    private Pen _innerTrackPen = null!;
    private Pen _innerEchoPen = null!;
    private Pen _innerEchoGlowPen = null!;
    private Pen _microMajorPen = null!;
    private Pen _microMinorPen = null!;
    private Pen _hubBorderPen = null!;

    private Typeface _valTypeface = ControlRenderResources.DefaultDisplayBold;
    private Typeface _subTypeface = ControlRenderResources.DefaultDisplaySemiBold;

    private double _cachedW = -1;
    private double _cachedH = -1;
    private StreamGeometry? _bracketArcsGeom;
    private StreamGeometry? _compassMajorGeom;
    private StreamGeometry? _compassMinorGeom;
    private StreamGeometry? _slitsGeom;
    private StreamGeometry? _microMajorGeom;
    private StreamGeometry? _microMinorGeom;

    public ConcentricCoreDial()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public double CpuValue { get => (double)GetValue(CpuValueProperty); set => SetValue(CpuValueProperty, value); }
    public double GpuValue { get => (double)GetValue(GpuValueProperty); set => SetValue(GpuValueProperty, value); }
    public double MemValue { get => (double)GetValue(MemValueProperty); set => SetValue(MemValueProperty, value); }
    public double ThermalValue { get => (double)GetValue(ThermalValueProperty); set => SetValue(ThermalValueProperty, value); }
    public double TotalLoadValue { get => (double)GetValue(TotalLoadValueProperty); set => SetValue(TotalLoadValueProperty, value); }
    public bool EnableNeonGlow { get => (bool)GetValue(EnableNeonGlowProperty); set => SetValue(EnableNeonGlowProperty, value); }

    private static void OnGlowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ConcentricCoreDial dial)
        {
            dial._themeCacheDirty = true;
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

        var voidBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep1", Brushes.Black);
        var trackBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep4", Brushes.DimGray);
        var accent = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent9", Brushes.Cyan);
        _accentLightBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent11", Brushes.Cyan);
        var secondary = ControlRenderResources.ResolveFrozenBrush(this, "BrushSecondary9", Brushes.MediumPurple);
        var success = ControlRenderResources.ResolveFrozenBrush(this, "BrushSuccess9", Brushes.LimeGreen);
        var warn = ControlRenderResources.ResolveFrozenBrush(this, "BrushWarning9", Brushes.Orange);
        _textBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep12", Brushes.White);
        _mutedBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep11", Brushes.Gray);
        var borderBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushCardBorder", Brushes.DimGray);
        _cardBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep2", Brushes.Black);

        var font = TryFindResource("ThemeHeroFont") as FontFamily;
        _valTypeface = ControlRenderResources.GetTypeface(font, FontWeights.Bold, preferDisplay: true);
        _subTypeface = ControlRenderResources.GetTypeface(font, FontWeights.SemiBold, preferDisplay: true);

        var glow = EnableNeonGlow;
        _outerHaloBrush = ControlRenderResources.CreateFrozenRadialGlow(accent, glow ? (byte)55 : (byte)28);
        _innerHubGlowBrush = ControlRenderResources.CreateFrozenRadialGlow(accent, glow ? (byte)48 : (byte)20);

        _outerDashPen = ControlRenderResources.CreateFrozenPen(borderBrush, 1.0, dashStyle: ControlRenderResources.Dash4_5, opacity: 0.50);
        _bracketPen = ControlRenderResources.CreateFrozenPen(accent, 1.5, opacity: 0.60);

        _compassMajorPen = ControlRenderResources.CreateFrozenPen(accent, 1.5, opacity: 0.85);
        _compassMinorPen = ControlRenderResources.CreateFrozenPen(borderBrush, 0.8, opacity: 0.35);

        _mainTrackPen = ControlRenderResources.CreateFrozenPen(trackBrush, 11.0, opacity: 0.45);
        _cpuMainPen = ControlRenderResources.CreateFrozenPen(accent, 11.0);
        _cpuMainGlowPen = ControlRenderResources.CreateFrozenPen(accent, 16.0, opacity: 0.24);
        _thermalMainPen = ControlRenderResources.CreateFrozenPen(warn, 11.0);
        _thermalMainGlowPen = ControlRenderResources.CreateFrozenPen(warn, 16.0, opacity: 0.24);
        _gpuMainPen = ControlRenderResources.CreateFrozenPen(secondary, 11.0);
        _gpuMainGlowPen = ControlRenderResources.CreateFrozenPen(secondary, 16.0, opacity: 0.24);
        _memMainPen = ControlRenderResources.CreateFrozenPen(success, 11.0);
        _memMainGlowPen = ControlRenderResources.CreateFrozenPen(success, 16.0, opacity: 0.24);
        _slitPen = ControlRenderResources.CreateFrozenPen(voidBrush, 1.5);

        _innerTrackPen = ControlRenderResources.CreateFrozenPen(trackBrush, 3.0, opacity: 0.40);
        _innerEchoPen = ControlRenderResources.CreateFrozenPen(accent, 3.0);
        _innerEchoGlowPen = ControlRenderResources.CreateFrozenPen(accent, 8.0, opacity: 0.24);

        _microMajorPen = ControlRenderResources.CreateFrozenPen(borderBrush, 1.0, opacity: 0.70);
        _microMinorPen = ControlRenderResources.CreateFrozenPen(borderBrush, 1.0, opacity: 0.25);

        _hubBorderPen = ControlRenderResources.CreateFrozenPen(borderBrush, 1.4);

        _themeCacheDirty = false;
    }

    private void EnsureStaticGeometries(double w, double h, Point center, double outerR, double mainArcR, double microR)
    {
        if (Math.Abs(_cachedW - w) < 0.01 &&
            Math.Abs(_cachedH - h) < 0.01 &&
            _bracketArcsGeom is not null)
        {
            return;
        }

        _cachedW = w;
        _cachedH = h;

        // Directional arc brackets
        var brackets = new StreamGeometry();
        using (var ctx = brackets.Open())
        {
            AppendArc(ctx, center, outerR + 1.5, -35.0, 70.0);
            AppendArc(ctx, center, outerR + 1.5, 145.0, 70.0);
        }
        brackets.Freeze();
        _bracketArcsGeom = brackets;

        // Layer 3: Outer 72-tick precision compass ring
        var tickOuter = outerR - 5.0;
        var compassMajor = new StreamGeometry();
        var compassMinor = new StreamGeometry();
        using (var majorCtx = compassMajor.Open())
        using (var minorCtx = compassMinor.Open())
        {
            for (var i = 0; i < 72; i++)
            {
                var isMajor = i % 6 == 0;
                var angle = (i * 5.0 - 90.0) * Math.PI / 180.0;
                var cos = Math.Cos(angle);
                var sin = Math.Sin(angle);
                var len = isMajor ? 7.5 : 3.8;
                var p0 = new Point(center.X + (tickOuter - len) * cos, center.Y + (tickOuter - len) * sin);
                var p1 = new Point(center.X + tickOuter * cos, center.Y + tickOuter * sin);
                var ctx = isMajor ? majorCtx : minorCtx;
                ctx.BeginFigure(p0, isFilled: false, isClosed: false);
                ctx.LineTo(p1, isStroked: true, isSmoothJoin: false);
            }
        }
        compassMajor.Freeze();
        compassMinor.Freeze();
        _compassMajorGeom = compassMajor;
        _compassMinorGeom = compassMinor;

        // Layer 4: Radial dark slits every 10 deg
        var slits = new StreamGeometry();
        using (var ctx = slits.Open())
        {
            for (var deg = 0; deg < 360; deg += 10)
            {
                var a = deg * Math.PI / 180.0;
                var cos = Math.Cos(a);
                var sin = Math.Sin(a);
                var p0 = new Point(center.X + (mainArcR - 6.0) * cos, center.Y + (mainArcR - 6.0) * sin);
                var p1 = new Point(center.X + (mainArcR + 6.0) * cos, center.Y + (mainArcR + 6.0) * sin);
                ctx.BeginFigure(p0, isFilled: false, isClosed: false);
                ctx.LineTo(p1, isStroked: true, isSmoothJoin: false);
            }
        }
        slits.Freeze();
        _slitsGeom = slits;

        // Layer 6: Inner 48-tick micro-bezel
        var microMajor = new StreamGeometry();
        var microMinor = new StreamGeometry();
        using (var majorCtx = microMajor.Open())
        using (var minorCtx = microMinor.Open())
        {
            for (var i = 0; i < 48; i++)
            {
                var angle = (i * 7.5 - 90.0) * Math.PI / 180.0;
                var cos = Math.Cos(angle);
                var sin = Math.Sin(angle);
                var p0 = new Point(center.X + (microR - 3.0) * cos, center.Y + (microR - 3.0) * sin);
                var p1 = new Point(center.X + microR * cos, center.Y + microR * sin);
                var ctx = i % 4 == 0 ? majorCtx : minorCtx;
                ctx.BeginFigure(p0, isFilled: false, isClosed: false);
                ctx.LineTo(p1, isStroked: true, isSmoothJoin: false);
            }
        }
        microMajor.Freeze();
        microMinor.Freeze();
        _microMajorGeom = microMajor;
        _microMinorGeom = microMinor;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        var size = Math.Min(w, h);
        if (size < 100) return;

        var center = new Point(w / 2.0, h / 2.0);
        var outerR = size / 2.0 - 6.0;
        var mainArcR = outerR - 21.0;
        var innerArcR = mainArcR - 11.5;
        var microR = innerArcR - 5.5;
        var hubR = Math.Max(28.0, microR - 6.0);

        EnsureThemeCache();
        EnsureStaticGeometries(w, h, center, outerR, mainArcR, microR);

        // Layer 1: Ambient radial halo behind reactor
        if (_outerHaloBrush is not null)
        {
            dc.DrawEllipse(_outerHaloBrush, null, center, outerR, outerR);
        }

        // Layer 2: Outer dashed orbital bezel + directional arc brackets
        dc.DrawEllipse(null, _outerDashPen, center, outerR - 1.0, outerR - 1.0);
        if (_bracketArcsGeom is not null)
        {
            dc.DrawGeometry(null, _bracketPen, _bracketArcsGeom);
        }

        // Layer 3: Outer 72-tick precision compass ring
        if (_compassMinorGeom is not null) dc.DrawGeometry(null, _compassMinorPen, _compassMinorGeom);
        if (_compassMajorGeom is not null) dc.DrawGeometry(null, _compassMajorPen, _compassMajorGeom);

        // Layer 4: Chunky segmented multi-arc power/load ring (11px thick)
        dc.DrawEllipse(null, _mainTrackPen, center, mainArcR, mainArcR);

        var glow = EnableNeonGlow;
        DrawSectorArc(dc, center, mainArcR, -210, 125 * Clamp01(CpuValue), _cpuMainPen, _cpuMainGlowPen, glow);
        DrawSectorArc(dc, center, mainArcR, -75, 110 * Clamp01(ThermalValue), _thermalMainPen, _thermalMainGlowPen, glow);
        DrawSectorArc(dc, center, mainArcR, 45, 95 * Clamp01(GpuValue), _gpuMainPen, _gpuMainGlowPen, glow);
        DrawSectorArc(dc, center, mainArcR, 150, 75 * Clamp01(MemValue), _memMainPen, _memMainGlowPen, glow);

        if (_slitsGeom is not null)
        {
            dc.DrawGeometry(null, _slitPen, _slitsGeom);
        }

        // Layer 5: Parallel inner luminous echo ring
        dc.DrawEllipse(null, _innerTrackPen, center, innerArcR, innerArcR);
        DrawSectorArc(dc, center, innerArcR, -90, 355 * Clamp01(TotalLoadValue), _innerEchoPen, _innerEchoGlowPen, glow);

        // Layer 6: Inner 48-tick micro-bezel
        if (_microMinorGeom is not null) dc.DrawGeometry(null, _microMinorPen, _microMinorGeom);
        if (_microMajorGeom is not null) dc.DrawGeometry(null, _microMajorPen, _microMajorGeom);

        // Layer 7: Metallic recessed core hub + centered typography
        dc.DrawEllipse(_cardBrush, _hubBorderPen, center, hubR, hubR);
        if (_innerHubGlowBrush is not null)
        {
            dc.DrawEllipse(_innerHubGlowBrush, null, center, hubR, hubR);
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var valSize = Math.Clamp(hubR * 0.62, 20.0, 38.0);
        var valFt = new FormattedText($"{TotalLoadValue:F0}%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _valTypeface, valSize, glow ? _accentLightBrush : _textBrush, dpi);

        var topSize = Math.Clamp(hubR * 0.16, 8.0, 10.5);
        var topFt = new FormattedText("SYSTEM LOAD", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _subTypeface, topSize, _mutedBrush, dpi);
        var botFt = new FormattedText("WORKLOAD", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _subTypeface, topSize, _mutedBrush, dpi);

        var totalH = topFt.Height + valFt.Height + botFt.Height - 8;
        var y0 = center.Y - totalH / 2.0;
        dc.DrawText(topFt, new Point(center.X - topFt.Width / 2.0, y0));
        dc.DrawText(valFt, new Point(center.X - valFt.Width / 2.0, y0 + topFt.Height - 4));
        dc.DrawText(botFt, new Point(center.X - botFt.Width / 2.0, y0 + topFt.Height + valFt.Height - 8));
    }

    private static double Clamp01(double v) => Math.Clamp(v, 5.0, 100.0) / 100.0;

    private static void DrawSectorArc(DrawingContext dc, Point center, double radius, double startDeg, double sweepDeg, Pen corePen, Pen glowPen, bool glow)
    {
        if (radius <= 6 || sweepDeg < 1.5) return;
        var geom = BuildFrozenArc(center, radius, startDeg, sweepDeg);
        if (glow)
        {
            dc.DrawGeometry(null, glowPen, geom);
        }
        dc.DrawGeometry(null, corePen, geom);
    }

    private static StreamGeometry BuildFrozenArc(Point center, double radius, double startDeg, double sweepDeg)
    {
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            AppendArc(ctx, center, radius, startDeg, sweepDeg);
        }
        geom.Freeze();
        return geom;
    }

    private static void AppendArc(StreamGeometryContext ctx, Point center, double radius, double startDeg, double sweepDeg)
    {
        var sRad = startDeg * Math.PI / 180.0;
        var eRad = (startDeg + sweepDeg) * Math.PI / 180.0;
        var p0 = new Point(center.X + radius * Math.Cos(sRad), center.Y + radius * Math.Sin(sRad));
        var p1 = new Point(center.X + radius * Math.Cos(eRad), center.Y + radius * Math.Sin(eRad));

        ctx.BeginFigure(p0, isFilled: false, isClosed: false);
        ctx.ArcTo(p1, new Size(radius, radius), 0.0, sweepDeg > 180.0, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
    }
}
