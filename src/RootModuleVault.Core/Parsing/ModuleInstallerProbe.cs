using System.IO.Compression;

namespace RootModuleVault.Core.Parsing;

/// <summary>
/// Detects KernelSU metamodules and installers that force a reboot before further installs.
/// Metamodule markers: module.prop metamodule=1|true, and/or metainstall.sh / metamount.sh.
/// </summary>
public static class ModuleInstallerProbe
{
    public static ModuleInstallerHints FromPropAndMarkers(ModuleProp prop, bool hasMetaInstallScript, bool hasMetaMountScript)
    {
        var isMetamodule = prop.IsMetamodule || hasMetaInstallScript || hasMetaMountScript;
        return new ModuleInstallerHints(
            IsMetamodule: isMetamodule,
            HasMetaInstallScript: hasMetaInstallScript,
            HasMetaMountScript: hasMetaMountScript,
            // After installing/updating a metamodule (esp. with metainstall.sh), KernelSU
            // blocks other module installs until reboot ("A metamodule with custom installer is active").
            RequiresRebootBeforeNextInstall: isMetamodule,
            RequiresRebootToActivate: true);
    }

    public static ModuleInstallerHints InspectZip(string zipPath, ModuleProp? prop = null)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        prop ??= ReadProp(archive);

        var hasMetaInstall = HasEntry(archive, "metainstall.sh");
        var hasMetaMount = HasEntry(archive, "metamount.sh");
        return FromPropAndMarkers(prop, hasMetaInstall, hasMetaMount);
    }

    private static ModuleProp ReadProp(ZipArchive archive)
    {
        var propEntry = archive.Entries.FirstOrDefault(e =>
            e.FullName.Equals("module.prop", StringComparison.OrdinalIgnoreCase) ||
            e.FullName.EndsWith("/module.prop", StringComparison.OrdinalIgnoreCase));
        if (propEntry is null)
            return new ModuleProp();
        using var stream = propEntry.Open();
        using var reader = new StreamReader(stream);
        return ModulePropParser.Parse(reader.ReadToEnd());
    }

    private static bool HasEntry(ZipArchive archive, string fileName)
        => archive.Entries.Any(e =>
            Path.GetFileName(e.FullName.TrimEnd('/')).Equals(fileName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when KernelSU blocked an install because a metamodule with custom installer
    /// is pending ("A metamodule with custom installer is active" / reboot required).
    /// </summary>
    public static bool IsMetamoduleBlocked(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;
        return message.Contains("A metamodule with custom installer is active", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Metamodule installation blocked", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Reboot to apply changes first", StringComparison.OrdinalIgnoreCase)
               || (message.Contains("metamodule", StringComparison.OrdinalIgnoreCase)
                   && message.Contains("blocked", StringComparison.OrdinalIgnoreCase));
    }
}

public readonly record struct ModuleInstallerHints(
    bool IsMetamodule,
    bool HasMetaInstallScript,
    bool HasMetaMountScript,
    bool RequiresRebootBeforeNextInstall,
    bool RequiresRebootToActivate)
{
    public string? UserWarning
    {
        get
        {
            if (IsMetamodule && HasMetaInstallScript)
                return "KernelSU metamodule with custom installer (metainstall.sh). After install, reboot before installing any other modules or KernelSU will block them.";
            if (IsMetamodule)
                return "KernelSU metamodule. After install, reboot before installing other modules.";
            if (RequiresRebootToActivate)
                return "Module install stages until next reboot.";
            return null;
        }
    }
}
