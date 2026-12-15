using System.Text.Json.Serialization;

namespace RootModuleVault.Core.Models;

public sealed class LibraryManifest
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("name")]
    public string Name { get; set; } = "default";

    [JsonPropertyName("createdUtc")]
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("updatedUtc")]
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("modules")]
    public List<LibraryModuleEntry> Modules { get; set; } = [];

    /// <summary>LSPosed scopes + /data/adb/&lt;id&gt; sidecar data captured with the library.</summary>
    [JsonPropertyName("extras")]
    public LibraryExtrasInfo? Extras { get; set; }
}

public sealed class LibraryExtrasInfo
{
    [JsonPropertyName("lspdArchive")]
    public string? LspdArchive { get; set; }

    [JsonPropertyName("moduleData")]
    public List<string> ModuleData { get; set; } = [];

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = [];

    [JsonPropertyName("capturedUtc")]
    public DateTimeOffset? CapturedUtc { get; set; }
}

public sealed class LibraryModuleEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("versionCode")]
    public int? VersionCode { get; set; }

    [JsonPropertyName("author")]
    public string Author { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("updateJson")]
    public string? UpdateJson { get; set; }

    [JsonPropertyName("sourceHost")]
    public string? SourceHost { get; set; }

    [JsonPropertyName("repositoryUrl")]
    public string? RepositoryUrl { get; set; }

    /// <summary>module.prop banner= (https URL or local filename).</summary>
    [JsonPropertyName("bannerUrl")]
    public string? BannerUrl { get; set; }

    [JsonPropertyName("webuiIcon")]
    public string? WebuiIcon { get; set; }

    /// <summary>Cached banner image under the library folder, e.g. modules/id.banner.jpg.</summary>
    [JsonPropertyName("bannerRelativePath")]
    public string? BannerRelativePath { get; set; }

    /// <summary>Cached icon image under the library folder, e.g. modules/id.icon.png.</summary>
    [JsonPropertyName("iconRelativePath")]
    public string? IconRelativePath { get; set; }

    [JsonPropertyName("sizeBytes")]
    public long? SizeBytes { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("pendingRemove")]
    public bool PendingRemove { get; set; }

    [JsonPropertyName("pendingUpdate")]
    public bool PendingUpdate { get; set; }

    [JsonPropertyName("zipRelativePath")]
    public string ZipRelativePath { get; set; } = "";

    [JsonPropertyName("origin")]
    public string Origin { get; set; } = "reconstructed";

    [JsonPropertyName("acquisitionPath")]
    public string AcquisitionPath { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    [JsonPropertyName("hasCharacterDeviceFiles")]
    public bool HasCharacterDeviceFiles { get; set; }

    [JsonPropertyName("isMetamodule")]
    public bool IsMetamodule { get; set; }

    [JsonPropertyName("hasMetaInstallScript")]
    public bool HasMetaInstallScript { get; set; }

    [JsonPropertyName("requiresRebootBeforeNextInstall")]
    public bool RequiresRebootBeforeNextInstall { get; set; }

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = [];
}
