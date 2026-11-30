using System.IO;
using System.Text.Json;

namespace PhanLich.Settings;

public sealed class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public string PrimaryFilePath { get; } = Path.Combine(AppContext.BaseDirectory, "settings.json");

    public string FallbackFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PhanLich",
        "settings.json");

    public string ActiveFilePath { get; private set; }

    public AppSettingsService()
    {
        ActiveFilePath = PrimaryFilePath;
    }

    public AppSettings Load()
    {
        foreach (var candidate in new[] { PrimaryFilePath, FallbackFilePath })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var json = File.ReadAllText(candidate);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    ActiveFilePath = candidate;
                    return loaded.Sanitize();
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (JsonException) { }
        }

        var defaults = new AppSettings().Sanitize();
        TrySave(defaults);
        return defaults;
    }

    public bool TrySave(AppSettings settings)
    {
        settings.Sanitize();
        var json = JsonSerializer.Serialize(settings, JsonOptions);

        foreach (var target in new[] { PrimaryFilePath, FallbackFilePath })
        {
            try
            {
                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(target, json);
                ActiveFilePath = target;
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return false;
    }
}
