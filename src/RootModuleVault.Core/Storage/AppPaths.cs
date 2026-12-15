namespace RootModuleVault.Core.Storage;

/// <summary>
/// User data under a dedicated %AppData%/RootModuleVault folder (Roaming on Windows).
/// </summary>
public static class AppPaths
{
    public const string AppFolderName = "RootModuleVault";

    /// <summary>%AppData%\RootModuleVault</summary>
    public static string DataRoot
    {
        get
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var root = Path.Combine(appData, AppFolderName);
            Directory.CreateDirectory(root);
            return root;
        }
    }

    /// <summary>%AppData%\RootModuleVault\libraries</summary>
    public static string LibrariesRoot
    {
        get
        {
            var path = Path.Combine(DataRoot, "libraries");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    /// <summary>%AppData%\RootModuleVault\logs</summary>
    public static string LogsRoot
    {
        get
        {
            var path = Path.Combine(DataRoot, "logs");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    /// <summary>%AppData%\RootModuleVault\settings.json</summary>
    public static string SettingsFilePath => Path.Combine(DataRoot, "settings.json");

    /// <summary>Legacy Documents\RootModuleVault\libraries (pre-AppData).</summary>
    public static string LegacyDocumentsLibrariesRoot
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(docs))
                docs = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(docs, AppFolderName, "libraries");
        }
    }

    /// <summary>
    /// If AppData libraries are empty and Documents still has libraries, copy them once.
    /// </summary>
    public static string? TryMigrateLegacyLibraries()
    {
        var dest = LibrariesRoot;
        var hasDest = Directory.Exists(dest)
                      && Directory.EnumerateDirectories(dest).Any(d => File.Exists(Path.Combine(d, "manifest.json")));
        if (hasDest)
            return null;

        var src = LegacyDocumentsLibrariesRoot;
        if (!Directory.Exists(src))
            return null;

        var legacyLibs = Directory.GetDirectories(src)
            .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
            .ToList();
        if (legacyLibs.Count == 0)
            return null;

        foreach (var libDir in legacyLibs)
        {
            var name = Path.GetFileName(libDir);
            var target = Path.Combine(dest, name!);
            if (Directory.Exists(target))
                continue;
            CopyDirectory(libDir, target);
        }

        return $"Migrated {legacyLibs.Count} library(ies) from Documents to {dest}";
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var target = Path.Combine(dest, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: false);
        }
    }
}
