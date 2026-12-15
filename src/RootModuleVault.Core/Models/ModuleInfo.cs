namespace RootModuleVault.Core.Models;

public sealed class ModuleInfo
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public int? VersionCode { get; init; }
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string? UpdateJson { get; init; }
    public string? SourceHost { get; init; }
    /// <summary>Optional explicit source repository URL from module.prop.</summary>
    public string? RepositoryUrl { get; init; }
    /// <summary>module.prop banner= value (https URL or local filename).</summary>
    public string? BannerUrl { get; init; }
    /// <summary>module.prop webuiIcon= (e.g. shortcut.png).</summary>
    public string? WebuiIcon { get; init; }
    public long? SizeBytes { get; init; }
    public string DevicePath { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public bool PendingRemove { get; init; }
    public bool PendingUpdate { get; init; }
    public bool HasCharacterDeviceFiles { get; init; }
    public bool HasCustomizeScript { get; init; } = true;
    /// <summary>KernelSU metamodule (module.prop metamodule=… and/or metainstall.sh).</summary>
    public bool IsMetamodule { get; init; }
    public bool HasMetaInstallScript { get; init; }
    /// <summary>
    /// After installing this module, further installs may be blocked until reboot
    /// (KernelSU: "A metamodule with custom installer is active").
    /// </summary>
    public bool RequiresRebootBeforeNextInstall { get; init; }
    public byte[]? BannerBytes { get; init; }
    public byte[]? IconBytes { get; init; }

    public string DisplayState
    {
        get
        {
            if (PendingRemove) return "pending remove";
            if (PendingUpdate) return "updated";
            var baseState = Enabled ? "enabled" : "disabled";
            if (IsMetamodule) return $"{baseState} · metamodule";
            return baseState;
        }
    }
}
