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
    private readonly ModulePackager? _packager;
    private readonly DeviceExtrasBackup? _extras;
    private readonly ModuleBannerResolver _banners;
    private readonly ModuleZipParser _zipParser = new();

    public LibraryStore(AdbClient adb, ModulePackager? packager = null, ModuleBannerResolver? banners = null)
    {
        _adb = adb;
        _packager = packager ?? new ModulePackager(adb);
        _extras = new DeviceExtrasBackup(adb);
        _banners = banners ?? new ModuleBannerResolver();
        _ = AppPaths.TryMigrateLegacyLibraries();
    }

    public LibraryStore(ModulePackager? packager = null, ModuleBannerResolver? banners = null)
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

    public string GetLibraryFolderName(string libraryName, string? root = null)
        => Path.GetFileName(LibraryDir(libraryName, root));

    public bool DeleteLibrary(string libraryName, string? root = null)
    {
        if (string.IsNullOrWhiteSpace(libraryName))
            return false;

        root ??= DefaultLibrariesRoot();
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var dir = Path.GetFullPath(LibraryDir(libraryName, root));
        if (!dir.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to delete a path outside the libraries root.");

        if (!Directory.Exists(dir))
            return false;

        Directory.Delete(dir, recursive: true);
        return true;
    }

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

        var failedModules = new List<string>();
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
            PackagedModule packaged;
            try
            {
                packaged = await _packager.AcquireLibraryZipAsync(serial, module, zipPath, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failedModules.Add($"{module.Id}: {ex.Message}");
                progress?.Report($"Failed to package {module.Id} (skipping): {ex.Message}");
                continue;
            }

            var fi = new FileInfo(packaged.ZipPath);

            var hints = ModuleInstallerProbe.InspectZip(zipPath);
            var warnings = packaged.Warnings.ToList();
            if (hints.UserWarning is { } warn && !warnings.Contains(warn))
                warnings.Add(warn);

            string? bannerRelative = null;
            string? iconRelative = null;
            try
            {
                var media = await _banners.ResolveMediaAsync(module, _adb, serial, zipPath, ct).ConfigureAwait(false);
                if (media.BannerBytes is { Length: > 0 })
                {
                    var ext = GuessImageExtension(module.BannerUrl, media.BannerBytes);
                    var bannerName = $"{module.Id}.banner{ext}";
                    var bannerPath = Path.Combine(modulesDir, bannerName);
                    await File.WriteAllBytesAsync(bannerPath, media.BannerBytes, ct).ConfigureAwait(false);
                    bannerRelative = Path.Combine("modules", bannerName).Replace('\\', '/');
                }

                if (media.IconBytes is { Length: > 0 })
                {
                    var ext = GuessImageExtension(module.WebuiIcon, media.IconBytes);
                    var iconName = $"{module.Id}.icon{ext}";
                    var iconPath = Path.Combine(modulesDir, iconName);
                    await File.WriteAllBytesAsync(iconPath, media.IconBytes, ct).ConfigureAwait(false);
                    iconRelative = Path.Combine("modules", iconName).Replace('\\', '/');
                }
            }
            catch
            {
                // Banner/icon are optional for library cards.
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
                RepositoryUrl = module.RepositoryUrl,
                BannerUrl = module.BannerUrl,
                WebuiIcon = module.WebuiIcon,
                BannerRelativePath = bannerRelative,
                IconRelativePath = iconRelative,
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

        if (manifest.Modules.Count == 0 && failedModules.Count > 0)
            throw new InvalidOperationException("Failed to package any module: " + string.Join(" | ", failedModules));

        if (_extras is not null)
        {
            var extras = await _extras.BackupAsync(
                serial,
                dir,
                manifest.Modules.Select(m => m.Id).ToList(),
                progress,
                ct).ConfigureAwait(false);
            var combinedWarnings = extras.Warnings.ToList();
            foreach (var failed in failedModules)
                combinedWarnings.Add($"Skipped module during save: {failed}");
            manifest.Extras = new LibraryExtrasInfo
            {
                LspdArchive = extras.Manifest.LspdArchiveRelativePath,
                ModuleData = extras.Manifest.ModuleDataRelativePaths,
                Warnings = combinedWarnings,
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

    public async Task<LibraryModuleEntry> UpdateModuleFromZipAsync(
        string libraryName,
        string moduleId,
        string downloadedZipPath,
        string acquisitionPath,
        ZipOrigin origin,
        string? root = null,
        CancellationToken ct = default)
    {
        var dir = LibraryDir(libraryName, root);
        var modulesDir = Path.Combine(dir, "modules");
        Directory.CreateDirectory(modulesDir);

        var manifest = Load(libraryName, root);
        var existingIndex = manifest.Modules.FindIndex(m =>
            string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
        if (existingIndex < 0)
            throw new InvalidOperationException($"Module '{moduleId}' not found in library '{libraryName}'.");

        var parsed = _zipParser.Parse(downloadedZipPath);
        if (!string.Equals(parsed.Prop.Id, moduleId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Zip id '{parsed.Prop.Id}' does not match library module '{moduleId}'.");

        var destZip = Path.Combine(modulesDir, $"{moduleId}.zip");
        var tempZip = Path.Combine(modulesDir, $".{moduleId}.{Guid.NewGuid():N}.zip");
        File.Copy(downloadedZipPath, tempZip, overwrite: true);
        File.Move(tempZip, destZip, overwrite: true);

        var sha256 = await ModulePackager.Sha256FileAsync(destZip, ct).ConfigureAwait(false);
        var fi = new FileInfo(destZip);
        var existing = manifest.Modules[existingIndex];
        var warnings = new List<string>();
        if (parsed.InstallerHints.UserWarning is { } warn)
            warnings.Add(warn);

        var (bannerRelative, iconRelative) = await SaveMediaFilesAsync(
            parsed.Module,
            modulesDir,
            serial: null,
            zipPath: destZip,
            ct).ConfigureAwait(false);

        var updated = new LibraryModuleEntry
        {
            Id = existing.Id,
            Name = parsed.Module.Name,
            Version = parsed.Module.Version,
            VersionCode = parsed.Module.VersionCode,
            Author = parsed.Module.Author,
            Description = parsed.Module.Description,
            UpdateJson = parsed.Module.UpdateJson ?? existing.UpdateJson,
            SourceHost = parsed.SourceHost ?? existing.SourceHost,
            RepositoryUrl = parsed.Module.RepositoryUrl ?? existing.RepositoryUrl,
            BannerUrl = parsed.Module.BannerUrl ?? existing.BannerUrl,
            WebuiIcon = parsed.Module.WebuiIcon ?? existing.WebuiIcon,
            BannerRelativePath = bannerRelative ?? existing.BannerRelativePath,
            IconRelativePath = iconRelative ?? existing.IconRelativePath,
            SizeBytes = fi.Exists ? fi.Length : parsed.SizeBytes,
            Enabled = existing.Enabled,
            PendingRemove = false,
            PendingUpdate = false,
            ZipRelativePath = Path.Combine("modules", $"{existing.Id}.zip").Replace('\\', '/'),
            Origin = origin == ZipOrigin.Original ? "original" : "reconstructed",
            AcquisitionPath = acquisitionPath,
            Sha256 = sha256,
            HasCharacterDeviceFiles = false,
            IsMetamodule = parsed.InstallerHints.IsMetamodule,
            HasMetaInstallScript = parsed.InstallerHints.HasMetaInstallScript,
            RequiresRebootBeforeNextInstall = parsed.InstallerHints.RequiresRebootBeforeNextInstall,
            Warnings = warnings
        };

        manifest.Modules[existingIndex] = updated;
        manifest.UpdatedUtc = DateTimeOffset.UtcNow;

        var manifestPath = Path.Combine(dir, "manifest.json");
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions), ct).ConfigureAwait(false);
        return updated;
    }

    public async Task<LibraryModuleEntry> UpdateModuleFromDeviceAsync(
        string serial,
        string libraryName,
        ModuleInfo deviceModule,
        string? root = null,
        CancellationToken ct = default)
    {
        if (_packager is null)
            throw new InvalidOperationException("LibraryStore has no packager.");

        var dir = LibraryDir(libraryName, root);
        var modulesDir = Path.Combine(dir, "modules");
        Directory.CreateDirectory(modulesDir);

        var manifest = Load(libraryName, root);
        var existingIndex = manifest.Modules.FindIndex(m =>
            string.Equals(m.Id, deviceModule.Id, StringComparison.OrdinalIgnoreCase));
        if (existingIndex < 0)
            throw new InvalidOperationException($"Module '{deviceModule.Id}' not found in library '{libraryName}'.");

        var zipPath = Path.Combine(modulesDir, $"{deviceModule.Id}.zip");
        var packaged = await _packager.AcquireLibraryZipAsync(serial, deviceModule, zipPath, ct).ConfigureAwait(false);
        var fi = new FileInfo(packaged.ZipPath);
        var hints = ModuleInstallerProbe.InspectZip(zipPath);
        var warnings = packaged.Warnings.ToList();
        if (hints.UserWarning is { } warn && !warnings.Contains(warn))
            warnings.Add(warn);

        var (bannerRelative, iconRelative) = await SaveMediaFilesAsync(
            deviceModule,
            modulesDir,
            serial,
            zipPath,
            ct).ConfigureAwait(false);

        var existing = manifest.Modules[existingIndex];
        var updated = new LibraryModuleEntry
        {
            Id = deviceModule.Id,
            Name = deviceModule.Name,
            Version = deviceModule.Version,
            VersionCode = deviceModule.VersionCode,
            Author = deviceModule.Author,
            Description = deviceModule.Description,
            UpdateJson = deviceModule.UpdateJson,
            SourceHost = deviceModule.SourceHost,
            RepositoryUrl = deviceModule.RepositoryUrl,
            BannerUrl = deviceModule.BannerUrl,
            WebuiIcon = deviceModule.WebuiIcon,
            BannerRelativePath = bannerRelative ?? existing.BannerRelativePath,
            IconRelativePath = iconRelative ?? existing.IconRelativePath,
            SizeBytes = fi.Exists ? fi.Length : deviceModule.SizeBytes,
            Enabled = deviceModule.Enabled,
            PendingRemove = deviceModule.PendingRemove,
            PendingUpdate = deviceModule.PendingUpdate,
            ZipRelativePath = Path.Combine("modules", $"{deviceModule.Id}.zip").Replace('\\', '/'),
            Origin = packaged.Origin == ZipOrigin.Original ? "original" : "reconstructed",
            AcquisitionPath = packaged.AcquisitionPath,
            Sha256 = packaged.Sha256,
            HasCharacterDeviceFiles = deviceModule.HasCharacterDeviceFiles,
            IsMetamodule = hints.IsMetamodule || deviceModule.IsMetamodule,
            HasMetaInstallScript = hints.HasMetaInstallScript || deviceModule.HasMetaInstallScript,
            RequiresRebootBeforeNextInstall = hints.RequiresRebootBeforeNextInstall || deviceModule.RequiresRebootBeforeNextInstall,
            Warnings = warnings
        };

        manifest.Modules[existingIndex] = updated;
        manifest.UpdatedUtc = DateTimeOffset.UtcNow;

        var manifestPath = Path.Combine(dir, "manifest.json");
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions), ct).ConfigureAwait(false);
        return updated;
    }

    private async Task<(string? BannerRelative, string? IconRelative)> SaveMediaFilesAsync(
        ModuleInfo module,
        string modulesDir,
        string? serial,
        string zipPath,
        CancellationToken ct)
    {
        string? bannerRelative = null;
        string? iconRelative = null;
        try
        {
            var media = await _banners.ResolveMediaAsync(module, serial is not null ? _adb : null, serial, zipPath, ct)
                .ConfigureAwait(false);
            if (media.BannerBytes is { Length: > 0 })
            {
                var ext = GuessImageExtension(module.BannerUrl, media.BannerBytes);
                var bannerName = $"{module.Id}.banner{ext}";
                await File.WriteAllBytesAsync(Path.Combine(modulesDir, bannerName), media.BannerBytes, ct)
                    .ConfigureAwait(false);
                bannerRelative = Path.Combine("modules", bannerName).Replace('\\', '/');
            }

            if (media.IconBytes is { Length: > 0 })
            {
                var ext = GuessImageExtension(module.WebuiIcon, media.IconBytes);
                var iconName = $"{module.Id}.icon{ext}";
                await File.WriteAllBytesAsync(Path.Combine(modulesDir, iconName), media.IconBytes, ct)
                    .ConfigureAwait(false);
                iconRelative = Path.Combine("modules", iconName).Replace('\\', '/');
            }
        }
        catch
        {
            // Banner/icon are optional for library cards.
        }

        return (bannerRelative, iconRelative);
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

    public string? GetIconFullPath(string libraryName, LibraryModuleEntry entry, string? root = null)
    {
        if (string.IsNullOrWhiteSpace(entry.IconRelativePath))
            return null;
        var dir = LibraryDir(libraryName, root);
        return Path.Combine(dir, entry.IconRelativePath.Replace('/', Path.DirectorySeparatorChar));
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
