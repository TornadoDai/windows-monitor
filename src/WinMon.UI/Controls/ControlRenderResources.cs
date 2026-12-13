using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;

namespace WinMon.UI.Controls;

internal static class ControlRenderResources
{
    private static readonly FontFamily DefaultDisplayFamily = new("Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI");
    private static readonly FontFamily DefaultTextFamily = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");

    public static readonly Typeface DefaultDisplayNormal = new(DefaultDisplayFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface DefaultDisplaySemiBold = new(DefaultDisplayFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public static readonly Typeface DefaultDisplayBold = new(DefaultDisplayFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public static readonly Typeface DefaultTextNormal = new(DefaultTextFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface DefaultTextSemiBold = new(DefaultTextFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly ConcurrentDictionary<(string Source, int Weight), Typeface> TypefaceCache = new();

    public static readonly DashStyle Dash3_4 = CreateFrozenDashStyle(3.0, 4.0);
    public static readonly DashStyle Dash2_5 = CreateFrozenDashStyle(2.0, 5.0);
    public static readonly DashStyle Dash4_3 = CreateFrozenDashStyle(4.0, 3.0);
    public static readonly DashStyle Dash3_3 = CreateFrozenDashStyle(3.0, 3.0);
    public static readonly DashStyle Dash4_5 = CreateFrozenDashStyle(4.0, 5.0);

    public static readonly Brush FallbackThermalFill = CreateFrozenSolidBrush(Color.FromArgb(64, 255, 140, 26));

    public static Typeface GetTypeface(FontFamily? family, FontWeight weight, bool preferDisplay = true)
    {
        if (family is null || string.IsNullOrWhiteSpace(family.Source))
        {
            if (weight == FontWeights.Bold) return DefaultDisplayBold;
            if (weight == FontWeights.SemiBold) return preferDisplay ? DefaultDisplaySemiBold : DefaultTextSemiBold;
            return preferDisplay ? DefaultDisplayNormal : DefaultTextNormal;
        }

        return TypefaceCache.GetOrAdd(
            (family.Source, weight.ToOpenTypeWeight()),
            _ => new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal));
    }

    public static Brush ResolveFrozenBrush(FrameworkElement element, string resourceKey, Brush fallback)
    {
        var raw = element.TryFindResource(resourceKey) as Brush ?? fallback;
        return FreezeBrush(raw);
    }

    public static Brush? ResolveOptionalFrozenBrush(FrameworkElement element, string resourceKey)
    {
        var raw = element.TryFindResource(resourceKey) as Brush;
        return raw is null ? null : FreezeBrush(raw);
    }

    public static Brush FreezeBrush(Brush brush)
    {
        if (brush.IsFrozen) return brush;
        if (brush.CanFreeze)
        {
            var clone = brush.Clone();
            clone.Freeze();
            return clone;
        }
        return brush;
    }

    public static SolidColorBrush CreateFrozenSolidBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static Brush CreateFrozenBrushWithOpacity(Brush source, double opacity)
    {
        var clamped = Math.Clamp(opacity, 0.0, 1.0);
        if (source is SolidColorBrush scb)
        {
            var c = scb.Color;
            var alpha = (byte)Math.Clamp(Math.Round(c.A * scb.Opacity * clamped), 0, 255);
            return CreateFrozenSolidBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        var clone = source.Clone();
        clone.Opacity = Math.Clamp(source.Opacity * clamped, 0.0, 1.0);
        if (clone.CanFreeze) clone.Freeze();
        return clone;
    }

    public static RadialGradientBrush? CreateFrozenRadialGlow(Brush source, byte centerAlpha)
    {
        if (source is not SolidColorBrush scb) return null;
        var c = scb.Color;
        var brush = new RadialGradientBrush(
            Color.FromArgb(centerAlpha, c.R, c.G, c.B),
            Color.FromArgb(0, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    public static LinearGradientBrush CreateFrozenVerticalGradient(Color top, Color bottom)
    {
        var brush = new LinearGradientBrush(top, bottom, 90.0);
        brush.Freeze();
        return brush;
    }

    public static Pen CreateFrozenPen(
        Brush brush,
        double thickness,
        DashStyle? dashStyle = null,
        PenLineCap lineCap = PenLineCap.Flat,
        PenLineJoin lineJoin = PenLineJoin.Miter,
        double opacity = 1.0)
    {
        var effectiveBrush = opacity < 0.999
            ? CreateFrozenBrushWithOpacity(brush, opacity)
            : FreezeBrush(brush);

        var pen = new Pen(effectiveBrush, thickness)
        {
            StartLineCap = lineCap,
            EndLineCap = lineCap,
            LineJoin = lineJoin
        };
        if (dashStyle is not null)
        {
            pen.DashStyle = dashStyle;
        }
        if (pen.CanFreeze) pen.Freeze();
        return pen;
    }

    public static DashStyle CreateFrozenDashStyle(params double[] dashes)
    {
        var ds = new DashStyle(dashes, 0.0);
        ds.Freeze();
        return ds;
    }

    public static T FreezeGeometry<T>(T geometry) where T : Geometry
    {
        if (!geometry.IsFrozen && geometry.CanFreeze)
        {
            geometry.Freeze();
        }
        return geometry;
    }
}
