using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Packaging;

public sealed class ModulePackager(AdbClient adb, UpdateJsonFetcher? fetcher = null)
{
    private readonly UpdateJsonFetcher _fetcher = fetcher ?? new UpdateJsonFetcher();
    private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "disable", "remove", "update"
    };

    public async Task<PackagedModule> AcquireLibraryZipAsync(
        string serial,
        ModuleInfo module,
        string destinationZipPath,
        CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var preferOriginal = module.HasCharacterDeviceFiles || !module.HasCustomizeScript || !string.IsNullOrWhiteSpace(module.UpdateJson);

        if (preferOriginal && !string.IsNullOrWhiteSpace(module.UpdateJson))
        {
            var original = await _fetcher.TryFetchOriginalAsync(module, destinationZipPath, ct).ConfigureAwait(false);
            if (original is { Success: true, ZipPath: not null })
            {
                var hash = await Sha256FileAsync(destinationZipPath, ct).ConfigureAwait(false);
                if (module.HasCharacterDeviceFiles)
                    warnings.Add("Installed module had character-device files; original zip used instead of reconstruction.");
                return new PackagedModule(destinationZipPath, ZipOrigin.Original, original.AcquisitionPath, hash, warnings);
            }

            if (original?.Error is not null)
                warnings.Add(original.Error);
        }

        await ReconstructAsync(serial, module, destinationZipPath, warnings, ct).ConfigureAwait(false);
        var reconstructedHash = await Sha256FileAsync(destinationZipPath, ct).ConfigureAwait(false);
        return new PackagedModule(destinationZipPath, ZipOrigin.Reconstructed, "reconstruct:/data/adb/modules/" + module.Id, reconstructedHash, warnings);
    }

    private async Task ReconstructAsync(string serial, ModuleInfo module, string destinationZipPath, List<string> warnings, CancellationToken ct)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "RootModuleVault", "pack", Guid.NewGuid().ToString("N"));
        var localModuleDir = Path.Combine(tempRoot, module.Id);
        Directory.CreateDirectory(localModuleDir);

        try
        {
            var pull = await adb.PullAsync(serial, module.DevicePath, localModuleDir, ct).ConfigureAwait(false);
            if (!pull.Success)
                throw new InvalidOperationException($"Failed to pull {module.DevicePath}: {pull.Stderr}");

            // adb pull into existing dir often creates localModuleDir/<id>/...
            var contentRoot = Directory.Exists(Path.Combine(localModuleDir, module.Id))
                ? Path.Combine(localModuleDir, module.Id)
                : localModuleDir;

            if (module.HasCharacterDeviceFiles)
                warnings.Add("Character-device dummy files cannot be stored in a zip; reconstructed zip may be incomplete unless customize.sh recreates them.");

            Directory.CreateDirectory(Path.GetDirectoryName(destinationZipPath)!);
            if (File.Exists(destinationZipPath))
                File.Delete(destinationZipPath);

            await using (var fs = File.Create(destinationZipPath))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var file in Directory.EnumerateFiles(contentRoot, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(contentRoot, file).Replace('\\', '/');
                    var name = Path.GetFileName(file);
                    if (ExcludedNames.Contains(name))
                        continue;

                    // Skip obvious device nodes that may have been pulled as empty/special
                    var attrs = File.GetAttributes(file);
                    if (attrs.HasFlag(FileAttributes.ReparsePoint))
                    {
                        // Symlinks: store target as a marker file content note (best-effort)
                        warnings.Add($"Symlink preserved as regular file entry where possible: {relative}");
                    }

                    archive.CreateEntryFromFile(file, relative, CompressionLevel.Optimal);
                }
            }
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { /* ignore */ }
        }
    }

    public static async Task<string> Sha256FileAsync(string path, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
            sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
}

public sealed record PackagedModule(
    string ZipPath,
    ZipOrigin Origin,
    string AcquisitionPath,
    string Sha256,
    IReadOnlyList<string> Warnings);
