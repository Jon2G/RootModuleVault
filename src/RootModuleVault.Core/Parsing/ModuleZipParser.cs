using System.IO.Compression;
using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Parsing;

public sealed class ModuleZipParser
{
    public ParsedModuleZip Parse(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var propEntry = archive.Entries.FirstOrDefault(e =>
            e.FullName.Equals("module.prop", StringComparison.OrdinalIgnoreCase) ||
            e.FullName.EndsWith("/module.prop", StringComparison.OrdinalIgnoreCase));

        if (propEntry is null)
            throw new InvalidOperationException($"module.prop not found in {zipPath}");

        using var propStream = propEntry.Open();
        using var reader = new StreamReader(propStream);
        var prop = ModulePropParser.Parse(reader.ReadToEnd());

        byte[]? banner = TryReadNamedImage(archive, "banner.png", "banner.jpg", "banner.jpeg", "banner.webp");
        if (banner is null && !string.IsNullOrWhiteSpace(prop.Banner)
            && !Uri.TryCreate(prop.Banner, UriKind.Absolute, out _))
        {
            banner = TryReadNamedImage(archive, Path.GetFileName(prop.Banner));
        }

        if (banner is null && !string.IsNullOrWhiteSpace(prop.WebuiIcon))
            banner = TryReadNamedImage(archive, Path.GetFileName(prop.WebuiIcon));

        string? sourceHost = null;
        if (!string.IsNullOrWhiteSpace(prop.UpdateJson) && Uri.TryCreate(prop.UpdateJson, UriKind.Absolute, out var uri))
            sourceHost = uri.Host;

        var hints = ModuleInstallerProbe.InspectZip(zipPath, prop);
        var info = new FileInfo(zipPath);
        return new ParsedModuleZip
        {
            Prop = prop,
            BannerBytes = banner,
            SizeBytes = info.Length,
            SourceHost = sourceHost,
            InstallerHints = hints,
            Module = new ModuleInfo
            {
                Id = prop.Id,
                Name = string.IsNullOrWhiteSpace(prop.Name) ? prop.Id : prop.Name,
                Version = prop.Version,
                VersionCode = prop.VersionCode,
                Author = prop.Author,
                Description = prop.Description,
                UpdateJson = prop.UpdateJson,
                SourceHost = sourceHost,
                RepositoryUrl = prop.Repository,
                BannerUrl = prop.Banner,
                WebuiIcon = prop.WebuiIcon,
                SizeBytes = info.Length,
                BannerBytes = banner,
                Enabled = true,
                IsMetamodule = hints.IsMetamodule,
                HasMetaInstallScript = hints.HasMetaInstallScript,
                RequiresRebootBeforeNextInstall = hints.RequiresRebootBeforeNextInstall
            }
        };
    }

    private static byte[]? TryReadNamedImage(ZipArchive archive, params string[] names)
    {
        foreach (var want in names)
        {
            if (string.IsNullOrWhiteSpace(want))
                continue;
            var bannerEntry = archive.Entries.FirstOrDefault(e =>
                Path.GetFileName(e.FullName).Equals(want, StringComparison.OrdinalIgnoreCase));
            if (bannerEntry is null || bannerEntry.Length == 0)
                continue;
            using var bs = bannerEntry.Open();
            using var ms = new MemoryStream();
            bs.CopyTo(ms);
            return ms.ToArray();
        }

        return null;
    }
}

public sealed class ParsedModuleZip
{
    public required ModuleProp Prop { get; init; }
    public required ModuleInfo Module { get; init; }
    public byte[]? BannerBytes { get; init; }
    public long SizeBytes { get; init; }
    public string? SourceHost { get; init; }
    public ModuleInstallerHints InstallerHints { get; init; }
}
