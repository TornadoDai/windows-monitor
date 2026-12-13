using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class ChartSeries
{
    public required string Name { get; init; }
    public string Unit { get; init; } = "%";
    public required IReadOnlyList<double> Values { get; init; }
    public required Brush Stroke { get; init; }
    public required Brush Fill { get; init; }
    public bool IsVisible { get; init; } = true;
    public bool ShowPointDots { get; init; }
}

public sealed class SmoothAreaChart : FrameworkElement
{
    private const double MinEditableY = 20.0;
    private const double MaxEditableY = 100.0;
    private const double MinNodeSpacingX = 2.0;
    private const int MinEditableNodes = 2;
    private const int MaxEditableNodes = 8;
    private const double HandleHitRadius = 14.0;
    private static readonly double[] DefaultEditableTicks = [30.0, 50.0, 70.0, 90.0];

    public static readonly DependencyProperty IsEditableProperty = DependencyProperty.Register(
        nameof(IsEditable), typeof(bool), typeof(SmoothAreaChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnEditableStateChanged));

    public static readonly DependencyProperty EditablePointsProperty = DependencyProperty.Register(
        nameof(EditablePoints), typeof(IList<Point>), typeof(SmoothAreaChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnEditablePointsChanged));

    public static readonly DependencyProperty MinXProperty = DependencyProperty.Register(
        nameof(MinX), typeof(double), typeof(SmoothAreaChart),
        new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsRender, OnEditableRangeChanged));

    public static readonly DependencyProperty MaxXProperty = DependencyProperty.Register(
        nameof(MaxX), typeof(double), typeof(SmoothAreaChart),
        new FrameworkPropertyMetadata(95.0, FrameworkPropertyMetadataOptions.AffectsRender, OnEditableRangeChanged));

    public event Action<IReadOnlyList<Point>>? PointsEdited;
    public event Action<IReadOnlyList<Point>>? PointsPreviewChanged;

    private int? _hoverIndex;
    private IReadOnlyList<ChartSeries> _series = [];
    private double _minY;
    private double _maxY = 100;
    private bool _autoScaleY;
    private string _yAxisUnit = "%";
    private IReadOnlyList<string> _xAxisLabels = [];
    private double? _verticalMarkerRatio;
    private string? _verticalMarkerText;
    private bool _enableNeonGlow;
    private bool _showSquareGrid;
    private bool _compactMode;

    // Interactive fan-curve editor state
    private readonly List<Point> _workingPoints = [];
    private int _hoveredNodeIndex = -1;
    private int _dragIndex = -1;
    private bool _dragModified;
    private bool _suppressEditablePointsSync;

    // Frozen theme & pen caches
    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;

    private Brush _mutedBrush = Brushes.Gray;
    private Brush _textBrush = Brushes.White;
    private Brush _cardBrush = Brushes.Black;
    private Brush _warnBrush = Brushes.Gold;
    private Brush _accentBrush = Brushes.DeepSkyBlue;
    private Brush _accentAreaFill = Brushes.Transparent;
    private Brush _tooltipBgBrush = Brushes.Black;

    private Pen _dashedGridPen = null!;
    private Pen _baselinePen = null!;
    private Pen _squareGridPen = null!;
    private Pen _vertGridPen = null!;
    private Pen _markerPen = null!;
    private Pen _markerPillBorderPen = null!;
    private Pen _crosshairPen = null!;
    private Pen _tooltipBorderPen = null!;

    private Pen _editDragGuidePen = null!;
    private Pen _editPillBorderPen = null!;
    private Pen _editSafetyFloorPen = null!;
    private Pen _editExtensionPen = null!;

    private Typeface _normalTypeface = ControlRenderResources.DefaultTextNormal;
    private Typeface _boldTypeface = ControlRenderResources.DefaultTextSemiBold;

    private readonly Dictionary<Brush, SeriesRenderPens> _seriesPenCache = new(BrushReferenceComparer.Instance);
    private readonly Dictionary<Brush, Brush> _frozenFillCache = new(BrushReferenceComparer.Instance);
    private readonly double[] _editableTickScratch = new double[4];
    private Rect _cachedClipPlot;
    private RectangleGeometry? _cachedClipGeom;

    private sealed class BrushReferenceComparer : IEqualityComparer<Brush>
    {
        public static readonly BrushReferenceComparer Instance = new();
        public bool Equals(Brush? x, Brush? y) => ReferenceEquals(x, y);
        public int GetHashCode(Brush obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class SeriesRenderPens
    {
        public required Brush FrozenStroke { get; init; }
        public required Pen CorePen { get; init; }
        public required Pen GlowOuterPen { get; init; }
        public required Pen GlowInnerPen { get; init; }
        public required Pen PointDotPen { get; init; }
        public required Pen HoverDotPen { get; init; }
        public required Pen HandleHoverPen { get; init; }
        public required Brush EndHaloNormal { get; init; }
        public required Brush EndHaloGlow { get; init; }
        public required Brush HandleHaloNormal { get; init; }
        public required Brush HandleHaloHover { get; init; }
        public required Brush HandleHaloDrag { get; init; }
    }

    public SmoothAreaChart()
    {
        ClipToBounds = true;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public bool IsEditable
    {
        get => (bool)GetValue(IsEditableProperty);
        set => SetValue(IsEditableProperty, value);
    }

    public IList<Point>? EditablePoints
    {
        get => (IList<Point>?)GetValue(EditablePointsProperty);
        set => SetValue(EditablePointsProperty, value);
    }

    public double MinX
    {
        get => (double)GetValue(MinXProperty);
        set => SetValue(MinXProperty, value);
    }

    public double MaxX
    {
        get => (double)GetValue(MaxXProperty);
        set => SetValue(MaxXProperty, value);
    }

    public IReadOnlyList<ChartSeries> Series
    {
        get => _series;
        set { _series = value ?? []; InvalidateVisual(); }
    }

    public double MinY
    {
        get => _minY;
        set { _minY = value; InvalidateVisual(); }
    }

    public double MaxY
    {
        get => _maxY;
        set { _maxY = value; InvalidateVisual(); }
    }

    public bool AutoScaleY
    {
        get => _autoScaleY;
        set { _autoScaleY = value; InvalidateVisual(); }
    }

    public string YAxisUnit
    {
        get => _yAxisUnit;
        set { _yAxisUnit = value ?? string.Empty; InvalidateVisual(); }
    }

    public IReadOnlyList<string> XAxisLabels
    {
        get => _xAxisLabels;
        set { _xAxisLabels = value ?? []; InvalidateVisual(); }
    }

    public double? VerticalMarkerRatio
    {
        get => _verticalMarkerRatio;
        set { _verticalMarkerRatio = value; InvalidateVisual(); }
    }

    public string? VerticalMarkerText
    {
        get => _verticalMarkerText;
        set { _verticalMarkerText = value; InvalidateVisual(); }
    }

    public bool EnableNeonGlow
    {
        get => _enableNeonGlow;
        set { _enableNeonGlow = value; InvalidateVisual(); }
    }

    public bool ShowSquareGrid
    {
        get => _showSquareGrid;
        set { _showSquareGrid = value; InvalidateVisual(); }
    }

    public bool CompactMode
    {
        get => _compactMode;
        set { _compactMode = value; InvalidateVisual(); }
    }

    private bool IsEditModeActive => IsEditable && _workingPoints.Count >= MinEditableNodes;

    private static void OnEditableStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SmoothAreaChart chart)
        {
            chart.EndActiveDrag(commit: false);
            chart._hoveredNodeIndex = -1;
            chart.Cursor = Cursors.Arrow;
            chart.SyncWorkingPointsFromProperty();
        }
    }

    private static void OnEditablePointsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SmoothAreaChart chart)
        {
            chart.SyncWorkingPointsFromProperty();
        }
    }

    private static void OnEditableRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SmoothAreaChart chart)
        {
            chart.SyncWorkingPointsFromProperty();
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
        SyncWorkingPointsFromProperty();
        InvalidateVisual();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_isThemeSubscribed)
        {
            ThemeManager.SkinChanged -= OnThemeSkinChanged;
            _isThemeSubscribed = false;
        }
        EndActiveDrag(commit: false);
    }

    private void OnThemeSkinChanged(WinMon.Contracts.Config.SkinId _)
    {
        if (Dispatcher.CheckAccess())
        {
            InvalidateThemeCache();
            InvalidateVisual();
        }
        else
        {
            Dispatcher.BeginInvoke(() =>
            {
                InvalidateThemeCache();
                InvalidateVisual();
            });
        }
    }

    private void InvalidateThemeCache()
    {
        _themeCacheDirty = true;
        _seriesPenCache.Clear();
        _frozenFillCache.Clear();
    }

    private void EnsureThemeCache()
    {
        if (!_themeCacheDirty) return;

        var gridBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep6", Brushes.DimGray);
        _mutedBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep11", Brushes.Gray);
        _textBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep12", Brushes.White);
        _cardBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep2", Brushes.Black);
        var cardBorder = ControlRenderResources.ResolveOptionalFrozenBrush(this, "BrushCardBorder") ?? gridBrush;
        _warnBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushWarning9", Brushes.Gold);
        _accentBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent9", Brushes.DeepSkyBlue);
        _accentAreaFill = ControlRenderResources.ResolveFrozenBrush(this, "BrushChartCpuArea", Brushes.Transparent);
        _tooltipBgBrush = ControlRenderResources.CreateFrozenBrushWithOpacity(_cardBrush, 0.95);

        var fontFamily = TryFindResource("ThemeHeroFont") as FontFamily;
        _normalTypeface = ControlRenderResources.GetTypeface(fontFamily, FontWeights.Normal, preferDisplay: false);
        _boldTypeface = ControlRenderResources.GetTypeface(fontFamily, FontWeights.SemiBold, preferDisplay: false);

        _dashedGridPen = ControlRenderResources.CreateFrozenPen(gridBrush, 0.5, ControlRenderResources.Dash3_4);
        _baselinePen = ControlRenderResources.CreateFrozenPen(gridBrush, 0.75);
        _squareGridPen = ControlRenderResources.CreateFrozenPen(gridBrush, 0.45, opacity: 0.28);
        _vertGridPen = ControlRenderResources.CreateFrozenPen(gridBrush, 0.5, ControlRenderResources.Dash2_5, opacity: 0.55);
        _markerPen = ControlRenderResources.CreateFrozenPen(_warnBrush, 1.2, ControlRenderResources.Dash4_3);
        _markerPillBorderPen = ControlRenderResources.CreateFrozenPen(_warnBrush, 0.8);
        _crosshairPen = ControlRenderResources.CreateFrozenPen(_mutedBrush, 0.8, ControlRenderResources.Dash3_3);
        _tooltipBorderPen = ControlRenderResources.CreateFrozenPen(cardBorder, 0.75);

        _editDragGuidePen = ControlRenderResources.CreateFrozenPen(_accentBrush, 0.9, ControlRenderResources.Dash3_3, opacity: 0.72);
        _editPillBorderPen = ControlRenderResources.CreateFrozenPen(_accentBrush, 1.0);
        _editSafetyFloorPen = ControlRenderResources.CreateFrozenPen(_mutedBrush, 0.6, ControlRenderResources.Dash2_5, opacity: 0.45);
        _editExtensionPen = ControlRenderResources.CreateFrozenPen(_accentBrush, 1.4, ControlRenderResources.Dash3_3, opacity: 0.52);

        _seriesPenCache.Clear();
        _frozenFillCache.Clear();
        _themeCacheDirty = false;
    }

    private Brush GetFrozenFill(Brush fill)
    {
        if (fill.IsFrozen) return fill;
        if (_frozenFillCache.TryGetValue(fill, out var cached)) return cached;
        if (_frozenFillCache.Count >= 32) _frozenFillCache.Clear();
        var frozen = ControlRenderResources.FreezeBrush(fill);
        _frozenFillCache[fill] = frozen;
        return frozen;
    }

    private SeriesRenderPens GetSeriesPens(Brush stroke)
    {
        if (_seriesPenCache.TryGetValue(stroke, out var cached))
        {
            return cached;
        }

        if (_seriesPenCache.Count >= 32)
        {
            _seriesPenCache.Clear();
        }

        var frozen = ControlRenderResources.FreezeBrush(stroke);
        var set = new SeriesRenderPens
        {
            FrozenStroke = frozen,
            CorePen = ControlRenderResources.CreateFrozenPen(frozen, 1.9, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round),
            GlowOuterPen = ControlRenderResources.CreateFrozenPen(frozen, 6.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round, opacity: 0.18),
            GlowInnerPen = ControlRenderResources.CreateFrozenPen(frozen, 3.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round, opacity: 0.42),
            PointDotPen = ControlRenderResources.CreateFrozenPen(frozen, 1.8),
            HoverDotPen = ControlRenderResources.CreateFrozenPen(frozen, 2.0),
            HandleHoverPen = ControlRenderResources.CreateFrozenPen(frozen, 2.4),
            EndHaloNormal = ControlRenderResources.CreateFrozenBrushWithOpacity(frozen, 0.25),
            EndHaloGlow = ControlRenderResources.CreateFrozenBrushWithOpacity(frozen, 0.42),
            HandleHaloNormal = ControlRenderResources.CreateFrozenBrushWithOpacity(frozen, 0.22),
            HandleHaloHover = ControlRenderResources.CreateFrozenBrushWithOpacity(frozen, 0.38),
            HandleHaloDrag = ControlRenderResources.CreateFrozenBrushWithOpacity(frozen, 0.54)
        };

        _seriesPenCache[stroke] = set;
        return set;
    }

    private RectangleGeometry GetClipGeometry(Rect plot)
    {
        if (_cachedClipGeom is not null &&
            Math.Abs(_cachedClipPlot.X - plot.X) < 0.01 &&
            Math.Abs(_cachedClipPlot.Y - plot.Y) < 0.01 &&
            Math.Abs(_cachedClipPlot.Width - plot.Width) < 0.01 &&
            Math.Abs(_cachedClipPlot.Height - plot.Height) < 0.01)
        {
            return _cachedClipGeom;
        }

        _cachedClipPlot = plot;
        var geom = new RectangleGeometry(new Rect(plot.Left - 8, plot.Top - 8, plot.Width + 16, plot.Height + 16));
        geom.Freeze();
        _cachedClipGeom = geom;
        return geom;
    }

    private void SyncWorkingPointsFromProperty()
    {
        if (_suppressEditablePointsSync || _dragIndex >= 0) return;

        _workingPoints.Clear();
        var src = EditablePoints;
        if (src is null || src.Count == 0) return;

        var minX = MinX;
        var maxX = Math.Max(minX + MinNodeSpacingX, MaxX);
        foreach (var p in src)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) continue;
            _workingPoints.Add(new Point(
                Math.Clamp(p.X, minX, maxX),
                Math.Clamp(p.Y, MinEditableY, MaxEditableY)));
        }

        _workingPoints.Sort(static (a, b) => a.X.CompareTo(b.X));
        if (_hoveredNodeIndex >= _workingPoints.Count)
        {
            _hoveredNodeIndex = -1;
        }
    }

    private void SyncEditablePointsFromWorking()
    {
        _suppressEditablePointsSync = true;
        try
        {
            var current = EditablePoints;
            if (current is not null && !current.IsReadOnly && current is not Array)
            {
                try
                {
                    current.Clear();
                    foreach (var pt in _workingPoints)
                    {
                        current.Add(pt);
                    }
                    return;
                }
                catch (NotSupportedException)
                {
                    // Fall through and replace with a mutable List<Point>
                }
            }

            SetCurrentValue(EditablePointsProperty, new List<Point>(_workingPoints));
        }
        finally
        {
            _suppressEditablePointsSync = false;
        }
    }

    private void EndActiveDrag(bool commit)
    {
        if (_dragIndex < 0) return;
        var modified = _dragModified;
        _dragIndex = -1;
        _dragModified = false;

        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        Cursor = _hoveredNodeIndex >= 0 ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();

        if (commit && modified)
        {
            SyncEditablePointsFromWorking();
            PointsEdited?.Invoke(_workingPoints.ToArray());
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEditModeActive) return;

        var plot = GetPlotRect();
        if (plot.Width <= 12 || plot.Height <= 12) return;

        var pos = e.GetPosition(this);
        var minX = MinX;
        var maxX = Math.Max(minX + MinNodeSpacingX, MaxX);
        var spanX = Math.Max(1.0, maxX - minX);

        if (e.ClickCount >= 2)
        {
            TryInsertNodeAt(pos, plot, minX, maxX, spanX);
            e.Handled = true;
            return;
        }

        var hitIdx = FindNearestNode(pos, plot, minX, spanX, HandleHitRadius);
        if (hitIdx >= 0)
        {
            _dragIndex = hitIdx;
            _hoveredNodeIndex = hitIdx;
            _dragModified = false;
            Cursor = Cursors.SizeAll;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragIndex >= 0)
        {
            EndActiveDrag(commit: true);
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragIndex >= 0)
        {
            EndActiveDrag(commit: true);
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (!IsEditModeActive || _workingPoints.Count <= MinEditableNodes) return;

        var plot = GetPlotRect();
        if (plot.Width <= 12 || plot.Height <= 12) return;

        var pos = e.GetPosition(this);
        var minX = MinX;
        var maxX = Math.Max(minX + MinNodeSpacingX, MaxX);
        var spanX = Math.Max(1.0, maxX - minX);

        var hitIdx = FindNearestNode(pos, plot, minX, spanX, HandleHitRadius);
        // Only delete interior handles so endpoints remain intact and >= 2 nodes remain
        if (hitIdx > 0 && hitIdx < _workingPoints.Count - 1)
        {
            _workingPoints.RemoveAt(hitIdx);
            _hoveredNodeIndex = -1;
            _dragIndex = -1;
            _dragModified = false;
            Cursor = Cursors.Arrow;
            SyncEditablePointsFromWorking();
            PointsEdited?.Invoke(_workingPoints.ToArray());
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        var plot = GetPlotRect();

        if (IsEditModeActive)
        {
            if (plot.Width <= 12 || plot.Height <= 12) return;
            var minX = MinX;
            var maxX = Math.Max(minX + MinNodeSpacingX, MaxX);
            var spanX = Math.Max(1.0, maxX - minX);

            if (_dragIndex >= 0 && _dragIndex < _workingPoints.Count)
            {
                var (rawX, rawY) = MapScreenToEditable(pos, plot, minX, spanX);
                var minAllowedX = _dragIndex > 0 ? _workingPoints[_dragIndex - 1].X + MinNodeSpacingX : minX;
                var maxAllowedX = _dragIndex < _workingPoints.Count - 1 ? _workingPoints[_dragIndex + 1].X - MinNodeSpacingX : maxX;

                var clampedX = minAllowedX <= maxAllowedX
                    ? Math.Clamp(Math.Round(rawX), minAllowedX, maxAllowedX)
                    : _workingPoints[_dragIndex].X;
                var clampedY = Math.Clamp(Math.Round(rawY), MinEditableY, MaxEditableY);

                var updated = new Point(clampedX, clampedY);
                if (updated != _workingPoints[_dragIndex])
                {
                    _workingPoints[_dragIndex] = updated;
                    _dragModified = true;
                    SyncEditablePointsFromWorking();
                    PointsPreviewChanged?.Invoke(_workingPoints.ToArray());
                    InvalidateVisual();
                }
                return;
            }

            var nearest = FindNearestNode(pos, plot, minX, spanX, HandleHitRadius);
            if (nearest != _hoveredNodeIndex)
            {
                _hoveredNodeIndex = nearest;
                Cursor = _hoveredNodeIndex >= 0 ? Cursors.Hand : Cursors.Arrow;
                InvalidateVisual();
            }
            return;
        }

        // Standard read-only chart hover crosshair
        var maxCount = _series.Where(s => s.IsVisible).Select(s => s.Values.Count).DefaultIfEmpty(0).Max();
        if (maxCount < 2 || plot.Width <= 4 || pos.X < plot.Left || pos.X > plot.Right || pos.Y < plot.Top || pos.Y > plot.Bottom)
        {
            if (_hoverIndex is not null)
            {
                _hoverIndex = null;
                InvalidateVisual();
            }
            return;
        }

        var ratio = Math.Clamp((pos.X - plot.Left) / plot.Width, 0, 1);
        var idx = (int)Math.Round(ratio * (maxCount - 1));
        if (_hoverIndex != idx)
        {
            _hoverIndex = idx;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragIndex < 0 && _hoveredNodeIndex >= 0)
        {
            _hoveredNodeIndex = -1;
            Cursor = Cursors.Arrow;
            InvalidateVisual();
        }
        if (_hoverIndex is not null)
        {
            _hoverIndex = null;
            InvalidateVisual();
        }
    }

    private void TryInsertNodeAt(Point pos, Rect plot, double minX, double maxX, double spanX)
    {
        if (_workingPoints.Count >= MaxEditableNodes) return;
        if (pos.X < plot.Left - 4 || pos.X > plot.Right + 4 || pos.Y < plot.Top - 4 || pos.Y > plot.Bottom + 4) return;

        var (rawX, rawY) = MapScreenToEditable(pos, plot, minX, spanX);
        var targetX = Math.Clamp(Math.Round(rawX), minX, maxX);
        var targetY = Math.Clamp(Math.Round(rawY), MinEditableY, MaxEditableY);

        var insertIdx = 0;
        while (insertIdx < _workingPoints.Count && _workingPoints[insertIdx].X <= targetX)
        {
            insertIdx++;
        }

        var slotMin = insertIdx > 0 ? _workingPoints[insertIdx - 1].X + MinNodeSpacingX : minX;
        var slotMax = insertIdx < _workingPoints.Count ? _workingPoints[insertIdx].X - MinNodeSpacingX : maxX;
        if (slotMin > slotMax) return;

        targetX = Math.Clamp(targetX, slotMin, slotMax);
        _workingPoints.Insert(insertIdx, new Point(targetX, targetY));
        _hoveredNodeIndex = insertIdx;
        _dragIndex = -1;
        _dragModified = false;
        Cursor = Cursors.Hand;

        SyncEditablePointsFromWorking();
        PointsEdited?.Invoke(_workingPoints.ToArray());
        InvalidateVisual();
    }

    private int FindNearestNode(Point mousePos, Rect plot, double minX, double spanX, double hitRadius)
    {
        var bestIdx = -1;
        var bestDistSq = hitRadius * hitRadius;
        for (var i = 0; i < _workingPoints.Count; i++)
        {
            var sp = MapEditableToScreen(_workingPoints[i], plot, minX, spanX);
            var dx = mousePos.X - sp.X;
            var dy = mousePos.Y - sp.Y;
            var distSq = dx * dx + dy * dy;
            if (distSq <= bestDistSq)
            {
                bestDistSq = distSq;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private Rect GetPlotRect()
    {
        var leftMargin = _compactMode ? 34.0 : 46.0;
        var rightMargin = _compactMode ? 8.0 : 14.0;
        var topMargin = _compactMode ? 8.0 : 12.0;
        var hasXAxis = IsEditModeActive || _xAxisLabels.Count >= 2;
        var bottomMargin = _compactMode ? (hasXAxis ? 18.0 : 6.0) : 24.0;
        var w = Math.Max(0, ActualWidth - leftMargin - rightMargin);
        var h = Math.Max(0, ActualHeight - topMargin - bottomMargin);
        return new Rect(leftMargin, topMargin, w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (IsEditable && _workingPoints.Count == 0 && EditablePoints is { Count: >= MinEditableNodes })
        {
            SyncWorkingPointsFromProperty();
        }

        var plot = GetPlotRect();
        if (plot.Width <= 12 || plot.Height <= 12) return;

        // Transparent hit-test backdrop so mouse events fire anywhere on chart
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        EnsureThemeCache();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (IsEditModeActive)
        {
            RenderEditableCurve(dc, plot, dpi);
            return;
        }

        RenderReadOnlySeries(dc, plot, dpi);
    }

    private void RenderEditableCurve(DrawingContext dc, Rect plot, double dpi)
    {
        var minX = MinX;
        var maxX = Math.Max(minX + MinNodeSpacingX, MaxX);
        var spanX = Math.Max(1.0, maxX - minX);

        if (_showSquareGrid)
        {
            DrawSquareGrid(dc, plot);
        }

        // Horizontal percentage gridlines: 0% baseline + 25% / 50% / 75% / 100%
        for (var step = 0; step <= 4; step++)
        {
            var pct = step * 25.0;
            var y = MapEditableYToScreen(pct, plot);
            dc.DrawLine(step == 0 ? _baselinePen : _dashedGridPen, new Point(plot.Left, y), new Point(plot.Right, y));

            if (step > 0)
            {
                var ft = MakeText($"{pct:F0}%", _normalTypeface, 12, _mutedBrush, dpi);
                var ly = step == 4 ? y - 2 : y - ft.Height / 2.0;
                dc.DrawText(ft, new Point(Math.Max(0, plot.Left - ft.Width - 8), ly));
            }
        }

        // Subtle 20% minimum fan-duty safety floor guide
        var floorY = MapEditableYToScreen(MinEditableY, plot);
        dc.DrawLine(_editSafetyFloorPen, new Point(plot.Left, floorY), new Point(plot.Right, floorY));

        // Vertical temperature gridlines: 30° 50° 70° 90° (or clean 4-tick fallback for custom ranges)
        double[] ticks;
        if (minX <= 30.0 && maxX >= 90.0 && spanX <= 105.0)
        {
            ticks = DefaultEditableTicks;
        }
        else
        {
            _editableTickScratch[0] = Math.Round(minX + spanX * 0.15);
            _editableTickScratch[1] = Math.Round(minX + spanX * 0.40);
            _editableTickScratch[2] = Math.Round(minX + spanX * 0.65);
            _editableTickScratch[3] = Math.Round(minX + spanX * 0.90);
            ticks = _editableTickScratch;
        }

        for (var i = 0; i < ticks.Length; i++)
        {
            var t = ticks[i];
            if (t < minX || t > maxX) continue;
            var x = plot.Left + ((t - minX) / spanX) * plot.Width;
            dc.DrawLine(_vertGridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));

            var ft = MakeText($"{t:F0}°", _normalTypeface, 12, _mutedBrush, dpi);
            var tx = Math.Clamp(x - ft.Width / 2.0, 0, Math.Max(0, ActualWidth - ft.Width));
            dc.DrawText(ft, new Point(tx, plot.Bottom + 5));
        }

        // Resolve stroke & fill from primary series if supplied, else theme accent
        var strokeBrush = _series.Count > 0 ? _series[0].Stroke : _accentBrush;
        var fillBrush = _series.Count > 0 ? GetFrozenFill(_series[0].Fill) : _accentAreaFill;
        var pens = GetSeriesPens(strokeBrush);

        var count = _workingPoints.Count;
        var screenPts = new List<Point>(count);
        for (var i = 0; i < count; i++)
        {
            screenPts.Add(MapEditableToScreen(_workingPoints[i], plot, minX, spanX));
        }

        dc.PushClip(GetClipGeometry(plot));
        try
        {
            // Flat clamp extension regions before first node and after last node
            var firstPt = screenPts[0];
            var lastPt = screenPts[^1];
            if (firstPt.X > plot.Left + 1.0)
            {
                var leftFill = BuildFlatExtensionFill(plot.Left, firstPt.X, firstPt.Y, plot.Bottom);
                dc.DrawGeometry(fillBrush, null, leftFill);
                dc.DrawLine(_editExtensionPen, new Point(plot.Left, firstPt.Y), firstPt);
            }
            if (lastPt.X < plot.Right - 1.0)
            {
                var rightFill = BuildFlatExtensionFill(lastPt.X, plot.Right, lastPt.Y, plot.Bottom);
                dc.DrawGeometry(fillBrush, null, rightFill);
                dc.DrawLine(_editExtensionPen, lastPt, new Point(plot.Right, lastPt.Y));
            }

            // Smooth monotone cubic Bezier curve + gradient fill connecting all (X, Y) nodes
            BuildSmoothGeometries(screenPts, plot.Bottom, out var lineGeom, out var areaGeom);
            dc.DrawGeometry(fillBrush, null, areaGeom);

            if (_enableNeonGlow)
            {
                dc.DrawGeometry(null, pens.GlowOuterPen, lineGeom);
                dc.DrawGeometry(null, pens.GlowInnerPen, lineGeom);
            }
            dc.DrawGeometry(null, pens.CorePen, lineGeom);
        }
        finally
        {
            dc.Pop();
        }

        // Optional live vertical reference marker (e.g. current CPU temp)
        DrawVerticalMarker(dc, plot, dpi);

        // Precision alignment guides while dragging a control node
        if (_dragIndex >= 0 && _dragIndex < screenPts.Count)
        {
            var dp = screenPts[_dragIndex];
            dc.DrawLine(_editDragGuidePen, new Point(dp.X, plot.Top), new Point(dp.X, plot.Bottom));
            dc.DrawLine(_editDragGuidePen, new Point(plot.Left, dp.Y), new Point(plot.Right, dp.Y));
        }

        // Interactive circular control handles
        for (var i = 0; i < screenPts.Count; i++)
        {
            var sp = screenPts[i];
            var isDragged = i == _dragIndex;
            var isHovered = i == _hoveredNodeIndex;

            if (isDragged)
            {
                dc.DrawEllipse(pens.HandleHaloDrag, null, sp, 13.5, 13.5);
                dc.DrawEllipse(pens.FrozenStroke, _editPillBorderPen, sp, 6.2, 6.2);
                dc.DrawEllipse(_textBrush, null, sp, 2.3, 2.3);
            }
            else if (isHovered)
            {
                dc.DrawEllipse(pens.HandleHaloHover, null, sp, 11.0, 11.0);
                dc.DrawEllipse(_cardBrush, pens.HandleHoverPen, sp, 5.8, 5.8);
                dc.DrawEllipse(pens.FrozenStroke, null, sp, 2.1, 2.1);
            }
            else
            {
                dc.DrawEllipse(pens.HandleHaloNormal, null, sp, _enableNeonGlow ? 8.5 : 6.8, _enableNeonGlow ? 8.5 : 6.8);
                dc.DrawEllipse(_cardBrush, pens.HoverDotPen, sp, 4.6, 4.6);
                dc.DrawEllipse(pens.FrozenStroke, null, sp, 1.5, 1.5);
            }
        }

        // Crisp floating readout pill next to hovered/dragged node
        var activeIdx = _dragIndex >= 0 ? _dragIndex : _hoveredNodeIndex;
        if (activeIdx >= 0 && activeIdx < _workingPoints.Count)
        {
            var dataPt = _workingPoints[activeIdx];
            var anchor = screenPts[activeIdx];
            var readout = $"{dataPt.X:F0}°C  {dataPt.Y:F0}%";
            var ft = MakeText(readout, _boldTypeface, 12, _textBrush, dpi);
            var pillW = ft.Width + 14.0;
            var pillH = ft.Height + 6.0;

            var pillX = Math.Clamp(anchor.X - pillW / 2.0, plot.Left + 2.0, Math.Max(plot.Left + 2.0, plot.Right - pillW - 2.0));
            var pillY = anchor.Y - pillH - 12.0;
            if (pillY < plot.Top + 2.0)
            {
                pillY = Math.Min(plot.Bottom - pillH - 2.0, anchor.Y + 14.0);
            }

            var radius = _enableNeonGlow ? 3.0 : 6.0;
            var pillRect = new Rect(pillX, pillY, pillW, pillH);
            dc.DrawRoundedRectangle(_tooltipBgBrush, _editPillBorderPen, pillRect, radius, radius);
            dc.DrawText(ft, new Point(pillRect.Left + 7.0, pillRect.Top + 3.0));
        }
    }

    private void RenderReadOnlySeries(DrawingContext dc, Rect plot, double dpi)
    {
        ComputeRange(out var minY, out var maxY);
        var spanY = Math.Max(0.001, maxY - minY);

        if (_showSquareGrid)
        {
            DrawSquareGrid(dc, plot);
        }

        for (var step = 0; step <= 4; step++)
        {
            var ratio = step / 4.0;
            var y = plot.Bottom - ratio * plot.Height;
            dc.DrawLine(step == 0 ? _baselinePen : _dashedGridPen, new Point(plot.Left, y), new Point(plot.Right, y));

            if (step is 0 or 2 or 4)
            {
                var val = minY + ratio * spanY;
                var label = FormatYLabel(val);
                var ft = MakeText(label, _normalTypeface, 12, _mutedBrush, dpi);
                var ly = step == 4 ? y - 2 : step == 0 ? y - ft.Height + 2 : y - ft.Height / 2.0;
                dc.DrawText(ft, new Point(Math.Max(0, plot.Left - ft.Width - 8), ly));
            }
        }

        // X-axis vertical guide ticks & labels
        if (_xAxisLabels.Count >= 2)
        {
            for (var i = 0; i < _xAxisLabels.Count; i++)
            {
                var xr = i / (double)(_xAxisLabels.Count - 1);
                var x = plot.Left + xr * plot.Width;
                if (i > 0 && i < _xAxisLabels.Count - 1)
                {
                    dc.DrawLine(_vertGridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
                }

                var ft = MakeText(_xAxisLabels[i], _normalTypeface, 12, _mutedBrush, dpi);
                var tx = i == 0 ? x : i == _xAxisLabels.Count - 1 ? x - ft.Width : x - ft.Width / 2.0;
                dc.DrawText(ft, new Point(Math.Clamp(tx, 0, Math.Max(0, ActualWidth - ft.Width)), plot.Bottom + 5));
            }
        }

        // Plot each visible series with monotone smooth cubic Bezier curves
        var visibleSeries = _series.Where(s => s.IsVisible && s.Values.Count >= 2).ToList();
        var mappedSeries = new List<(ChartSeries Series, SeriesRenderPens Pens, List<Point> Points)>(visibleSeries.Count);

        dc.PushClip(GetClipGeometry(plot));
        try
        {
            foreach (var series in visibleSeries)
            {
                var pens = GetSeriesPens(series.Stroke);
                var pts = MapPoints(series.Values, plot, minY, maxY);
                mappedSeries.Add((series, pens, pts));

                BuildSmoothGeometries(pts, plot.Bottom, out var lineGeom, out var areaGeom);
                dc.DrawGeometry(GetFrozenFill(series.Fill), null, areaGeom);

                if (_enableNeonGlow)
                {
                    dc.DrawGeometry(null, pens.GlowOuterPen, lineGeom);
                    dc.DrawGeometry(null, pens.GlowInnerPen, lineGeom);
                }

                dc.DrawGeometry(null, pens.CorePen, lineGeom);

                if (series.ShowPointDots)
                {
                    foreach (var pt in pts)
                    {
                        dc.DrawEllipse(_cardBrush, pens.PointDotPen, pt, 3.6, 3.6);
                    }
                }
                else if (pts.Count > 0)
                {
                    var last = pts[^1];
                    dc.DrawEllipse(_enableNeonGlow ? pens.EndHaloGlow : pens.EndHaloNormal, null, last, 6.5, 6.5);
                    dc.DrawEllipse(pens.FrozenStroke, null, last, 3.2, 3.2);
                    dc.DrawEllipse(_textBrush, null, last, 1.3, 1.3);
                }
            }
        }
        finally
        {
            dc.Pop();
        }

        DrawVerticalMarker(dc, plot, dpi);

        // Interactive hover crosshair & tooltip readout
        if (_hoverIndex is int hi && mappedSeries.Count > 0)
        {
            var firstPts = mappedSeries[0].Points;
            if (hi >= 0 && hi < firstPts.Count)
            {
                var hx = firstPts[hi].X;
                dc.DrawLine(_crosshairPen, new Point(hx, plot.Top), new Point(hx, plot.Bottom));

                foreach (var (_, pens, pts) in mappedSeries)
                {
                    if (hi < pts.Count)
                    {
                        dc.DrawEllipse(_cardBrush, pens.HoverDotPen, pts[hi], 4.2, 4.2);
                    }
                }

                DrawTooltip(dc, plot, hx, hi, mappedSeries, dpi);
            }
        }
    }

    private void DrawSquareGrid(DrawingContext dc, Rect plot)
    {
        for (var x = plot.Left + 20; x < plot.Right; x += 20)
        {
            dc.DrawLine(_squareGridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        for (var y = plot.Top + 20; y < plot.Bottom; y += 20)
        {
            dc.DrawLine(_squareGridPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }
    }

    private void DrawVerticalMarker(DrawingContext dc, Rect plot, double dpi)
    {
        if (_verticalMarkerRatio is not double mr) return;

        var mx = plot.Left + Math.Clamp(mr, 0, 1) * plot.Width;
        dc.DrawLine(_markerPen, new Point(mx, plot.Top), new Point(mx, plot.Bottom));

        if (!string.IsNullOrWhiteSpace(_verticalMarkerText))
        {
            var ft = MakeText(_verticalMarkerText, _boldTypeface, 12, _warnBrush, dpi);
            var bx = Math.Clamp(mx - ft.Width / 2.0 - 6, plot.Left, Math.Max(plot.Left, plot.Right - ft.Width - 12));
            var pill = new Rect(bx, plot.Top + 2, ft.Width + 12, ft.Height + 4);
            dc.DrawRoundedRectangle(_cardBrush, _markerPillBorderPen, pill, 4, 4);
            dc.DrawText(ft, new Point(pill.Left + 6, pill.Top + 2));
        }
    }

    private void DrawTooltip(
        DrawingContext dc,
        Rect plot,
        double hx,
        int index,
        List<(ChartSeries Series, SeriesRenderPens Pens, List<Point> Points)> mappedSeries,
        double dpi)
    {
        var lines = new List<(Brush Dot, FormattedText NameFt, FormattedText ValFt)>(mappedSeries.Count);
        double maxNameW = 0;
        double maxValW = 0;

        foreach (var (s, pens, _) in mappedSeries)
        {
            if (index >= s.Values.Count) continue;
            var nameFt = MakeText(s.Name, _normalTypeface, 12, _textBrush, dpi);
            var valText = $"{s.Values[index]:F1}{s.Unit}";
            var valFt = MakeText(valText, _boldTypeface, 12, _textBrush, dpi);
            maxNameW = Math.Max(maxNameW, nameFt.Width);
            maxValW = Math.Max(maxValW, valFt.Width);
            lines.Add((pens.FrozenStroke, nameFt, valFt));
        }
        if (lines.Count == 0) return;

        const double padX = 10;
        const double padY = 7;
        const double rowH = 18;
        var boxW = padX * 2 + 12 + maxNameW + 14 + maxValW;
        var boxH = padY * 2 + lines.Count * rowH;

        var preferRight = hx + 12 + boxW <= plot.Right;
        var boxX = preferRight ? hx + 12 : Math.Max(plot.Left + 4, hx - boxW - 12);
        var boxY = plot.Top + 8;

        var radius = _enableNeonGlow ? 2.0 : 8.0;
        dc.DrawRoundedRectangle(_tooltipBgBrush, _tooltipBorderPen, new Rect(boxX, boxY, boxW, boxH), radius, radius);

        for (var i = 0; i < lines.Count; i++)
        {
            var y = boxY + padY + i * rowH;
            dc.DrawEllipse(lines[i].Dot, null, new Point(boxX + padX + 3, y + rowH / 2.0), 3.2, 3.2);
            dc.DrawText(lines[i].NameFt, new Point(boxX + padX + 12, y + 1));
            dc.DrawText(lines[i].ValFt, new Point(boxX + boxW - padX - lines[i].ValFt.Width, y + 1));
        }
    }

    private void ComputeRange(out double minY, out double maxY)
    {
        if (!_autoScaleY)
        {
            minY = _minY;
            maxY = _maxY;
            return;
        }

        var all = _series.Where(s => s.IsVisible).SelectMany(s => s.Values).ToList();
        if (all.Count == 0)
        {
            minY = _minY;
            maxY = _maxY;
            return;
        }

        var rawMin = all.Min();
        var rawMax = all.Max();
        var pad = Math.Max(1.0, (rawMax - rawMin) * 0.14);
        minY = rawMin >= 0 ? Math.Max(0, rawMin - pad) : rawMin - pad;
        maxY = rawMax + pad;
        if (maxY <= minY) maxY = minY + 1;
    }

    private string FormatYLabel(double value)
    {
        if (Math.Abs(value) >= 100 || Math.Abs(value - Math.Round(value)) < 0.05)
            return $"{value:F0}{_yAxisUnit}";
        return $"{value:F1}{_yAxisUnit}";
    }

    private static FormattedText MakeText(string text, Typeface typeface, double size, Brush brush, double dpi) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush, dpi);

    private static double MapEditableYToScreen(double dutyPct, Rect plot)
    {
        var yNorm = Math.Clamp(dutyPct / 100.0, 0.0, 1.0);
        return plot.Bottom - yNorm * Math.Max(1.0, plot.Height - 4.0) - 2.0;
    }

    private static Point MapEditableToScreen(Point dataPt, Rect plot, double minX, double spanX)
    {
        var xNorm = Math.Clamp((dataPt.X - minX) / spanX, 0.0, 1.0);
        var sx = plot.Left + xNorm * plot.Width;
        var sy = MapEditableYToScreen(dataPt.Y, plot);
        return new Point(sx, sy);
    }

    private static (double TempC, double DutyPct) MapScreenToEditable(Point screenPt, Rect plot, double minX, double spanX)
    {
        var xNorm = plot.Width > 0.001 ? (screenPt.X - plot.Left) / plot.Width : 0.0;
        var usableH = Math.Max(1.0, plot.Height - 4.0);
        var yNorm = (plot.Bottom - 2.0 - screenPt.Y) / usableH;
        return (minX + xNorm * spanX, yNorm * 100.0);
    }

    private static List<Point> MapPoints(IReadOnlyList<double> values, Rect plot, double minY, double maxY)
    {
        var pts = new List<Point>(values.Count);
        var span = Math.Max(0.001, maxY - minY);
        for (var i = 0; i < values.Count; i++)
        {
            var x = values.Count > 1 ? plot.Left + (i / (double)(values.Count - 1)) * plot.Width : plot.Left + plot.Width / 2.0;
            var norm = Math.Clamp((values[i] - minY) / span, 0, 1);
            var y = plot.Bottom - norm * (plot.Height - 4) - 2;
            pts.Add(new Point(x, y));
        }
        return pts;
    }

    private static StreamGeometry BuildFlatExtensionFill(double xStart, double xEnd, double yTop, double baselineY)
    {
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(xStart, baselineY), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(xStart, yTop), isStroked: false, isSmoothJoin: false);
            ctx.LineTo(new Point(xEnd, yTop), isStroked: false, isSmoothJoin: false);
            ctx.LineTo(new Point(xEnd, baselineY), isStroked: false, isSmoothJoin: false);
        }
        geom.Freeze();
        return geom;
    }

    private static void BuildSmoothGeometries(
        IReadOnlyList<Point> pts,
        double baselineY,
        out StreamGeometry lineGeom,
        out StreamGeometry areaGeom)
    {
        var n = pts.Count;
        var slopes = new double[n];
        if (n >= 2)
        {
            var d = new double[n - 1];
            for (var i = 0; i < n - 1; i++)
            {
                var dx = Math.Max(0.001, pts[i + 1].X - pts[i].X);
                d[i] = (pts[i + 1].Y - pts[i].Y) / dx;
            }
            slopes[0] = d[0];
            slopes[n - 1] = d[n - 2];
            for (var i = 1; i < n - 1; i++)
            {
                slopes[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) * 0.5;
            }
        }

        lineGeom = new StreamGeometry();
        areaGeom = new StreamGeometry();
        using (var lineCtx = lineGeom.Open())
        using (var areaCtx = areaGeom.Open())
        {
            lineCtx.BeginFigure(pts[0], isFilled: false, isClosed: false);
            areaCtx.BeginFigure(new Point(pts[0].X, baselineY), isFilled: true, isClosed: true);
            areaCtx.LineTo(pts[0], isStroked: false, isSmoothJoin: false);

            for (var i = 0; i < n - 1; i++)
            {
                var p0 = pts[i];
                var p1 = pts[i + 1];
                var dx = (p1.X - p0.X) / 3.0;
                var segMinY = Math.Min(p0.Y, p1.Y);
                var segMaxY = Math.Min(baselineY, Math.Max(p0.Y, p1.Y));
                var c1y = Math.Clamp(p0.Y + slopes[i] * dx, segMinY, segMaxY);
                var c2y = Math.Clamp(p1.Y - slopes[i + 1] * dx, segMinY, segMaxY);
                var c1 = new Point(p0.X + dx, c1y);
                var c2 = new Point(p1.X - dx, c2y);

                lineCtx.BezierTo(c1, c2, p1, isStroked: true, isSmoothJoin: true);
                areaCtx.BezierTo(c1, c2, p1, isStroked: false, isSmoothJoin: false);
            }

            areaCtx.LineTo(new Point(pts[^1].X, baselineY), isStroked: false, isSmoothJoin: false);
        }

        lineGeom.Freeze();
        areaGeom.Freeze();
    }
}
