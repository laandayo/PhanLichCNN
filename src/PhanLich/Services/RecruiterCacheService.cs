using System.IO;
using System.Text.Json;
using PhanLich.Models;

namespace PhanLich.Services;

/// <summary>
/// Persists recruiter (Cán bộ tuyển sinh) mappings locally in JSON so Dò ảnh can display them
/// across app restarts even though the SQL Server GPLX database does not store a recruiter column.
/// </summary>
public sealed class RecruiterCacheService
{
    private sealed class CachePayload
    {
        public Dictionary<string, string> ByCccd { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ByNameYear { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();
    private readonly string _filePath;
    private Dictionary<string, string> _byCccd = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _byNameYear = new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;

    public string FilePath => _filePath;

    public RecruiterCacheService(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PhanLich",
                "recruiter-cache.json")
            : filePath;
    }

    public void UpsertEntries(IEnumerable<(string? Cccd, string? HoVaTen, int? BirthYear, string? CanBoTuyenSinh)> entries)
    {
        lock (_sync)
        {
            EnsureLoadedNoLock();
            var changed = false;

            foreach (var (cccd, hoVaTen, birthYear, rawCbts) in entries)
            {
                var cbts = rawCbts?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(cbts)) continue;

                var normId = StudentIdentityNormalizer.NormalizeIdCard(cccd);
                if (!string.IsNullOrWhiteSpace(normId))
                {
                    if (!_byCccd.TryGetValue(normId, out var existing) ||
                        !string.Equals(existing, cbts, StringComparison.Ordinal))
                    {
                        _byCccd[normId] = cbts;
                        changed = true;
                    }
                }

                var normName = StudentIdentityNormalizer.NormalizeUnsignedName(hoVaTen);
                if (!string.IsNullOrWhiteSpace(normName) && birthYear is int yr && yr > 1900)
                {
                    var key = $"{normName}|{yr}";
                    if (!_byNameYear.TryGetValue(key, out var existing) ||
                        !string.Equals(existing, cbts, StringComparison.Ordinal))
                    {
                        _byNameYear[key] = cbts;
                        changed = true;
                    }
                }
            }

            if (changed)
                SaveNoLock();
        }
    }

    public string TryResolve(string? cccd, string? hoVaTen, int? birthYear)
    {
        lock (_sync)
        {
            EnsureLoadedNoLock();

            var normId = StudentIdentityNormalizer.NormalizeIdCard(cccd);
            if (!string.IsNullOrWhiteSpace(normId) && _byCccd.TryGetValue(normId, out var byId))
                return byId;

            var normName = StudentIdentityNormalizer.NormalizeUnsignedName(hoVaTen);
            if (!string.IsNullOrWhiteSpace(normName) && birthYear is int yr && yr > 1900 &&
                _byNameYear.TryGetValue($"{normName}|{yr}", out var byNy))
            {
                return byNy;
            }

            return string.Empty;
        }
    }

    private void EnsureLoadedNoLock()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            if (!File.Exists(_filePath)) return;
            var json = File.ReadAllText(_filePath);
            var payload = JsonSerializer.Deserialize<CachePayload>(json, JsonOptions);
            if (payload is null) return;

            _byCccd = new Dictionary<string, string>(
                payload.ByCccd ?? new Dictionary<string, string>(),
                StringComparer.OrdinalIgnoreCase);
            _byNameYear = new Dictionary<string, string>(
                payload.ByNameYear ?? new Dictionary<string, string>(),
                StringComparer.OrdinalIgnoreCase);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
    }

    private void SaveNoLock()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var payload = new CachePayload
            {
                ByCccd = _byCccd,
                ByNameYear = _byNameYear
            };
            var json = JsonSerializer.Serialize(payload, JsonOptions);
            File.WriteAllText(_filePath, json);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
