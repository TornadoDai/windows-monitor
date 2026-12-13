using System.Windows;
using WinMon.Contracts.Config;

namespace WinMon.UI.Services;

public static class ThemeManager
{
    private static readonly string[] SkinFiles =
    [
        "Themes/PrecisionDark.xaml",
        "Themes/CyberCockpit.xaml",
        "Themes/PrecisionLight.xaml"
    ];

    private static ResourceDictionary? _currentStringDict;

    public static SkinId CurrentSkin { get; private set; } = SkinId.PrecisionDark;

    public static event Action<SkinId>? SkinChanged;

    public static void ApplySkin(SkinId skin)
    {
        var uri = skin switch
        {
            SkinId.CyberCockpit => new Uri("Themes/CyberCockpit.xaml", UriKind.Relative),
            SkinId.PrecisionLight => new Uri("Themes/PrecisionLight.xaml", UriKind.Relative),
            _ => new Uri("Themes/PrecisionDark.xaml", UriKind.Relative)
        };

        var merged = Application.Current.Resources.MergedDictionaries;
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            var src = merged[i].Source?.OriginalString ?? string.Empty;
            if (SkinFiles.Any(f => src.EndsWith(f, StringComparison.OrdinalIgnoreCase)))
            {
                merged.RemoveAt(i);
            }
        }

        merged.Insert(0, new ResourceDictionary { Source = uri });
        CurrentSkin = skin;
        SkinChanged?.Invoke(skin);
    }

    public static void ApplyLanguage(string culture)
    {
        var uri = string.Equals(culture, "en-US", StringComparison.OrdinalIgnoreCase)
            ? new Uri("Resources/Strings.en-US.xaml", UriKind.Relative)
            : new Uri("Resources/Strings.zh-CN.xaml", UriKind.Relative);

        var merged = Application.Current.Resources.MergedDictionaries;
        if (_currentStringDict is not null)
        {
            merged.Remove(_currentStringDict);
        }
        else
        {
            for (var i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString ?? string.Empty;
                if (src.Contains("Resources/Strings.", StringComparison.OrdinalIgnoreCase))
                {
                    merged.RemoveAt(i);
                }
            }
        }

        var dict = new ResourceDictionary { Source = uri };
        merged.Add(dict);
        _currentStringDict = dict;
    }

    public static System.Windows.Media.Color GetThemeColor(string key)
    {
        if (Application.Current.Resources[key] is System.Windows.Media.Color c)
        {
            return c;
        }
        return System.Windows.Media.Colors.DeepSkyBlue;
    }
}
