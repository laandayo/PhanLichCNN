using System.Windows;

namespace PhanLich.Themes;

public static class ThemeManager
{
    private static readonly Uri LightUri = new("pack://application:,,,/PhanLich;component/Themes/LightTheme.xaml", UriKind.Absolute);
    private static readonly Uri DarkUri = new("pack://application:,,,/PhanLich;component/Themes/DarkTheme.xaml", UriKind.Absolute);
    private static readonly Uri LightBrowseUri = new("pack://application:,,,/PhanLich;component/Themes/LightBrowseTheme.xaml", UriKind.Absolute);
    private static readonly Uri DarkBrowseUri = new("pack://application:,,,/PhanLich;component/Themes/DarkBrowseTheme.xaml", UriKind.Absolute);

    public static bool IsDark { get; private set; }
    public static bool IsBrowseOnly { get; private set; } = true;

    public static void ApplyTheme(bool dark, bool? browseOnly = null)
    {
        IsDark = dark;
        if (browseOnly.HasValue)
            IsBrowseOnly = browseOnly.Value;

        if (Application.Current?.Resources?.MergedDictionaries is not { } merged) return;

        var targetUri = (IsBrowseOnly, IsDark) switch
        {
            (true, true) => DarkBrowseUri,
            (true, false) => LightBrowseUri,
            (false, true) => DarkUri,
            _ => LightUri
        };

        var themeDict = new ResourceDictionary { Source = targetUri };
        if (merged.Count > 0)
            merged[0] = themeDict;
        else
            merged.Add(themeDict);
    }
}
