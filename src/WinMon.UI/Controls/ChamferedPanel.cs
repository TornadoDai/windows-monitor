using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class ChamferedPanel : Decorator
{
    public static readonly DependencyProperty IsChamferedProperty = DependencyProperty.Register(
        nameof(IsChamfered), typeof(bool), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryPropertyChanged));

    public static readonly DependencyProperty ChamferSizeProperty = DependencyProperty.Register(
        nameof(ChamferSize), typeof(double), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryPropertyChanged));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnAppearancePropertyChanged));

    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(
        nameof(BorderBrush), typeof(Brush), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnAppearancePropertyChanged));

    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(
        nameof(BorderThickness), typeof(double), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender, OnAppearancePropertyChanged));

    public static readonly DependencyProperty TopAccentBrushProperty = DependencyProperty.Register(
        nameof(TopAccentBrush), typeof(Brush), typeof(ChamferedPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnAppearancePropertyChanged));

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;

    private Brush _fillBrush = Brushes.Black;
    private Pen _roundedBorderPen = null!;
    private Pen? _roundedSheenPen;
    private Pen _chamferOuterPen = null!;
    private Pen? _chamferInnerPen;
    private Pen? _chamferSheenPen;
    private Pen _cornerTickPen = null!;

    private double _cachedW = -1;
    private double _cachedH = -1;
    private double _cachedChamfer = -1;
    private StreamGeometry? _outerGeom;
    private StreamGeometry? _innerGeom;
    private StreamGeometry? _cornerTicksGeom;

    public ChamferedPanel()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public bool IsChamfered { get => (bool)GetValue(IsChamferedProperty); set => SetValue(IsChamferedProperty, value); }
    public double ChamferSize { get => (double)GetValue(ChamferSizeProperty); set => SetValue(ChamferSizeProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? BorderBrush { get => (Brush?)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public double BorderThickness { get => (double)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public Brush? TopAccentBrush { get => (Brush?)GetValue(TopAccentBrushProperty); set => SetValue(TopAccentBrushProperty, value); }

    private static void OnAppearancePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ChamferedPanel panel)
        {
            panel._themeCacheDirty = true;
        }
    }

    private static void OnGeometryPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ChamferedPanel panel)
        {
            panel._cachedW = -1;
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

        _fillBrush = Fill is not null
            ? ControlRenderResources.FreezeBrush(Fill)
            : ControlRenderResources.ResolveFrozenBrush(this, "BrushCardBg", Brushes.Black);

        var border = BorderBrush is not null
            ? ControlRenderResources.FreezeBrush(BorderBrush)
            : ControlRenderResources.ResolveFrozenBrush(this, "BrushCardBorder", Brushes.Gray);

        var innerBorder = ControlRenderResources.ResolveOptionalFrozenBrush(this, "BrushCardInnerBorder");

        var sheen = TopAccentBrush is not null
            ? ControlRenderResources.FreezeBrush(TopAccentBrush)
            : ControlRenderResources.ResolveOptionalFrozenBrush(this, "BrushCardTopSheen");

        var cyberCorner = ControlRenderResources.ResolveOptionalFrozenBrush(this, "BrushCyberCorner") ?? border;

        _roundedBorderPen = ControlRenderResources.CreateFrozenPen(border, 0.5);
        _roundedSheenPen = sheen is not null ? ControlRenderResources.CreateFrozenPen(sheen, 1.0) : null;
        _chamferOuterPen = ControlRenderResources.CreateFrozenPen(border, Math.Max(0.2, BorderThickness));
        _chamferInnerPen = innerBorder is not null ? ControlRenderResources.CreateFrozenPen(innerBorder, 0.6) : null;
        _chamferSheenPen = sheen is not null ? ControlRenderResources.CreateFrozenPen(sheen, 1.4) : null;
        _cornerTickPen = ControlRenderResources.CreateFrozenPen(
            cyberCorner,
            1.8,
            lineCap: PenLineCap.Square,
            lineJoin: PenLineJoin.Miter);

        _themeCacheDirty = false;
    }

    private void EnsureChamferGeometry(double w, double h, double c)
    {
        if (Math.Abs(_cachedW - w) < 0.01 &&
            Math.Abs(_cachedH - h) < 0.01 &&
            Math.Abs(_cachedChamfer - c) < 0.01 &&
            _outerGeom is not null)
        {
            return;
        }

        _cachedW = w;
        _cachedH = h;
        _cachedChamfer = c;

        _outerGeom = BuildChamferedGeom(0.5, 0.5, w - 1.0, h - 1.0, c);
        _innerGeom = w > 12 && h > 12
            ? BuildChamferedGeom(3.5, 3.5, w - 7.0, h - 7.0, Math.Max(4.0, c - 2.5))
            : null;

        var arm = Math.Min(12.0, Math.Max(4.0, Math.Min(w, h) * 0.14));
        var ticks = new StreamGeometry();
        using (var ctx = ticks.Open())
        {
            // Top-left stepped neon bevel
            ctx.BeginFigure(new Point(0.5, c + arm), isFilled: false, isClosed: false);
            ctx.LineTo(new Point(0.5, c), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(c, 0.5), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(c + arm, 0.5), isStroked: true, isSmoothJoin: false);

            // Top-right stepped neon bevel
            ctx.BeginFigure(new Point(w - c - arm, 0.5), isFilled: false, isClosed: false);
            ctx.LineTo(new Point(w - c, 0.5), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(w - 0.5, c), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(w - 0.5, c + arm), isStroked: true, isSmoothJoin: false);

            // Bottom-left stepped neon bevel
            ctx.BeginFigure(new Point(0.5, h - c - arm), isFilled: false, isClosed: false);
            ctx.LineTo(new Point(0.5, h - c), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(c, h - 0.5), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(c + arm, h - 0.5), isStroked: true, isSmoothJoin: false);

            // Bottom-right stepped neon bevel
            ctx.BeginFigure(new Point(w - c - arm, h - 0.5), isFilled: false, isClosed: false);
            ctx.LineTo(new Point(w - c, h - 0.5), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(w - 0.5, h - c), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(w - 0.5, h - c - arm), isStroked: true, isSmoothJoin: false);
        }
        ticks.Freeze();
        _cornerTicksGeom = ticks;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) return new Size(0, 0);
        Child.Measure(constraint);
        return Child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(0, 0, arrangeSize.Width, arrangeSize.Height));
        return arrangeSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 6 || h <= 6) return;

        EnsureThemeCache();

        if (!IsChamfered)
        {
            var r = Math.Min(CornerRadius, Math.Min(w, h) / 2.0);
            var rect = new Rect(0.25, 0.25, w - 0.5, h - 0.5);
            dc.DrawRoundedRectangle(_fillBrush, _roundedBorderPen, rect, r, r);
            if (_roundedSheenPen is not null && w > r * 2.0 + 2.0)
            {
                dc.DrawLine(_roundedSheenPen, new Point(r, 1), new Point(w - r, 1));
            }
            return;
        }

        var c = Math.Min(ChamferSize, Math.Min(w, h) * 0.20);
        EnsureChamferGeometry(w, h, c);

        if (_outerGeom is not null)
        {
            dc.DrawGeometry(_fillBrush, _chamferOuterPen, _outerGeom);
        }

        if (_chamferInnerPen is not null && _innerGeom is not null)
        {
            dc.DrawGeometry(null, _chamferInnerPen, _innerGeom);
        }

        if (_chamferSheenPen is not null && w > (c + 10.0) * 2.0)
        {
            dc.DrawLine(_chamferSheenPen, new Point(c + 10, 1.2), new Point(w - c - 10, 1.2));
        }

        if (_cornerTicksGeom is not null)
        {
            dc.DrawGeometry(null, _cornerTickPen, _cornerTicksGeom);
        }
    }

    private static StreamGeometry BuildChamferedGeom(double x, double y, double w, double h, double c)
    {
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(x + c, y), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(x + w - c, y), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(x + w, y + c), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(x + w, y + h - c), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(x + w - c, y + h), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(x + c, y + h), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(x, y + h - c), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(x, y + c), isStroked: true, isSmoothJoin: false);
        }
        geom.Freeze();
        return geom;
    }
}
