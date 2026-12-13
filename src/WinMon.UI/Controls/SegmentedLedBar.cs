using System.Windows;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class SegmentedLedBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(SegmentedLedBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(int), typeof(SegmentedLedBar),
        new FrameworkPropertyMetadata(10, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EnableNeonGlowProperty = DependencyProperty.Register(
        nameof(EnableNeonGlow), typeof(bool), typeof(SegmentedLedBar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;

    private Brush _inactiveBrush = Brushes.DimGray;
    private Brush _accentBrush = Brushes.DeepSkyBlue;
    private Brush _warnBrush = Brushes.Orange;
    private Brush _dangerBrush = Brushes.Red;

    public SegmentedLedBar()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int Segments
    {
        get => (int)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public bool EnableNeonGlow
    {
        get => (bool)GetValue(EnableNeonGlowProperty);
        set => SetValue(EnableNeonGlowProperty, value);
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

        _inactiveBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep5", Brushes.DimGray);
        _accentBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent9", Brushes.DeepSkyBlue);
        _warnBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushWarning9", Brushes.Orange);
        _dangerBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushDanger9", Brushes.Red);

        _themeCacheDirty = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var count = Math.Max(4, Segments);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= count * 2 || h <= 2) return;

        const double gap = 2.0;
        var segW = (w - gap * (count - 1)) / count;
        if (segW < 1.5) return;

        EnsureThemeCache();

        var pct = Math.Clamp(Value, 0.0, 100.0);
        var activeCount = pct > 0.5 ? Math.Max(1, (int)Math.Round(pct / 100.0 * count)) : 0;
        var radius = EnableNeonGlow ? 1.0 : 1.5;

        for (var i = 0; i < count; i++)
        {
            var x = i * (segW + gap);
            var rect = new Rect(x, 0, segW, h);
            if (i < activeCount)
            {
                var segRatio = (i + 1.0) / count;
                var segBrush = segRatio > 0.82 ? _dangerBrush : segRatio > 0.60 ? _warnBrush : _accentBrush;
                dc.DrawRoundedRectangle(segBrush, null, rect, radius, radius);
            }
            else
            {
                dc.DrawRoundedRectangle(_inactiveBrush, null, rect, radius, radius);
            }
        }
    }
}
