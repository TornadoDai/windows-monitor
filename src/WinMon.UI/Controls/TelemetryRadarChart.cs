using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class TelemetryRadarChart : FrameworkElement
{
    private IReadOnlyList<double> _values = [20, 15, 45, 30, 15, 25];
    private IReadOnlyList<string> _labels = ["CPU", "GPU", "MEM", "VRAM", "DISK", "NET"];
    private bool _enableNeonGlow;

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;

    private Brush _mutedBrush = Brushes.Gray;
    private Brush _strokeBrush = Brushes.Orange;
    private Brush _fillBrush = ControlRenderResources.FallbackThermalFill;
    private Pen _webOuterPen = null!;
    private Pen _webInnerPen = null!;
    private Pen _axisPen = null!;
    private Pen _glowPen = null!;
    private Pen _corePen = null!;
    private Typeface _labelTypeface = ControlRenderResources.DefaultTextSemiBold;

    private double _cachedW = -1;
    private double _cachedH = -1;
    private int _cachedAxisCount = -1;
    private StreamGeometry? _outerWebGeom;
    private StreamGeometry? _innerWebGeom;
    private StreamGeometry? _axesGeom;

    private Point[] _dataPointScratch = new Point[8];

    public TelemetryRadarChart()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public IReadOnlyList<double> Values
    {
        get => _values;
        set { _values = value ?? []; InvalidateVisual(); }
    }

    public IReadOnlyList<string> Labels
    {
        get => _labels;
        set { _labels = value ?? []; InvalidateVisual(); }
    }

    public bool EnableNeonGlow
    {
        get => _enableNeonGlow;
        set { _enableNeonGlow = value; InvalidateVisual(); }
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

        var gridBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep6", Brushes.DimGray);
        _mutedBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep11", Brushes.Gray);
        _strokeBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushWarning9", Brushes.Orange);
        _fillBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushThermalArea", ControlRenderResources.FallbackThermalFill);

        _webOuterPen = ControlRenderResources.CreateFrozenPen(gridBrush, 0.7, opacity: 0.75);
        _webInnerPen = ControlRenderResources.CreateFrozenPen(gridBrush, 0.7, opacity: 0.45);
        _axisPen = ControlRenderResources.CreateFrozenPen(gridBrush, 0.7, opacity: 0.50);
        _glowPen = ControlRenderResources.CreateFrozenPen(_strokeBrush, 4.5, lineJoin: PenLineJoin.Round, opacity: 0.28);
        _corePen = ControlRenderResources.CreateFrozenPen(_strokeBrush, 1.6, lineJoin: PenLineJoin.Round);

        var font = TryFindResource("ThemeHeroFont") as FontFamily;
        _labelTypeface = ControlRenderResources.GetTypeface(font, FontWeights.SemiBold, preferDisplay: false);

        _themeCacheDirty = false;
    }

    private void EnsureWebGeometry(double w, double h, int count, Point center, double radius)
    {
        if (Math.Abs(_cachedW - w) < 0.01 &&
            Math.Abs(_cachedH - h) < 0.01 &&
            _cachedAxisCount == count &&
            _outerWebGeom is not null)
        {
            return;
        }

        _cachedW = w;
        _cachedH = h;
        _cachedAxisCount = count;

        var innerWeb = new StreamGeometry();
        using (var ctx = innerWeb.Open())
        {
            for (var ring = 1; ring <= 3; ring++)
            {
                var r = radius * (ring / 4.0);
                for (var i = 0; i < count; i++)
                {
                    var pt = AxisPoint(center, r, i, count);
                    if (i == 0) ctx.BeginFigure(pt, isFilled: false, isClosed: true);
                    else ctx.LineTo(pt, isStroked: true, isSmoothJoin: false);
                }
            }
        }
        innerWeb.Freeze();
        _innerWebGeom = innerWeb;

        var outerWeb = new StreamGeometry();
        using (var ctx = outerWeb.Open())
        {
            for (var i = 0; i < count; i++)
            {
                var pt = AxisPoint(center, radius, i, count);
                if (i == 0) ctx.BeginFigure(pt, isFilled: false, isClosed: true);
                else ctx.LineTo(pt, isStroked: true, isSmoothJoin: false);
            }
        }
        outerWeb.Freeze();
        _outerWebGeom = outerWeb;

        var axes = new StreamGeometry();
        using (var ctx = axes.Open())
        {
            for (var i = 0; i < count; i++)
            {
                ctx.BeginFigure(center, isFilled: false, isClosed: false);
                ctx.LineTo(AxisPoint(center, radius, i, count), isStroked: true, isSmoothJoin: false);
            }
        }
        axes.Freeze();
        _axesGeom = axes;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        var count = _values.Count;
        if (w < 80 || h < 80 || count < 3) return;

        var center = new Point(w / 2.0, h / 2.0);
        var radius = Math.Min(w, h) / 2.0 - 26.0;
        if (radius <= 14) return;

        EnsureThemeCache();
        EnsureWebGeometry(w, h, count, center, radius);

        if (_innerWebGeom is not null) dc.DrawGeometry(null, _webInnerPen, _innerWebGeom);
        if (_outerWebGeom is not null) dc.DrawGeometry(null, _webOuterPen, _outerWebGeom);
        if (_axesGeom is not null) dc.DrawGeometry(null, _axisPen, _axesGeom);

        // Outer axis labels
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var labelCount = Math.Min(count, _labels.Count);
        for (var i = 0; i < labelCount; i++)
        {
            var labelPt = AxisPoint(center, radius + 13.0, i, count);
            var ft = new FormattedText(_labels[i], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _labelTypeface, 11.5, _mutedBrush, dpi);
            dc.DrawText(ft, new Point(labelPt.X - ft.Width / 2.0, labelPt.Y - ft.Height / 2.0));
        }

        // Data polygon
        if (_dataPointScratch.Length < count)
        {
            _dataPointScratch = new Point[count];
        }

        var dataGeom = new StreamGeometry();
        using (var ctx = dataGeom.Open())
        {
            for (var i = 0; i < count; i++)
            {
                var ratio = Math.Clamp(_values[i], 4.0, 100.0) / 100.0;
                var pt = AxisPoint(center, radius * ratio, i, count);
                _dataPointScratch[i] = pt;
                if (i == 0) ctx.BeginFigure(pt, isFilled: true, isClosed: true);
                else ctx.LineTo(pt, isStroked: true, isSmoothJoin: false);
            }
        }
        dataGeom.Freeze();

        dc.DrawGeometry(_fillBrush, null, dataGeom);

        if (_enableNeonGlow)
        {
            dc.DrawGeometry(null, _glowPen, dataGeom);
        }
        dc.DrawGeometry(null, _corePen, dataGeom);

        for (var i = 0; i < count; i++)
        {
            dc.DrawEllipse(_strokeBrush, null, _dataPointScratch[i], 2.5, 2.5);
        }
    }

    private static Point AxisPoint(Point center, double radius, int index, int total)
    {
        var angle = (index * (360.0 / total) - 90.0) * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
    }
}
