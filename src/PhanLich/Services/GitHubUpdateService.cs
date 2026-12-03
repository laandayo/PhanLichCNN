using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhanLich.Services;

public enum UpdateAssetKind
{
    None,
    InstallerExe,
    PortableExe,
    ZipArchive
}

public sealed record GitHubReleaseAssetInfo(
    string Name,
    string DownloadUrl,
    long SizeBytes,
    UpdateAssetKind Kind)
{
    public string FormattedSize => SizeBytes >= 1024 * 1024
        ? $"{(SizeBytes / (1024.0 * 1024.0)):0.0} MB"
        : $"{Math.Max(1, SizeBytes / 1024)} KB";
}

public sealed record GitHubUpdateCheckResult(
    bool IsUpdateAvailable,
    bool HasAnyReleaseOnRepo,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseTitle,
    string ReleaseNotes,
    string ReleaseHtmlUrl,
    DateTimeOffset? PublishedAt,
    GitHubReleaseAssetInfo? PreferredAsset,
    string StatusSummary);

public sealed record UpdateDownloadProgress(
    long BytesReceived,
    long? TotalBytes,
    double? Percentage,
    string StatusText);

/// <summary>
/// Checks GitHub Releases on the configured repository (https://github.com/laandayo/PhanLichCNN)
/// and performs self-update for Installer (.exe), Portable Single-File (.exe), or (.zip) releases.
/// </summary>
public sealed class GitHubUpdateService
{
    private static readonly HttpClient Http = CreateHttpClient();

    public async Task<GitHubUpdateCheckResult> CheckForUpdateAsync(
        string? ownerOverride = null,
        string? repoOverride = null,
        string? currentVersionOverride = null,
        CancellationToken ct = default)
    {
        var owner = string.IsNullOrWhiteSpace(ownerOverride) ? AppMetadata.GitHubOwner : ownerOverride.Trim();
        var repo = string.IsNullOrWhiteSpace(repoOverride) ? AppMetadata.GitHubRepo : repoOverride.Trim();
        var currentVerStr = string.IsNullOrWhiteSpace(currentVersionOverride) ? AppMetadata.Version : currentVersionOverride.Trim();

        var latestUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
        using var response = await Http.GetAsync(latestUrl, ct);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // Either repo has no published Release yet (only tags/commits) or only pre-releases
            var listUrl = $"https://api.github.com/repos/{owner}/{repo}/releases?per_page=5";
            using var listResp = await Http.GetAsync(listUrl, ct);
            if (listResp.IsSuccessStatusCode)
            {
                await using var listStream = await listResp.Content.ReadAsStreamAsync(ct);
                using var listDoc = await JsonDocument.ParseAsync(listStream, cancellationToken: ct);
                if (listDoc.RootElement.ValueKind == JsonValueKind.Array && listDoc.RootElement.GetArrayLength() > 0)
                {
                    return ParseReleaseJson(listDoc.RootElement[0], currentVerStr, owner, repo);
                }
            }

            return new GitHubUpdateCheckResult(
                IsUpdateAvailable: false,
                HasAnyReleaseOnRepo: false,
                CurrentVersion: currentVerStr,
                LatestVersion: currentVerStr,
                ReleaseTitle: string.Empty,
                ReleaseNotes: string.Empty,
                ReleaseHtmlUrl: $"https://github.com/{owner}/{repo}/releases",
                PublishedAt: null,
                PreferredAsset: null,
                StatusSummary: $"Repo {owner}/{repo} hiện chưa có bản Release nào được phát hành (bạn đang dùng v{currentVerStr}).");
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return ParseReleaseJson(doc.RootElement, currentVerStr, owner, repo);
    }

    public static GitHubUpdateCheckResult ParseReleaseJson(
        JsonElement releaseEl,
        string currentVersionStr,
        string owner,
        string repo)
    {
        var tagName = releaseEl.TryGetProperty("tag_name", out var tagProp) ? (tagProp.GetString() ?? string.Empty) : string.Empty;
        var releaseName = releaseEl.TryGetProperty("name", out var nameProp) ? (nameProp.GetString() ?? string.Empty) : string.Empty;
        var body = releaseEl.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? string.Empty) : string.Empty;
        var htmlUrl = releaseEl.TryGetProperty("html_url", out var urlProp) && !string.IsNullOrWhiteSpace(urlProp.GetString())
            ? urlProp.GetString()!
            : $"https://github.com/{owner}/{repo}/releases";

        DateTimeOffset? publishedAt = null;
        if (releaseEl.TryGetProperty("published_at", out var pubProp) &&
            DateTimeOffset.TryParse(pubProp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedPub))
        {
            publishedAt = parsedPub.ToLocalTime();
        }

        var latestClean = NormalizeVersionString(tagName);
        if (string.IsNullOrWhiteSpace(latestClean))
            latestClean = NormalizeVersionString(releaseName);
        if (string.IsNullOrWhiteSpace(latestClean))
            latestClean = currentVersionStr;

        var isNewer = CompareSemanticVersions(latestClean, NormalizeVersionString(currentVersionStr)) > 0;
        var assets = ParseAssets(releaseEl);
        var preferred = SelectBestAsset(assets, IsCurrentProcessInstalledInProgramFilesOrLocalPrograms());

        var pubText = publishedAt is DateTimeOffset dt ? $" (phát hành {dt:dd/MM/yyyy HH:mm})" : string.Empty;
        var status = isNewer
            ? (preferred is not null
                ? $"🎉 Có phiên bản mới v{latestClean}{pubText}! Gói tải về: {preferred.Name} ({preferred.FormattedSize})."
                : $"🎉 Có phiên bản mới v{latestClean}{pubText} trên GitHub! Hãy mở trang Release để xem chi tiết.")
            : $"✓ Phần mềm đang ở phiên bản mới nhất (v{currentVersionStr} · GitHub mới nhất: v{latestClean}).";

        return new GitHubUpdateCheckResult(
            IsUpdateAvailable: isNewer,
            HasAnyReleaseOnRepo: true,
            CurrentVersion: currentVersionStr,
            LatestVersion: latestClean,
            ReleaseTitle: string.IsNullOrWhiteSpace(releaseName) ? $"Release v{latestClean}" : releaseName,
            ReleaseNotes: body.Trim(),
            ReleaseHtmlUrl: htmlUrl,
            PublishedAt: publishedAt,
            PreferredAsset: preferred,
            StatusSummary: status);
    }

    public async Task DownloadAndLaunchUpdateAsync(
        GitHubUpdateCheckResult checkResult,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (checkResult.PreferredAsset is null)
        {
            Process.Start(new ProcessStartInfo { FileName = checkResult.ReleaseHtmlUrl, UseShellExecute = true });
            return;
        }

        var asset = checkResult.PreferredAsset;
        var stagingRoot = Path.Combine(Path.GetTempPath(), "PhanLich_AutoUpdate", $"v{SanitizePathSegment(checkResult.LatestVersion)}_{DateTime.Now:yyyyMMddHHmmss}");
        Directory.CreateDirectory(stagingRoot);

        var downloadedFile = Path.Combine(stagingRoot, SanitizePathSegment(asset.Name));

        using (var resp = await Http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var totalBytes = resp.Content.Headers.ContentLength ?? (asset.SizeBytes > 0 ? asset.SizeBytes : null);

            await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
            await using var fileStream = new FileStream(downloadedFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long received = 0;
            var sw = Stopwatch.StartNew();
            int read;

            while ((read = await netStream.ReadAsync(buffer, ct)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;

                if (sw.ElapsedMilliseconds >= 60 || received == totalBytes)
                {
                    sw.Restart();
                    double? pct = totalBytes is > 0 ? Math.Clamp(received * 100.0 / totalBytes.Value, 0, 100) : null;
                    var mbDone = received / (1024.0 * 1024.0);
                    var msg = totalBytes is > 0
                        ? $"Đang tải bản cập nhật v{checkResult.LatestVersion}: {mbDone:0.1} / {(totalBytes.Value / (1024.0 * 1024.0)):0.1} MB ({pct:0}%)"
                        : $"Đang tải bản cập nhật v{checkResult.LatestVersion}: {mbDone:0.1} MB…";
                    progress?.Report(new UpdateDownloadProgress(received, totalBytes, pct, msg));
                }
            }
        }

        progress?.Report(new UpdateDownloadProgress(asset.SizeBytes, asset.SizeBytes, 100, "Đã tải xong gói cập nhật — đang khởi chạy trình nâng cấp…"));

        if (asset.Kind == UpdateAssetKind.InstallerExe)
        {
            // Launch Setup Wizard / Installer EXE directly, then close current app
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadedFile,
                UseShellExecute = true
            });
            return;
        }

        var currentExePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath))
            throw new InvalidOperationException("Không xác định được đường dẫn file thực thi hiện tại để tự thay thế.");

        var targetAppDir = Path.GetDirectoryName(currentExePath)!;
        var currentExeName = Path.GetFileName(currentExePath);

        if (asset.Kind == UpdateAssetKind.ZipArchive)
        {
            var extractDir = Path.Combine(stagingRoot, "extracted");
            ZipFile.ExtractToDirectory(downloadedFile, extractDir, overwriteFiles: true);

            // Check if the zip contains Install-PhanLich.ps1 (1-click installer bundle) vs Portable files
            var installScript = Directory.GetFiles(extractDir, "Install-*.ps1", SearchOption.AllDirectories).FirstOrDefault();
            var extractedExe = Directory.GetFiles(extractDir, currentExeName, SearchOption.AllDirectories).FirstOrDefault()
                               ?? Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories)
                                   .FirstOrDefault(f => !Path.GetFileName(f).Contains("Uninstall", StringComparison.OrdinalIgnoreCase));

            if (extractedExe is null && installScript is null)
                throw new InvalidDataException($"Không tìm thấy file {currentExeName} bên trong gói nén {asset.Name}.");

            var sourceFolder = Path.GetDirectoryName(extractedExe ?? installScript!)!;
            LaunchOutOfProcessFolderReplacer(Environment.ProcessId, sourceFolder, targetAppDir, currentExePath);
            return;
        }

        // Portable single-file EXE: wait for current PID to exit, overwrite currentExePath, and relaunch
        LaunchOutOfProcessSingleExeReplacer(Environment.ProcessId, downloadedFile, currentExePath);
    }

    public static int CompareSemanticVersions(string first, string second)
    {
        var a = ParseVersionParts(first);
        var b = ParseVersionParts(second);
        var len = Math.Max(a.Length, b.Length);
        for (var i = 0; i < len; i++)
        {
            var av = i < a.Length ? a[i] : 0;
            var bv = i < b.Length ? b[i] : 0;
            if (av != bv) return av.CompareTo(bv);
        }
        return 0;
    }

    public static string NormalizeVersionString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        var m = Regex.Match(raw.Trim(), @"v?(?<ver>\d+(?:\.\d+){1,3})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return m.Success ? m.Groups["ver"].Value : raw.Trim().TrimStart('v', 'V');
    }

    private static int[] ParseVersionParts(string version)
    {
        var clean = NormalizeVersionString(version);
        return clean.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .ToArray();
    }

    private static List<GitHubReleaseAssetInfo> ParseAssets(JsonElement releaseEl)
    {
        var list = new List<GitHubReleaseAssetInfo>();
        if (!releaseEl.TryGetProperty("assets", out var assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var item in assetsEl.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var np) ? (np.GetString() ?? string.Empty) : string.Empty;
            var url = item.TryGetProperty("browser_download_url", out var up) ? (up.GetString() ?? string.Empty) : string.Empty;
            var size = item.TryGetProperty("size", out var sp) && sp.TryGetInt64(out var sz) ? sz : 0L;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

            var kind = ClassifyAsset(name);
            if (kind != UpdateAssetKind.None)
                list.Add(new GitHubReleaseAssetInfo(name, url, size, kind));
        }
        return list;
    }

    private static UpdateAssetKind ClassifyAsset(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".exe", StringComparison.Ordinal))
        {
            return lower.Contains("setup") || lower.Contains("install")
                ? UpdateAssetKind.InstallerExe
                : UpdateAssetKind.PortableExe;
        }
        if (lower.EndsWith(".zip", StringComparison.Ordinal))
            return UpdateAssetKind.ZipArchive;
        return UpdateAssetKind.None;
    }

    private static GitHubReleaseAssetInfo? SelectBestAsset(IReadOnlyList<GitHubReleaseAssetInfo> assets, bool preferInstaller)
    {
        if (assets.Count == 0) return null;
        if (preferInstaller)
        {
            return assets.FirstOrDefault(a => a.Kind == UpdateAssetKind.InstallerExe)
                ?? assets.FirstOrDefault(a => a.Kind == UpdateAssetKind.PortableExe)
                ?? assets.FirstOrDefault(a => a.Kind == UpdateAssetKind.ZipArchive);
        }

        // For portable users, prefer Portable single-file EXE or Portable ZIP first so update is 100% silent & instant!
        return assets.FirstOrDefault(a => a.Kind == UpdateAssetKind.PortableExe)
            ?? assets.FirstOrDefault(a => a.Kind == UpdateAssetKind.ZipArchive && a.Name.Contains("Portable", StringComparison.OrdinalIgnoreCase))
            ?? assets.FirstOrDefault(a => a.Kind == UpdateAssetKind.InstallerExe)
            ?? assets[0];
    }

    private static bool IsCurrentProcessInstalledInProgramFilesOrLocalPrograms()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return false;
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return (!string.IsNullOrEmpty(pf) && exe.StartsWith(pf, StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrEmpty(pfx86) && exe.StartsWith(pfx86, StringComparison.OrdinalIgnoreCase));
    }

    private static void LaunchOutOfProcessSingleExeReplacer(int currentPid, string downloadedExe, string targetExe)
    {
        var scriptPath = Path.Combine(Path.GetDirectoryName(downloadedExe)!, "apply-update.ps1");
        var script = $$"""
            $ErrorActionPreference = "SilentlyContinue"
            Wait-Process -Id {{currentPid}} -Timeout 25
            Start-Sleep -Milliseconds 400
            for ($i = 0; $i -lt 15; $i++) {
                Copy-Item -LiteralPath '{{EscapeSingleQuotes(downloadedExe)}}' -Destination '{{EscapeSingleQuotes(targetExe)}}' -Force
                if ($?) { break }
                Start-Sleep -Milliseconds 500
            }
            Start-Process -FilePath '{{EscapeSingleQuotes(targetExe)}}'
            """;
        File.WriteAllText(scriptPath, script, Encoding.UTF8);
        StartPowerShellHidden(scriptPath);
    }

    private static void LaunchOutOfProcessFolderReplacer(int currentPid, string sourceFolder, string targetFolder, string targetExeToLaunch)
    {
        var scriptPath = Path.Combine(Path.GetDirectoryName(sourceFolder)!, "apply-folder-update.ps1");
        var script = $$"""
            $ErrorActionPreference = "SilentlyContinue"
            Wait-Process -Id {{currentPid}} -Timeout 25
            Start-Sleep -Milliseconds 400
            Get-ChildItem -LiteralPath '{{EscapeSingleQuotes(sourceFolder)}}' -Recurse | ForEach-Object {
                $rel = $_.FullName.Substring('{{EscapeSingleQuotes(sourceFolder)}}'.Length).TrimStart('\', '/')
                if ($rel -ieq 'settings.json') { return }
                $dest = Join-Path '{{EscapeSingleQuotes(targetFolder)}}' $rel
                if ($_.PSIsContainer) {
                    New-Item -ItemType Directory -Path $dest -Force | Out-Null
                } else {
                    New-Item -ItemType Directory -Path (Split-Path -Parent $dest) -Force | Out-Null
                    Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
                }
            }
            Start-Process -FilePath '{{EscapeSingleQuotes(targetExeToLaunch)}}'
            """;
        File.WriteAllText(scriptPath, script, Encoding.UTF8);
        StartPowerShellHidden(scriptPath);
    }

    private static void StartPowerShellHidden(string scriptPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static string EscapeSingleQuotes(string s) => s.Replace("'", "''");

    private static string SanitizePathSegment(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PhanLichCNN-Updater", AppMetadata.Version));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
