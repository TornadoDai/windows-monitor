using System.Windows;
using System.Windows.Media;
using WinMon.UI.Services;

namespace WinMon.UI.Controls;

public sealed class MiniEqualizerBars : FrameworkElement
{
    private IReadOnlyList<double> _values = [35, 55, 42, 78, 60, 88, 52, 70];
    private bool _enableNeonGlow;

    private bool _isThemeSubscribed;
    private bool _themeCacheDirty = true;

    private Brush _trackBrush = Brushes.DimGray;
    private Brush _accentGlowBrush = Brushes.Cyan;
    private Brush _barFillBrush = Brushes.Cyan;

    public MiniEqualizerBars()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public IReadOnlyList<double> Values
    {
        get => _values;
        set { _values = value ?? []; InvalidateVisual(); }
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

        _trackBrush = ControlRenderResources.ResolveFrozenBrush(this, "BrushStep4", Brushes.DimGray);
        var accent = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent9", Brushes.Cyan);
        var accentTop = ControlRenderResources.ResolveFrozenBrush(this, "BrushAccent12", Brushes.White);

        _accentGlowBrush = ControlRenderResources.CreateFrozenBrushWithOpacity(accent, 0.25);
        _barFillBrush = accent is SolidColorBrush ab && accentTop is SolidColorBrush atb
            ? ControlRenderResources.CreateFrozenVerticalGradient(atb.Color, ab.Color)
            : accent;

        _themeCacheDirty = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        var count = _values.Count;
        if (w <= count * 4 || h <= 10 || count == 0) return;

        const double gap = 3.0;
        var barW = (w - gap * (count - 1)) / count;
        if (barW < 2.0) return;

        EnsureThemeCache();

        for (var i = 0; i < count; i++)
        {
            var x = i * (barW + gap);
            dc.DrawRoundedRectangle(_trackBrush, null, new Rect(x, 0, barW, h), 1.5, 1.5);

            var pct = Math.Clamp(_values[i], 6.0, 100.0) / 100.0;
            var bh = Math.Max(4.0, pct * h);
            var barRect = new Rect(x, h - bh, barW, bh);
            if (_enableNeonGlow)
            {
                dc.DrawRoundedRectangle(_accentGlowBrush, null, new Rect(x - 1, h - bh - 1, barW + 2, bh + 1), 2, 2);
            }
            dc.DrawRoundedRectangle(_barFillBrush, null, barRect, 1.5, 1.5);
        }
    }
}
