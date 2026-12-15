using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Adapters;

public sealed class APatchAdapter(AdbClient adb) : IRootManagerAdapter
{
    public RootManagerKind Kind => RootManagerKind.APatch;

    public async Task<bool> DetectAsync(string serial, CancellationToken ct = default)
    {
        var which = await adb.ShellPreferRootAsync(serial, "command -v apd || which apd", ct).ConfigureAwait(false);
        if (which.Stdout.Contains("apd", StringComparison.OrdinalIgnoreCase))
            return true;
        var ver = await adb.ShellPreferRootAsync(serial, "apd -V", ct).ConfigureAwait(false);
        return ver.Success && !string.IsNullOrWhiteSpace(ver.Stdout) && !ver.Stdout.Contains("not found", StringComparison.OrdinalIgnoreCase);
    }

    public Task<IReadOnlyList<ModuleInfo>> ListModulesAsync(string serial, CancellationToken ct = default)
        => ModuleListing.ListFromDeviceAsync(adb, serial, ct);

    public async Task InstallAsync(string serial, string localZipPath, CancellationToken ct = default)
    {
        var remote = $"/data/local/tmp/rmv_{Path.GetFileName(localZipPath)}";
        var push = await adb.PushAsync(serial, localZipPath, remote, ct).ConfigureAwait(false);
        if (!push.Success)
            throw new InvalidOperationException($"adb push failed: {push.Stderr}");
        var install = await adb.ShellPreferRootAsync(serial, $"apd module install \"{remote}\"", ct).ConfigureAwait(false);
        if (!install.Success)
        {
            // Fallback used by some APatch builds
            install = await adb.ShellPreferRootAsync(serial, $"apd module load \"{remote}\"", ct).ConfigureAwait(false);
        }
        await adb.ShellPreferRootAsync(serial, $"rm -f \"{remote}\"", ct).ConfigureAwait(false);
        if (!install.Success)
            throw new InvalidOperationException($"apd install failed: {install.Stdout}\n{install.Stderr}");
    }

    public async Task RemoveAsync(string serial, string moduleId, CancellationToken ct = default)
    {
        var result = await adb.ShellPreferRootAsync(serial, $"apd module uninstall \"{moduleId}\"", ct).ConfigureAwait(false);
        if (!result.Success)
            await ModuleListing.MarkRemoveAsync(adb, serial, moduleId, ct).ConfigureAwait(false);
    }

    public async Task RemoveAllAsync(string serial, CancellationToken ct = default)
    {
        var modules = await ListModulesAsync(serial, ct).ConfigureAwait(false);
        foreach (var m in modules)
            await RemoveAsync(serial, m.Id, ct).ConfigureAwait(false);
    }

    public Task SetDisabledAsync(string serial, string moduleId, bool disabled, CancellationToken ct = default)
        => ModuleListing.SetDisableAsync(adb, serial, moduleId, disabled, ct);
}
