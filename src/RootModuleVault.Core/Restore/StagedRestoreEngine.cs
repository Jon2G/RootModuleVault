using RootModuleVault.Core.Adapters;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Library;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Restore;

public sealed class StagedRestoreEngine(AdbClient adb, LibraryStore libraryStore)
{
    public async Task RemoveAllWithRebootCheckpointAsync(
        string serial,
        IRootManagerAdapter adapter,
        Func<string, Task<bool>> confirmRebootAsync,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report("Removing all modules...");
        await adapter.RemoveAllAsync(serial, ct).ConfigureAwait(false);
        progress?.Report("Remove-all marked. Reboot required before restore.");
        var ok = await confirmRebootAsync("Remove-all requires a reboot before restore so pending removals take effect. Reboot now?").ConfigureAwait(false);
        if (!ok)
            throw new InvalidOperationException("Reboot after remove-all was declined. Restore aborted.");
        await RebootAndWaitAsync(serial, progress, ct).ConfigureAwait(false);
    }

    public async Task RestoreAsync(
        string serial,
        IRootManagerAdapter adapter,
        string libraryName,
        int batchSize,
        Func<string, Task<bool>> confirmRebootAsync,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (batchSize != 1 && batchSize != 3 && batchSize != int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be 1, 3, or all.");

        var manifest = libraryStore.Load(libraryName);
        EnrichInstallerHints(libraryName, manifest);

        var ordered = OrderForInstall(manifest.Modules.Where(m => !m.PendingRemove)).ToList();
        if (ordered.Count == 0)
        {
            progress?.Report("Library has no modules to restore.");
            return;
        }

        var metamodules = ordered.Where(m => m.IsMetamodule || m.RequiresRebootBeforeNextInstall).ToList();
        if (metamodules.Count > 0)
        {
            progress?.Report(
                $"Warning: {metamodules.Count} KernelSU metamodule(s) will force a reboot before other installs: "
                + string.Join(", ", metamodules.Select(m => m.Id)));
        }

        var already = (await adapter.ListModulesAsync(serial, ct).ConfigureAwait(false))
            .Where(m => !m.PendingRemove)
            .Select(m => m.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remaining = ordered.Where(m => !already.Contains(m.Id)).ToList();
        if (remaining.Count == 0)
        {
            progress?.Report("All library modules already installed.");
            return;
        }

        progress?.Report($"Skipping {ordered.Count - remaining.Count} already-installed module(s); restoring {remaining.Count}.");
        var batches = BuildBatches(remaining, batchSize);
        var installedSoFar = new HashSet<string>(already, StringComparer.OrdinalIgnoreCase);
        var failedInstalls = new List<string>();
        var batchNumber = 0;

        foreach (var batch in batches)
        {
            ct.ThrowIfCancellationRequested();
            batchNumber++;
            progress?.Report($"Installing batch {batchNumber}/{batches.Count} ({batch.Count} module(s))...");

            foreach (var entry in batch)
            {
                await InstallWithMetamoduleRetryAsync(
                    serial, adapter, libraryName, entry, installedSoFar, failedInstalls,
                    confirmRebootAsync, progress, ct).ConfigureAwait(false);

                // Proactive: after a metamodule install, reboot before the next module.
                if (installedSoFar.Contains(entry.Id) && entry.RequiresRebootBeforeNextInstall)
                {
                    progress?.Report($"{entry.Id} is a metamodule — reboot required before further installs.");
                    var okMeta = await confirmRebootAsync(
                        $"Installed metamodule '{entry.Id}'. KernelSU will block other installs until reboot. Reboot now?").ConfigureAwait(false);
                    if (!okMeta)
                        throw new InvalidOperationException($"Reboot after metamodule '{entry.Id}' was declined.");
                    await RebootAndWaitAsync(serial, progress, ct).ConfigureAwait(false);
                }
            }

            var ok = await confirmRebootAsync(
                $"Batch {batchNumber}/{batches.Count} installed. Reboot to apply, then verify before continuing.").ConfigureAwait(false);
            if (!ok)
                throw new InvalidOperationException("Reboot declined; staged restore stopped.");

            await RebootAndWaitAsync(serial, progress, ct).ConfigureAwait(false);
            await VerifyBatchAsync(serial, adapter, batch, installedSoFar, progress, ct).ConfigureAwait(false);
            progress?.Report($"Batch {batchNumber} verified.");
        }

        if (failedInstalls.Count > 0)
        {
            progress?.Report($"Staged restore finished with {failedInstalls.Count} install failure(s).");
            throw new InvalidOperationException(
                "Some modules failed to install: " + string.Join(" | ", failedInstalls));
        }

        // Restore LSPosed enabled modules / scopes and /data/adb/<id> sidecars after modules are live.
        progress?.Report("Restoring LSPosed configuration and module sidecar data...");
        await libraryStore.RestoreExtrasAsync(serial, libraryName, confirmRebootAsync, progress: progress, ct: ct)
            .ConfigureAwait(false);

        progress?.Report("Staged restore complete.");
    }

    private void EnrichInstallerHints(string libraryName, LibraryManifest manifest)
    {
        foreach (var entry in manifest.Modules)
        {
            if (entry.IsMetamodule && entry.RequiresRebootBeforeNextInstall)
                continue;
            try
            {
                var zip = libraryStore.GetZipFullPath(libraryName, entry);
                if (!File.Exists(zip))
                    continue;
                var hints = ModuleInstallerProbe.InspectZip(zip);
                entry.IsMetamodule |= hints.IsMetamodule;
                entry.HasMetaInstallScript |= hints.HasMetaInstallScript;
                entry.RequiresRebootBeforeNextInstall |= hints.RequiresRebootBeforeNextInstall;
                if (hints.UserWarning is { } warn && !entry.Warnings.Contains(warn))
                    entry.Warnings.Add(warn);
            }
            catch
            {
                // best-effort enrichment for older manifests
            }
        }
    }

    private async Task InstallWithMetamoduleRetryAsync(
        string serial,
        IRootManagerAdapter adapter,
        string libraryName,
        LibraryModuleEntry entry,
        HashSet<string> installedSoFar,
        List<string> failedInstalls,
        Func<string, Task<bool>> confirmRebootAsync,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var zip = libraryStore.GetZipFullPath(libraryName, entry);
        if (!File.Exists(zip))
            throw new FileNotFoundException($"Missing library zip for {entry.Id}", zip);

        if (entry.RequiresRebootBeforeNextInstall || entry.IsMetamodule)
            progress?.Report($"Note: {entry.Id} requires reboot before any subsequent installs.");

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            progress?.Report($"Installing {entry.Id} (attempt {attempt})...");
            try
            {
                await adapter.InstallAsync(serial, zip, ct).ConfigureAwait(false);
                installedSoFar.Add(entry.Id);
                return;
            }
            catch (Exception ex) when (attempt == 1 && ModuleInstallerProbe.IsMetamoduleBlocked(ex.Message))
            {
                progress?.Report("KernelSU: metamodule with custom installer is active / pending — rebooting, then retrying.");
                var ok = await confirmRebootAsync(
                    "KernelSU reported: \"A metamodule with custom installer is active\" (pending changes). Reboot now, then retry this install?").ConfigureAwait(false);
                if (!ok)
                {
                    failedInstalls.Add($"{entry.Id}: {ex.Message}");
                    return;
                }

                await RebootAndWaitAsync(serial, progress, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failedInstalls.Add($"{entry.Id}: {ex.Message}");
                progress?.Report($"Install failed for {entry.Id} (continuing): {ex.Message}");
                return;
            }
        }
    }

    private static async Task VerifyBatchAsync(
        string serial,
        IRootManagerAdapter adapter,
        List<LibraryModuleEntry> batch,
        HashSet<string> installedSoFar,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        foreach (var entry in batch.Where(e => !e.Enabled && installedSoFar.Contains(e.Id)))
        {
            progress?.Report($"Re-applying disabled state for {entry.Id}");
            await adapter.SetDisabledAsync(serial, entry.Id, disabled: true, ct).ConfigureAwait(false);
        }

        progress?.Report("Verifying installed set...");
        var listed = await adapter.ListModulesAsync(serial, ct).ConfigureAwait(false);
        var listedIds = listed.Where(m => !m.PendingRemove).Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = installedSoFar.Where(id => !listedIds.Contains(id)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"Verify-by-relist failed. Missing after reboot: {string.Join(", ", missing)}");

        foreach (var entry in batch.Where(e => !e.Enabled && installedSoFar.Contains(e.Id)))
        {
            var live = listed.FirstOrDefault(m => string.Equals(m.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (live is { Enabled: true })
                throw new InvalidOperationException($"Module {entry.Id} should be disabled but is enabled after restore.");
        }
    }

    internal static List<List<LibraryModuleEntry>> BuildBatches(IReadOnlyList<LibraryModuleEntry> ordered, int batchSize)
    {
        // Metamodules first (already ordered), then zygisk providers, then the rest.
        // Isolate metamodules into their own reboot cycle when other modules follow.
        var meta = ordered.Where(m => m.IsMetamodule || m.RequiresRebootBeforeNextInstall).ToList();
        var providers = ordered.Where(m => !meta.Contains(m) && InstallPriority(m) <= 1).ToList();
        var rest = ordered.Where(m => !meta.Contains(m) && InstallPriority(m) > 1).ToList();
        var batches = new List<List<LibraryModuleEntry>>();

        void AppendChunked(List<LibraryModuleEntry> items)
        {
            if (items.Count == 0) return;
            if (batchSize == int.MaxValue)
            {
                batches.Add(items);
                return;
            }

            for (var i = 0; i < items.Count; i += batchSize)
                batches.Add(items.Skip(i).Take(batchSize).ToList());
        }

        if (meta.Count > 0 && (providers.Count > 0 || rest.Count > 0))
        {
            AppendChunked(meta);
            AppendChunked(providers);
            AppendChunked(rest);
        }
        else if (providers.Count > 0 && rest.Count > 0)
        {
            AppendChunked(providers);
            AppendChunked(rest);
        }
        else
        {
            AppendChunked(ordered.ToList());
        }

        return batches;
    }

    public static IReadOnlyList<LibraryModuleEntry> OrderForInstall(IEnumerable<LibraryModuleEntry> entries)
        => entries
            .OrderBy(InstallPriority)
            .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

    internal static int InstallPriority(LibraryModuleEntry entry)
    {
        if (entry.IsMetamodule || entry.RequiresRebootBeforeNextInstall)
            return -1;
        return InstallPriority(entry.Id);
    }

    internal static int InstallPriority(string id)
    {
        if (id.Contains("rezygisk", StringComparison.OrdinalIgnoreCase)
            || id.Equals("zygisksu", StringComparison.OrdinalIgnoreCase)
            || id.Contains("zygisk-next", StringComparison.OrdinalIgnoreCase)
            || id.Equals("zygisk_next", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (id.Contains("lsposed", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (id.Contains("zygisk", StringComparison.OrdinalIgnoreCase))
            return 2;
        return 10;
    }

    private async Task RebootAndWaitAsync(string serial, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report("Rebooting device...");
        await adb.RebootAsync(serial, ct).ConfigureAwait(false);
        progress?.Report("Waiting for device to return...");
        await adb.WaitForDeviceAsync(serial, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
        // Extra settle time for KernelSU metamodule state after boot.
        await Task.Delay(5000, ct).ConfigureAwait(false);
        progress?.Report("Device online.");
    }
}
