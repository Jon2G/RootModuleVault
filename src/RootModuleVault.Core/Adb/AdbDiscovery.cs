namespace RootModuleVault.Core.Adb;

public sealed record AdbResolution(string? ResolvedPath, bool IsCustom, string? Error);

/// <summary>
/// Resolves the adb executable: optional user-configured path, or auto-detect
/// (bundled platform-tools first, then system PATH).
/// </summary>
public static class AdbDiscovery
{
    public static AdbResolution ResolveAdbPath(string? configuredPath, string? appBaseDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var trimmed = configuredPath.Trim().Trim('"');
            if (File.Exists(trimmed))
                return new AdbResolution(trimmed, IsCustom: true, Error: null);

            if (Directory.Exists(trimmed))
            {
                var fileName = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
                var candidate = Path.Combine(trimmed, fileName);
                if (File.Exists(candidate))
                    return new AdbResolution(candidate, IsCustom: true, Error: null);
            }

            return new AdbResolution(
                null,
                IsCustom: true,
                Error: $"Configured ADB path does not exist: {trimmed}");
        }

        var auto = FindAdbPath(appBaseDirectory);
        return auto is not null
            ? new AdbResolution(auto, IsCustom: false, Error: null)
            : new AdbResolution(null, IsCustom: false, Error: "adb not found. Install Android platform-tools, add adb to PATH, or set a custom path in Settings.");
    }

    public static string? FindAdbPath(string? appBaseDirectory = null)
    {
        appBaseDirectory ??= AppContext.BaseDirectory;

        var bundledCandidates = new[]
        {
            Path.Combine(appBaseDirectory, "platform-tools", OperatingSystem.IsWindows() ? "adb.exe" : "adb"),
            Path.Combine(appBaseDirectory, "tools", "platform-tools", OperatingSystem.IsWindows() ? "adb.exe" : "adb"),
        };

        foreach (var candidate in bundledCandidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        var parts = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var fileName = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        foreach (var part in parts)
        {
            try
            {
                var candidate = Path.Combine(part.Trim('"'), fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // ignore invalid PATH entries
            }
        }

        return null;
    }
}
