using System.Text.Json;
using System.Text.Json.Serialization;

namespace RootModuleVault.Core.Storage;

public sealed class AppSettings
{
    /// <summary>
    /// Optional user-configured path to <c>adb.exe</c> (or its containing folder).
    /// <see langword="null"/> or whitespace enables automatic discovery.
    /// </summary>
    [JsonPropertyName("adbPath")]
    public string? AdbPath { get; set; }
}

public static class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppSettings Load(string? filePath = null)
    {
        var path = filePath ?? AppPaths.SettingsFilePath;
        if (!File.Exists(path))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings, string? filePath = null)
    {
        var path = filePath ?? AppPaths.SettingsFilePath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var normalized = new AppSettings
        {
            AdbPath = string.IsNullOrWhiteSpace(settings.AdbPath) ? null : settings.AdbPath.Trim()
        };

        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
        }
    }
}
