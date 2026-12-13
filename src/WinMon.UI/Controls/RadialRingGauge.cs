using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class RadialRingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingThicknessProperty = DependencyProperty.Register(
        nameof(RingThickness), typeof(double), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(7.5, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualStyleChanged));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender, OnPenCacheChanged));

    public static readonly DependencyProperty ArcBrushProperty = DependencyProperty.Register(
        nameof(ArcBrush), typeof(Brush), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender, OnPenCacheChanged));

    public static readonly DependencyProperty EnableNeonGlowProperty = DependencyProperty.Register(
        nameof(EnableNeonGlow), typeof(bool), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnPenCacheChanged));

    public static readonly DependencyProperty ShowTicksProperty = DependencyProperty.Register(
        nameof(ShowTicks), typeof(bool), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualStyleChanged));

    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(
        nameof(CenterText), typeof(string), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterSubTextProperty = DependencyProperty.Register(
        nameof(CenterSubText), typeof(string), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterTextBrushProperty = DependencyProperty.Register(
        nameof(CenterTextBrush), typeof(Brush), typeof(RadialRingGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnPenCacheChanged));

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;
    private bool _penCacheDirty = true;

    private Brush _cardDarkBrush = Brushes.Black;
    private Brush _defaultTextBrush = Brushes.White;
    private Brush _mutedBrush = Brushes.Gray;
    private Typeface _mainTypeface = ControlRenderResources.DefaultDisplayBold;
    private Typeface _subTypeface = ControlRenderResources.DefaultDisplaySemiBold;

    private Brush _frozenArcBrush = Brushes.DeepSkyBlue;
    private Brush? _frozenCenterTextBrush;
    private RadialGradientBrush? _bloomBrush;
    private Pen _majorTickPen = null!;
    private Pen _minorTickPen = null!;
    private Pen _trackRingPen = null!;
    private Pen _echoTrackPen = null!;
    private Pen _arcCorePen = null!;
    private Pen _arcGlowPen = null!;
    private Pen _fullRingCorePen = null!;
    private Pen _fullRingGlowPen = null!;
    private Pen _echoArcPen = null!;
    private Pen _echoFullPen = null!;

    private double _cachedW = -1;
    private double _cachedH = -1;
    private double _cachedThickness = -1;
    private StreamGeometry? _majorTicksGeom;
    private StreamGeometry? _minorTicksGeom;

    public RadialRingGauge()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public double RingThickness { get => (double)GetValue(RingThicknessProperty); set => SetValue(RingThicknessProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush ArcBrush { get => (Brush)GetValue(ArcBrushProperty); set => SetValue(ArcBrushProperty, value); }
    public bool EnableNeonGlow { get => (bool)GetValue(EnableNeonGlowProperty); set => SetValue(EnableNeonGlowProperty, value); }
    public bool ShowTicks { get => (bool)GetValue(ShowTicksProperty); set => SetValue(ShowTicksProperty, value); }
    public string CenterText { get => (string)GetValue(CenterTextProperty); set => SetValue(CenterTextProperty, value); }
    public string CenterSubText { get => (string)GetValue(CenterSubTextProperty); set => SetValue(CenterSubTextProperty, value); }
    public Brush? CenterTextBrush { get => (Brush?)GetValue(CenterTextBrushProperty); set => SetValue(CenterTextBrushProperty, value); }

    private static void OnPenCacheChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RadialRingGauge gauge)
        {
            gauge._penCacheDirty = true;
        }
    }

    private static void OnVisualStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RadialRingGauge gauge)
        {
            gauge._penCacheDirty = true;
            gauge._cachedW = -1;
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
            _cardDarkBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep2", Brushes.Black);
            _defaultTextBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep12", Brushes.White);
            _mutedBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep11", Brushes.Gray);

            var font = TryFindResource("ThemeHeroFont") as FontFamily;
            _mainTypeface = ControlRenderResources.GetTypeface(font, FontWeights.Bold, preferDisplay: true);
            _subTypeface = ControlRenderResources.GetTypeface(font, FontWeights.SemiBold, preferDisplay: true);

            _themeCacheDirty = false;
            _penCacheDirty = true;
        }

        if (_penCacheDirty)
        {
            var thickness = Math.Max(1.0, RingThickness);
            var trackBrush = ControlRenderResources.FreezeBrush(TrackBrush ?? Brushes.DimGray);
            _frozenArcBrush = ControlRenderResources.FreezeBrush(ArcBrush ?? Brushes.DeepSkyBlue);
            _frozenCenterTextBrush = CenterTextBrush is not null
                ? ControlRenderResources.FreezeBrush(CenterTextBrush)
                : null;

            _bloomBrush = ControlRenderResources.CreateFrozenRadialGlow(
                _frozenArcBrush,
                EnableNeonGlow ? (byte)56 : (byte)32);

            _majorTickPen = ControlRenderResources.CreateFrozenPen(trackBrush, 1.0, opacity: 0.72);
            _minorTickPen = ControlRenderResources.CreateFrozenPen(trackBrush, 1.0, opacity: 0.30);
            _trackRingPen = ControlRenderResources.CreateFrozenPen(trackBrush, thickness);
            _echoTrackPen = ControlRenderResources.CreateFrozenPen(trackBrush, 1.8, opacity: 0.28);

            _arcCorePen = ControlRenderResources.CreateFrozenPen(_frozenArcBrush, thickness, lineCap: PenLineCap.Round);
            _arcGlowPen = ControlRenderResources.CreateFrozenPen(_frozenArcBrush, thickness + 5.5, lineCap: PenLineCap.Round, opacity: 0.26);
            _fullRingCorePen = ControlRenderResources.CreateFrozenPen(_frozenArcBrush, thickness);
            _fullRingGlowPen = ControlRenderResources.CreateFrozenPen(_frozenArcBrush, thickness + 5.5, opacity: 0.26);
            _echoArcPen = ControlRenderResources.CreateFrozenPen(_frozenArcBrush, 2.0, lineCap: PenLineCap.Round, opacity: 0.85);
            _echoFullPen = ControlRenderResources.CreateFrozenPen(_frozenArcBrush, 2.0, opacity: 0.75);

            _penCacheDirty = false;
        }
    }

    private void EnsureTickGeometry(double w, double h, Point center, double radius, double thickness)
    {
        if (Math.Abs(_cachedW - w) < 0.01 &&
            Math.Abs(_cachedH - h) < 0.01 &&
            Math.Abs(_cachedThickness - thickness) < 0.01 &&
            _majorTicksGeom is not null &&
            _minorTicksGeom is not null)
        {
            return;
        }

        _cachedW = w;
        _cachedH = h;
        _cachedThickness = thickness;

        var tickInnerR = radius + thickness / 2.0 + 1.5;
        var tickOuterR = tickInnerR + 2.8;
        const int tickCount = 36;

        var major = new StreamGeometry();
        var minor = new StreamGeometry();
        using (var majorCtx = major.Open())
        using (var minorCtx = minor.Open())
        {
            for (var i = 0; i < tickCount; i++)
            {
                var angle = (i * (360.0 / tickCount) - 90.0) * Math.PI / 180.0;
                var cos = Math.Cos(angle);
                var sin = Math.Sin(angle);
                var isMajor = i % 3 == 0;
                var boost = isMajor ? 1.4 : 0.0;
                var p1 = new Point(center.X + tickInnerR * cos, center.Y + tickInnerR * sin);
                var p2 = new Point(center.X + (tickOuterR + boost) * cos, center.Y + (tickOuterR + boost) * sin);

                var ctx = isMajor ? majorCtx : minorCtx;
                ctx.BeginFigure(p1, isFilled: false, isClosed: false);
                ctx.LineTo(p2, isStroked: true, isSmoothJoin: false);
            }
        }

        major.Freeze();
        minor.Freeze();
        _majorTicksGeom = major;
        _minorTicksGeom = minor;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        var size = Math.Min(w, h);
        var thickness = Math.Max(1.0, RingThickness);
        if (size <= thickness * 2.0) return;

        var center = new Point(w / 2.0, h / 2.0);
        var showTicks = ShowTicks;
        var tickInset = showTicks ? 5.0 : 1.0;
        var radius = (size - thickness) / 2.0 - tickInset;
        if (radius <= 4) return;

        EnsureCaches();

        var max = MaxValue > 0 ? MaxValue : 100.0;
        var pct = Math.Clamp(Value / max * 100.0, 0.0, 100.0);

        // Recessed inner dial backdrop + subtle tinted radial ambient bloom
        if (showTicks)
        {
            var innerDiscR = Math.Max(4, radius - thickness / 2.0 - 2.0);
            dc.DrawEllipse(_cardDarkBrush, null, center, innerDiscR, innerDiscR);

            if (_bloomBrush is not null)
            {
                dc.DrawEllipse(_bloomBrush, null, center, innerDiscR, innerDiscR);
            }

            // Outer calibrated 36-tick ring
            EnsureTickGeometry(w, h, center, radius, thickness);
            if (_minorTicksGeom is not null) dc.DrawGeometry(null, _minorTickPen, _minorTicksGeom);
            if (_majorTicksGeom is not null) dc.DrawGeometry(null, _majorTickPen, _majorTicksGeom);
        }

        // Main outer track ring
        dc.DrawEllipse(null, _trackRingPen, center, radius, radius);

        var echoGap = size < 64.0 ? 3.2 : 4.5;
        var echoRadius = Math.Max(3.0, radius - thickness / 2.0 - echoGap);
        if (showTicks && echoRadius > 10)
        {
            dc.DrawEllipse(null, _echoTrackPen, center, echoRadius, echoRadius);
        }

        if (pct >= 0.3)
        {
            if (pct >= 99.7)
            {
                if (EnableNeonGlow)
                {
                    dc.DrawEllipse(null, _fullRingGlowPen, center, radius, radius);
                }
                dc.DrawEllipse(null, _fullRingCorePen, center, radius, radius);

                if (showTicks && echoRadius > 10)
                {
                    dc.DrawEllipse(null, _echoFullPen, center, echoRadius, echoRadius);
                }
            }
            else
            {
                const double startDeg = -90.0;
                var sweepDeg = pct * 3.6;
                var geom = BuildFrozenArcGeometry(center, radius, startDeg, sweepDeg);

                if (EnableNeonGlow)
                {
                    dc.DrawGeometry(null, _arcGlowPen, geom);
                }

                dc.DrawGeometry(null, _arcCorePen, geom);

                // Parallel luminous inner echo arc (double-ring effect)
                if (showTicks && echoRadius > 10)
                {
                    var echoGeom = BuildFrozenArcGeometry(center, echoRadius, startDeg, sweepDeg);
                    dc.DrawGeometry(null, _echoArcPen, echoGeom);
                }
            }
        }

        // Centered telemetry readout inside ring (auto-fitted to inner ring chord width)
        if (!string.IsNullOrEmpty(CenterText))
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var valBrush = _frozenCenterTextBrush ?? (showTicks ? _frozenArcBrush : _defaultTextBrush);
            var innerRadius = (showTicks && echoRadius > 10.0)
                ? Math.Max(4.0, echoRadius - 2.2)
                : Math.Max(4.0, radius - thickness / 2.0 - 2.0);
            var maxTextWidth = Math.Max(10.0, innerRadius * 1.72);

            var mainFontSize = Math.Clamp(size * 0.215, 11.5, 25.0);
            var mainFt = new FormattedText(CenterText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _mainTypeface, mainFontSize, valBrush, dpi);
            if (mainFt.Width > maxTextWidth && mainFt.Width > 0.1)
            {
                var fittedMainSize = Math.Max(7.0, mainFontSize * (maxTextWidth / mainFt.Width));
                mainFt = new FormattedText(CenterText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _mainTypeface, fittedMainSize, valBrush, dpi);
            }

            if (!string.IsNullOrEmpty(CenterSubText))
            {
                var subFontSize = Math.Clamp(size * 0.095, 8.5, 11.0);
                var subFt = new FormattedText(CenterSubText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _subTypeface, subFontSize, _mutedBrush, dpi);
                if (subFt.Width > maxTextWidth && subFt.Width > 0.1)
                {
                    var fittedSubSize = Math.Max(7.0, subFontSize * (maxTextWidth / subFt.Width));
                    subFt = new FormattedText(CenterSubText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _subTypeface, fittedSubSize, _mutedBrush, dpi);
                }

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

    private static StreamGeometry BuildFrozenArcGeometry(Point center, double radius, double startDeg, double sweepDeg)
    {
        var startRad = startDeg * Math.PI / 180.0;
        var endRad = (startDeg + sweepDeg) * Math.PI / 180.0;

        var startPt = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
        var endPt = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(startPt, isFilled: false, isClosed: false);
            ctx.ArcTo(
                endPt,
                new Size(radius, radius),
                0.0,
                sweepDeg > 180.0,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
        }
        geom.Freeze();
        return geom;
    }
}
