using System.IO.Compression;
using System.Text.Json;
using RootModuleVault.Core.Adb;

namespace RootModuleVault.Core.Extras;

/// <summary>
/// Backs up device-side data that is not inside module zips:
/// - LSPosed/Vector config (/data/adb/lspd) — enabled modules + per-app scopes
/// - Module sidecar dirs (/data/adb/&lt;id&gt;/) — e.g. AfterHours package lists
/// </summary>
public sealed class DeviceExtrasBackup(AdbClient adb)
{
    public const string DeviceLspdDir = "/data/adb/lspd";
    public const string ExtrasRelativeDir = "extras";
    public const string LspdArchiveName = "lspd.zip";
    public const string ModuleDataRelativeDir = "module-data";

    public async Task<DeviceExtrasResult> BackupAsync(
        string serial,
        string libraryDir,
        IReadOnlyList<string> moduleIds,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var extrasDir = Path.Combine(libraryDir, ExtrasRelativeDir);
        Directory.CreateDirectory(extrasDir);
        var warnings = new List<string>();
        string? lspdRelative = null;
        var moduleData = new List<string>();

        progress?.Report("Backing up LSPosed config (enabled modules + target app scopes)...");
        var archivePath = Path.Combine(extrasDir, LspdArchiveName);
        var lspdOk = await TryBackupLiveLspdAsync(serial, archivePath, warnings, progress, ct).ConfigureAwait(false);
        if (!lspdOk)
            lspdOk = await TryBackupMigrateLspdAsync(serial, archivePath, warnings, progress, ct).ConfigureAwait(false);
        if (lspdOk)
        {
            lspdRelative = Path.Combine(ExtrasRelativeDir, LspdArchiveName).Replace('\\', '/');
            progress?.Report($"Saved LSPosed config ({new FileInfo(archivePath).Length} bytes).");
        }
        else
        {
            warnings.Add(
                "No LSPosed config found at /data/adb/lspd (or ksu-migrate fallback). Enabled modules and scopes were not backed up. Open LSPosed once so /data/adb/lspd is created, then re-save.");
            progress?.Report(warnings[^1]);
        }

        var moduleDataRoot = Path.Combine(extrasDir, ModuleDataRelativeDir);
        foreach (var id in moduleIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(id) || id.Contains('/') || id.Contains('\\'))
                continue;

            var remote = $"/data/adb/{id}";
            // Skip the Magisk/KSU module tree itself; only companion dirs at /data/adb/<id>
            if (string.Equals(remote, "/data/adb/modules", StringComparison.OrdinalIgnoreCase))
                continue;

            var exists = await RemoteDirExistsAsync(serial, remote, ct).ConfigureAwait(false);
            if (!exists)
                continue;

            progress?.Report($"Backing up module data {remote}...");
            var localPull = Path.Combine(Path.GetTempPath(), "RootModuleVault", "moddata-pull", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(localPull);
            try
            {
                var pull = await adb.PullAsync(serial, remote, localPull, ct).ConfigureAwait(false);
                if (!pull.Success)
                {
                    warnings.Add($"Failed to pull {remote}: {pull.Stderr}");
                    continue;
                }

                var contentRoot = Directory.Exists(Path.Combine(localPull, id))
                    ? Path.Combine(localPull, id)
                    : localPull;
                var destDir = Path.Combine(moduleDataRoot, id);
                if (Directory.Exists(destDir))
                    Directory.Delete(destDir, true);
                CopyDirectory(contentRoot, destDir);
                var rel = Path.Combine(ExtrasRelativeDir, ModuleDataRelativeDir, id).Replace('\\', '/');
                moduleData.Add(rel);
            }
            finally
            {
                try { Directory.Delete(localPull, true); } catch { /* ignore */ }
            }
        }

        var meta = new DeviceExtrasManifest
        {
            LspdArchiveRelativePath = lspdRelative,
            ModuleDataRelativePaths = moduleData,
            Warnings = warnings,
            CapturedUtc = DateTimeOffset.UtcNow
        };
        var metaPath = Path.Combine(extrasDir, "extras.json");
        await File.WriteAllTextAsync(metaPath, JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }), ct)
            .ConfigureAwait(false);

        return new DeviceExtrasResult(meta, warnings);
    }

    public async Task RestoreAsync(
        string serial,
        string libraryDir,
        Func<string, Task<bool>> confirmRebootAsync,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var extrasDir = Path.Combine(libraryDir, ExtrasRelativeDir);
        var metaPath = Path.Combine(extrasDir, "extras.json");
        if (!File.Exists(metaPath))
        {
            progress?.Report("No extras/ in library — skipping LSPosed/module-data restore.");
            return;
        }

        var meta = JsonSerializer.Deserialize<DeviceExtrasManifest>(await File.ReadAllTextAsync(metaPath, ct).ConfigureAwait(false))
                   ?? new DeviceExtrasManifest();

        var restoredSomething = false;

        if (!string.IsNullOrWhiteSpace(meta.LspdArchiveRelativePath))
        {
            var archive = Path.Combine(libraryDir, meta.LspdArchiveRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(archive))
            {
                progress?.Report("Restoring LSPosed config (enabled modules + app scopes)...");
                await RestoreLspdAsync(serial, archive, ct).ConfigureAwait(false);
                restoredSomething = true;
            }
            else
            {
                progress?.Report($"Missing LSPosed archive: {meta.LspdArchiveRelativePath}");
            }
        }
        else
        {
            progress?.Report("Library has no LSPosed config archive.");
        }

        foreach (var rel in meta.ModuleDataRelativePaths)
        {
            ct.ThrowIfCancellationRequested();
            var localDir = Path.Combine(libraryDir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(localDir))
                continue;
            var id = Path.GetFileName(localDir.TrimEnd(Path.DirectorySeparatorChar, '/'));
            if (string.IsNullOrWhiteSpace(id))
                continue;

            progress?.Report($"Restoring module data /data/adb/{id}...");
            await PushDirectoryAsync(serial, localDir, $"/data/adb/{id}", ct).ConfigureAwait(false);
            restoredSomething = true;
        }

        if (!restoredSomething)
            return;

        var ok = await confirmRebootAsync(
            "LSPosed scopes / module data were restored. Reboot so LSPosed reloads enabled modules and target apps?").ConfigureAwait(false);
        if (ok)
        {
            progress?.Report("Rebooting after extras restore...");
            await adb.RebootAsync(serial, ct).ConfigureAwait(false);
            await adb.WaitForDeviceAsync(serial, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
            await Task.Delay(5000, ct).ConfigureAwait(false);
        }
    }

    private async Task<bool> TryBackupLiveLspdAsync(
        string serial,
        string archivePath,
        List<string> warnings,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        if (!await RemoteDirExistsAsync(serial, DeviceLspdDir, ct).ConfigureAwait(false))
            return false;

        var localLspdPull = Path.Combine(Path.GetTempPath(), "RootModuleVault", "lspd-pull", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(localLspdPull);
        try
        {
            var pull = await adb.PullAsync(serial, DeviceLspdDir, localLspdPull, ct).ConfigureAwait(false);
            if (!pull.Success)
            {
                warnings.Add($"Failed to pull {DeviceLspdDir}: {pull.Stderr}");
                return false;
            }

            var contentRoot = Directory.Exists(Path.Combine(localLspdPull, "lspd"))
                ? Path.Combine(localLspdPull, "lspd")
                : localLspdPull;
            if (File.Exists(archivePath))
                File.Delete(archivePath);
            ZipFile.CreateFromDirectory(contentRoot, archivePath, CompressionLevel.Optimal, includeBaseDirectory: false);
            return File.Exists(archivePath);
        }
        finally
        {
            try { Directory.Delete(localLspdPull, true); } catch { /* ignore */ }
        }
    }

    private async Task<bool> TryBackupMigrateLspdAsync(
        string serial,
        string archivePath,
        List<string> warnings,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        // Some KernelSU migrations leave a tar of lspd/config/modules_config.db
        const string migrateTar = "/data/adb/ksu-migrate/lspd.tar.applied";
        var exists = await adb.ShellPreferRootAsync(serial, $"test -f \"{migrateTar}\" && echo yes || echo no", ct)
            .ConfigureAwait(false);
        if (!exists.Stdout.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase))
            return false;

        progress?.Report("Live /data/adb/lspd missing — using ksu-migrate/lspd.tar.applied fallback...");
        var remoteExtract = $"/data/local/tmp/rmv-lspd-{Guid.NewGuid():N}";
        var work = Path.Combine(Path.GetTempPath(), "RootModuleVault", "lspd-migrate", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            await adb.ShellPreferRootAsync(serial, $"rm -rf \"{remoteExtract}\"; mkdir -p \"{remoteExtract}\"", ct)
                .ConfigureAwait(false);
            var extract = await adb.ShellPreferRootAsync(
                serial, $"tar -xf \"{migrateTar}\" -C \"{remoteExtract}\" && echo ok", ct).ConfigureAwait(false);
            if (!extract.Stdout.Contains("ok", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"Failed to extract {migrateTar}: {extract.Stderr}");
                return false;
            }

            var pull = await adb.PullAsync(serial, remoteExtract, work, ct).ConfigureAwait(false);
            if (!pull.Success)
            {
                warnings.Add($"Failed to pull extracted LSPosed migrate data: {pull.Stderr}");
                return false;
            }

            var pulledRoot = Directory.Exists(Path.Combine(work, Path.GetFileName(remoteExtract)))
                ? Path.Combine(work, Path.GetFileName(remoteExtract))
                : work;
            var contentRoot = Directory.Exists(Path.Combine(pulledRoot, "lspd"))
                ? Path.Combine(pulledRoot, "lspd")
                : pulledRoot;
            if (File.Exists(archivePath))
                File.Delete(archivePath);
            ZipFile.CreateFromDirectory(contentRoot, archivePath, CompressionLevel.Optimal, includeBaseDirectory: false);
            warnings.Add("LSPosed config taken from ksu-migrate fallback (live /data/adb/lspd was missing).");
            return File.Exists(archivePath);
        }
        catch (Exception ex)
        {
            warnings.Add($"ksu-migrate LSPosed fallback failed: {ex.Message}");
            return false;
        }
        finally
        {
            try { await adb.ShellPreferRootAsync(serial, $"rm -rf \"{remoteExtract}\"", ct).ConfigureAwait(false); } catch { /* ignore */ }
            try { Directory.Delete(work, true); } catch { /* ignore */ }
        }
    }

    private async Task RestoreLspdAsync(string serial, string localZipPath, CancellationToken ct)
    {
        var extract = Path.Combine(Path.GetTempPath(), "RootModuleVault", "lspd-restore", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extract);
        try
        {
            ZipFile.ExtractToDirectory(localZipPath, extract);
            // Ensure remote parent exists; wipe previous config so we don't merge stale rows incorrectly
            await adb.ShellPreferRootAsync(serial, $"rm -rf {DeviceLspdDir}", ct).ConfigureAwait(false);
            await adb.ShellPreferRootAsync(serial, $"mkdir -p {DeviceLspdDir}", ct).ConfigureAwait(false);
            await PushDirectoryAsync(serial, extract, DeviceLspdDir, ct).ConfigureAwait(false);
            await adb.ShellPreferRootAsync(serial, $"chmod -R 700 {DeviceLspdDir}; chown -R root:root {DeviceLspdDir}", ct)
                .ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(extract, true); } catch { /* ignore */ }
        }
    }

    private async Task PushDirectoryAsync(string serial, string localDir, string remoteDir, CancellationToken ct)
    {
        await adb.ShellPreferRootAsync(serial, $"mkdir -p \"{remoteDir}\"", ct).ConfigureAwait(false);
        // adb push of a directory places contents under remoteDir
        var push = await adb.PushAsync(serial, localDir, remoteDir, ct).ConfigureAwait(false);
        if (!push.Success)
            throw new InvalidOperationException($"adb push {localDir} -> {remoteDir} failed: {push.Stderr}");
        await adb.ShellPreferRootAsync(serial, $"chmod -R 755 \"{remoteDir}\"; chown -R root:root \"{remoteDir}\"", ct)
            .ConfigureAwait(false);
    }

    private async Task<bool> RemoteDirExistsAsync(string serial, string remotePath, CancellationToken ct)
    {
        var result = await adb.ShellPreferRootAsync(serial, $"test -d \"{remotePath}\" && echo yes || echo no", ct)
            .ConfigureAwait(false);
        return result.Stdout.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var target = Path.Combine(dest, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}

public sealed class DeviceExtrasManifest
{
    public string? LspdArchiveRelativePath { get; set; }
    public List<string> ModuleDataRelativePaths { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public DateTimeOffset CapturedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record DeviceExtrasResult(DeviceExtrasManifest Manifest, IReadOnlyList<string> Warnings);
