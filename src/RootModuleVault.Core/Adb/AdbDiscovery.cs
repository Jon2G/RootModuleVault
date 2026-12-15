namespace RootModuleVault.Core.Adb;

/// <summary>
/// Resolves the adb executable: bundled platform-tools first, then system PATH.
/// </summary>
public static class AdbDiscovery
{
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
