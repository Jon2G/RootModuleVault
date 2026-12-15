namespace RootModuleVault.Core.Parsing;

public sealed class ModuleProp
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public int? VersionCode { get; init; }
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string? UpdateJson { get; init; }
    /// <summary>Optional explicit repository/source/homepage URL from module.prop.</summary>
    public string? Repository { get; init; }
    /// <summary>Card banner: local filename or https URL (e.g. Meow Zygisk).</summary>
    public string? Banner { get; init; }
    /// <summary>Optional WebUI / shortcut icon filename (e.g. shortcut.png).</summary>
    public string? WebuiIcon { get; init; }
    /// <summary>KernelSU metamodule flag from module.prop (metamodule=1|true).</summary>
    public bool IsMetamodule { get; init; }
}

public static class ModulePropParser
{
    public static ModuleProp Parse(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }

        int? versionCode = null;
        if (map.TryGetValue("versionCode", out var vc) && int.TryParse(vc, out var parsed))
            versionCode = parsed;

        map.TryGetValue("id", out var id);
        map.TryGetValue("name", out var name);
        map.TryGetValue("version", out var version);
        map.TryGetValue("author", out var author);
        map.TryGetValue("description", out var description);
        map.TryGetValue("updateJson", out var updateJson);
        map.TryGetValue("banner", out var banner);
        map.TryGetValue("webuiIcon", out var webuiIcon);
        var repository = FirstNonEmpty(map, "repository", "repo", "source", "homepage");

        var isMetamodule = false;
        if (map.TryGetValue("metamodule", out var metaRaw))
        {
            isMetamodule = metaRaw.Equals("1", StringComparison.OrdinalIgnoreCase)
                           || metaRaw.Equals("true", StringComparison.OrdinalIgnoreCase)
                           || metaRaw.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }

        return new ModuleProp
        {
            Id = id ?? "",
            Name = name ?? "",
            Version = version ?? "",
            VersionCode = versionCode,
            Author = author ?? "",
            Description = description ?? "",
            UpdateJson = string.IsNullOrWhiteSpace(updateJson) ? null : updateJson,
            Repository = repository,
            Banner = string.IsNullOrWhiteSpace(banner) ? null : banner,
            WebuiIcon = string.IsNullOrWhiteSpace(webuiIcon) ? null : webuiIcon,
            IsMetamodule = isMetamodule
        };
    }

    private static string? FirstNonEmpty(Dictionary<string, string> map, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }

        return null;
    }
}
