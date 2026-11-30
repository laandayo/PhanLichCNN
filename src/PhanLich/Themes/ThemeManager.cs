using System.Windows;

namespace PhanLich.Themes;

public static class ThemeManager
{
    private static readonly Uri LightUri = new("pack://application:,,,/PhanLich;component/Themes/LightTheme.xaml", UriKind.Absolute);
    private static readonly Uri DarkUri = new("pack://application:,,,/PhanLich;component/Themes/DarkTheme.xaml", UriKind.Absolute);

    public static bool IsDark { get; private set; }

    public static void ApplyTheme(bool dark)
    {
        IsDark = dark;
        if (Application.Current?.Resources?.MergedDictionaries is not { } merged) return;
        var themeDict = new ResourceDictionary { Source = dark ? DarkUri : LightUri };
        if (merged.Count > 0)
            merged[0] = themeDict;
        else
            merged.Add(themeDict);
    }
}
