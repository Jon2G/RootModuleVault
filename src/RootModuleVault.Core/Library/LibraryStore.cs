using System.Text.Json;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Extras;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Packaging;
using RootModuleVault.Core.Parsing;
using RootModuleVault.Core.Storage;

namespace RootModuleVault.Core.Library;

public sealed class LibraryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly AdbClient? _adb;
    private readonly ModulePackager _packager;
    private readonly DeviceExtrasBackup? _extras;
    private readonly ModuleBannerResolver _banners;

    public LibraryStore(AdbClient adb, ModulePackager? packager = null, ModuleBannerResolver? banners = null)
    {
        _adb = adb;
        _packager = packager ?? new ModulePackager(adb);
        _extras = new DeviceExtrasBackup(adb);
        _banners = banners ?? new ModuleBannerResolver();
        _ = AppPaths.TryMigrateLegacyLibraries();
    }

    public LibraryStore(ModulePackager packager, ModuleBannerResolver? banners = null)
    {
        _packager = packager;
        _adb = null;
        _extras = null;
        _banners = banners ?? new ModuleBannerResolver();
        _ = AppPaths.TryMigrateLegacyLibraries();
    }

    /// <summary>%AppData%\RootModuleVault\libraries</summary>
    public static string DefaultLibrariesRoot() => AppPaths.LibrariesRoot;

    public string GetLibraryDirectory(string libraryName, string? root = null)
        => LibraryDir(libraryName, root);

    public IReadOnlyList<string> ListLibraries(string? root = null)
    {
        root ??= DefaultLibrariesRoot();
        if (!Directory.Exists(root))
            return [];
        return Directory.GetDirectories(root)
            .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Cast<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public LibraryManifest Load(string libraryName, string? root = null)
    {
        var dir = LibraryDir(libraryName, root);
        var manifestPath = Path.Combine(dir, "manifest.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("Library manifest not found", manifestPath);
        var json = File.ReadAllText(manifestPath);
        return JsonSerializer.Deserialize<LibraryManifest>(json, JsonOptions)
               ?? throw new InvalidOperationException("Invalid manifest.json");
    }

    public async Task<LibraryManifest> SaveFromDeviceAsync(
        string serial,
        string libraryName,
        IReadOnlyList<ModuleInfo> modules,
        string? root = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (_packager is null)
            throw new InvalidOperationException("LibraryStore has no packager.");

        root ??= DefaultLibrariesRoot();
        var dir = LibraryDir(libraryName, root);
        var modulesDir = Path.Combine(dir, "modules");
        Directory.CreateDirectory(modulesDir);

        var manifest = new LibraryManifest
        {
            SchemaVersion = 1,
            Name = libraryName,
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };

        foreach (var module in modules)
        {
            ct.ThrowIfCancellationRequested();
            if (module.PendingRemove)
            {
                progress?.Report($"Skipping {module.Id}: pending remove");
                continue;
            }

            progress?.Report($"Packaging {module.Id}...");
            var zipPath = Path.Combine(modulesDir, $"{module.Id}.zip");
            var packaged = await _packager.AcquireLibraryZipAsync(serial, module, zipPath, ct).ConfigureAwait(false);
            var fi = new FileInfo(packaged.ZipPath);

            var hints = ModuleInstallerProbe.InspectZip(zipPath);
            var warnings = packaged.Warnings.ToList();
            if (hints.UserWarning is { } warn && !warnings.Contains(warn))
                warnings.Add(warn);

            string? bannerRelative = null;
            try
            {
                var bannerBytes = await _banners.ResolveAsync(module, _adb, serial, zipPath, ct).ConfigureAwait(false);
                if (bannerBytes is { Length: > 0 })
                {
                    var ext = GuessImageExtension(module.BannerUrl, bannerBytes);
                    var bannerName = $"{module.Id}.banner{ext}";
                    var bannerPath = Path.Combine(modulesDir, bannerName);
                    await File.WriteAllBytesAsync(bannerPath, bannerBytes, ct).ConfigureAwait(false);
                    bannerRelative = Path.Combine("modules", bannerName).Replace('\\', '/');
                }
            }
            catch
            {
                // Banner is optional for library cards.
            }

            manifest.Modules.Add(new LibraryModuleEntry
            {
                Id = module.Id,
                Name = module.Name,
                Version = module.Version,
                VersionCode = module.VersionCode,
                Author = module.Author,
                Description = module.Description,
                UpdateJson = module.UpdateJson,
                SourceHost = module.SourceHost,
                BannerUrl = module.BannerUrl,
                WebuiIcon = module.WebuiIcon,
                BannerRelativePath = bannerRelative,
                SizeBytes = fi.Exists ? fi.Length : module.SizeBytes,
                Enabled = module.Enabled,
                PendingRemove = module.PendingRemove,
                PendingUpdate = module.PendingUpdate,
                ZipRelativePath = Path.Combine("modules", $"{module.Id}.zip").Replace('\\', '/'),
                Origin = packaged.Origin == ZipOrigin.Original ? "original" : "reconstructed",
                AcquisitionPath = packaged.AcquisitionPath,
                Sha256 = packaged.Sha256,
                HasCharacterDeviceFiles = module.HasCharacterDeviceFiles,
                IsMetamodule = hints.IsMetamodule || module.IsMetamodule,
                HasMetaInstallScript = hints.HasMetaInstallScript || module.HasMetaInstallScript,
                RequiresRebootBeforeNextInstall = hints.RequiresRebootBeforeNextInstall || module.RequiresRebootBeforeNextInstall,
                Warnings = warnings
            });
        }

        if (_extras is not null)
        {
            var extras = await _extras.BackupAsync(
                serial,
                dir,
                manifest.Modules.Select(m => m.Id).ToList(),
                progress,
                ct).ConfigureAwait(false);
            manifest.Extras = new LibraryExtrasInfo
            {
                LspdArchive = extras.Manifest.LspdArchiveRelativePath,
                ModuleData = extras.Manifest.ModuleDataRelativePaths,
                Warnings = extras.Warnings.ToList(),
                CapturedUtc = extras.Manifest.CapturedUtc
            };
        }

        var manifestPath = Path.Combine(dir, "manifest.json");
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions), ct).ConfigureAwait(false);
        return manifest;
    }

    public async Task RestoreExtrasAsync(
        string serial,
        string libraryName,
        Func<string, Task<bool>> confirmRebootAsync,
        string? root = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (_extras is null)
        {
            progress?.Report("Extras restore unavailable (no ADB-backed LibraryStore).");
            return;
        }

        var dir = LibraryDir(libraryName, root);
        await _extras.RestoreAsync(serial, dir, confirmRebootAsync, progress, ct).ConfigureAwait(false);
    }

    public string GetZipFullPath(string libraryName, LibraryModuleEntry entry, string? root = null)
    {
        var dir = LibraryDir(libraryName, root);
        return Path.Combine(dir, entry.ZipRelativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    public string? GetBannerFullPath(string libraryName, LibraryModuleEntry entry, string? root = null)
    {
        if (string.IsNullOrWhiteSpace(entry.BannerRelativePath))
            return null;
        var dir = LibraryDir(libraryName, root);
        return Path.Combine(dir, entry.BannerRelativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    private static string GuessImageExtension(string? bannerUrl, byte[] bytes)
    {
        if (!string.IsNullOrWhiteSpace(bannerUrl))
        {
            if (bannerUrl.Contains(".png", StringComparison.OrdinalIgnoreCase)) return ".png";
            if (bannerUrl.Contains(".webp", StringComparison.OrdinalIgnoreCase)) return ".webp";
            if (bannerUrl.Contains(".jpeg", StringComparison.OrdinalIgnoreCase)
                || bannerUrl.Contains(".jpg", StringComparison.OrdinalIgnoreCase))
                return ".jpg";
        }

        if (bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return ".png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ".jpg";
        if (bytes.Length >= 12
            && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
            && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
            return ".webp";
        return ".img";
    }

    private static string LibraryDir(string libraryName, string? root)
    {
        root ??= DefaultLibrariesRoot();
        var safe = string.Join("_", libraryName.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(safe))
            safe = "default";
        return Path.Combine(root, safe);
    }
}
