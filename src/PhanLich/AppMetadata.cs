using System.Reflection;

namespace PhanLich;

/// <summary>
/// Reads centralized application metadata injected at compile-time from root app-metadata.props.
/// </summary>
public static class AppMetadata
{
    private static readonly Dictionary<string, string> MetadataMap = LoadMetadataMap();

    public static string AppName => Get("AppName", "Phần Mềm Support GPLX");
    public static string ShortCode => Get("AppShortCode", "GPLX");
    public static string AuthorLabel => Get("AppAuthorLabel", "Made by PT Khánh Lân");
    public static string WindowTagline => Get("AppWindowTagline", string.Empty);
    public static string Description => Get("AppDescription", "Phần mềm Quản lý Khóa học, Phân lịch & Học viên GPLX");
    public static string Version => Get("AppVersion", FallbackAssemblyVersion());
    public static string Company => Get("AppCompany", "GPLX Tools");
    public static string GitHubOwner => Get("GitHubOwner", "laandayo");
    public static string GitHubRepo => Get("GitHubRepo", "PhanLichCNN");

    public static string VersionTag => $"v{Version}";
    public static string VersionLabel => $"Phiên bản {Version}";
    public static string GitHubRepoUrl => $"https://github.com/{GitHubOwner}/{GitHubRepo}";
    public static string GitHubReleasesPageUrl => $"https://github.com/{GitHubOwner}/{GitHubRepo}/releases";

    public static string MainWindowTitle => string.IsNullOrWhiteSpace(WindowTagline)
        ? $"{AppName} {VersionTag}"
        : $"{AppName} {VersionTag} — {WindowTagline}";

    public static string AboutHeader => $"{AppName} — Phiên bản {Version} (Windows x64 / .NET 8)";

    private static string Get(string key, string fallback) =>
        MetadataMap.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : fallback;

    private static Dictionary<string, string> LoadMetadataMap()
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var asm = typeof(AppMetadata).Assembly;
        foreach (var attr in asm.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (!string.IsNullOrWhiteSpace(attr.Key) && attr.Value is not null)
                dict[attr.Key] = attr.Value;
        }
        return dict;
    }

    private static string FallbackAssemblyVersion()
    {
        var info = typeof(AppMetadata).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIdx = info.IndexOf('+');
            return plusIdx > 0 ? info[..plusIdx] : info;
        }
        return typeof(AppMetadata).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }
}
