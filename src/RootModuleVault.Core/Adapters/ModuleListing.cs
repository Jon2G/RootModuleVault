using System.Text;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Adapters;

internal static class ModuleListing
{
    public const string ModulesDir = "/data/adb/modules";
    public const string ModulesUpdateDir = "/data/adb/modules_update";

    public static async Task<IReadOnlyList<ModuleInfo>> ListFromDeviceAsync(AdbClient adb, string serial, CancellationToken ct)
    {
        var ls = await adb.ShellPreferRootAsync(serial, $"ls -1 {ModulesDir} 2>/dev/null", ct).ConfigureAwait(false);
        if (!ls.Success && string.IsNullOrWhiteSpace(ls.Stdout))
            return [];

        var updateIds = new HashSet<string>(StringComparer.Ordinal);
        var updateLs = await adb.ShellPreferRootAsync(serial, $"ls -1 {ModulesUpdateDir} 2>/dev/null", ct).ConfigureAwait(false);
        foreach (var line in SplitLines(updateLs.Stdout))
            updateIds.Add(line);

        var modules = new List<ModuleInfo>();
        foreach (var id in SplitLines(ls.Stdout))
        {
            if (string.IsNullOrWhiteSpace(id) || id is "." or "..")
                continue;

            var path = $"{ModulesDir}/{id}";
            var propText = await ReadFileAsync(adb, serial, $"{path}/module.prop", ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(propText))
                continue;

            var prop = ModulePropParser.Parse(propText);
            var disabled = await FileExistsAsync(adb, serial, $"{path}/disable", ct).ConfigureAwait(false);
            var pendingRemove = await FileExistsAsync(adb, serial, $"{path}/remove", ct).ConfigureAwait(false);
            var hasCustomize = await FileExistsAsync(adb, serial, $"{path}/customize.sh", ct).ConfigureAwait(false);
            var hasMetaInstall = await FileExistsAsync(adb, serial, $"{path}/metainstall.sh", ct).ConfigureAwait(false);
            var hasMetaMount = await FileExistsAsync(adb, serial, $"{path}/metamount.sh", ct).ConfigureAwait(false);
            var hasCharDev = await HasCharacterDevicesAsync(adb, serial, path, ct).ConfigureAwait(false);
            var size = await DirSizeAsync(adb, serial, path, ct).ConfigureAwait(false);
            var hints = ModuleInstallerProbe.FromPropAndMarkers(prop, hasMetaInstall, hasMetaMount);

            string? sourceHost = null;
            if (!string.IsNullOrWhiteSpace(prop.UpdateJson) && Uri.TryCreate(prop.UpdateJson, UriKind.Absolute, out var uri))
                sourceHost = uri.Host;

            modules.Add(new ModuleInfo
            {
                Id = prop.Id.Length > 0 ? prop.Id : id,
                Name = prop.Name.Length > 0 ? prop.Name : id,
                Version = prop.Version,
                VersionCode = prop.VersionCode,
                Author = prop.Author,
                Description = prop.Description,
                UpdateJson = prop.UpdateJson,
                SourceHost = sourceHost,
                RepositoryUrl = prop.Repository,
                BannerUrl = prop.Banner,
                WebuiIcon = prop.WebuiIcon,
                SizeBytes = size,
                DevicePath = path,
                Enabled = !disabled,
                PendingRemove = pendingRemove,
                PendingUpdate = updateIds.Contains(id),
                HasCharacterDeviceFiles = hasCharDev,
                HasCustomizeScript = hasCustomize,
                IsMetamodule = hints.IsMetamodule,
                HasMetaInstallScript = hints.HasMetaInstallScript,
                RequiresRebootBeforeNextInstall = hints.RequiresRebootBeforeNextInstall
            });
        }

        return modules;
    }

    public static async Task MarkRemoveAsync(AdbClient adb, string serial, string moduleId, CancellationToken ct)
    {
        var path = $"{ModulesDir}/{moduleId}/remove";
        await adb.ShellPreferRootAsync(serial, $"touch \"{path}\"", ct).ConfigureAwait(false);
    }

    public static async Task SetDisableAsync(AdbClient adb, string serial, string moduleId, bool disabled, CancellationToken ct)
    {
        var path = $"{ModulesDir}/{moduleId}/disable";
        if (disabled)
            await adb.ShellPreferRootAsync(serial, $"touch \"{path}\"", ct).ConfigureAwait(false);
        else
            await adb.ShellPreferRootAsync(serial, $"rm -f \"{path}\"", ct).ConfigureAwait(false);
    }

    private static async Task<string?> ReadFileAsync(AdbClient adb, string serial, string remotePath, CancellationToken ct)
    {
        var result = await adb.ShellPreferRootAsync(serial, $"cat \"{remotePath}\" 2>/dev/null", ct).ConfigureAwait(false);
        return result.Success || !string.IsNullOrWhiteSpace(result.Stdout) ? result.Stdout : null;
    }

    private static async Task<bool> FileExistsAsync(AdbClient adb, string serial, string remotePath, CancellationToken ct)
    {
        var result = await adb.ShellPreferRootAsync(serial, $"test -e \"{remotePath}\" && echo yes || echo no", ct).ConfigureAwait(false);
        return result.Stdout.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> HasCharacterDevicesAsync(AdbClient adb, string serial, string remoteDir, CancellationToken ct)
    {
        var result = await adb.ShellPreferRootAsync(serial, $"find \"{remoteDir}\" -type c 2>/dev/null | head -n 1", ct).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(result.Stdout);
    }

    private static async Task<long?> DirSizeAsync(AdbClient adb, string serial, string remoteDir, CancellationToken ct)
    {
        var result = await adb.ShellPreferRootAsync(serial, $"du -sb \"{remoteDir}\" 2>/dev/null | awk '{{print $1}}'", ct).ConfigureAwait(false);
        return long.TryParse(result.Stdout.Trim(), out var size) ? size : null;
    }

    private static IEnumerable<string> SplitLines(string text)
        => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
