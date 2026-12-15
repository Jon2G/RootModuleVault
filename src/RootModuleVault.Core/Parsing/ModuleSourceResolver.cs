using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Parsing;

/// <summary>
/// Derives a safe, browsable <c>http</c>/<c>https</c> source repository URL from module metadata
/// and fetched <c>updateJson</c> links (GitHub, jsDelivr <c>/gh/</c>, GitLab, Codeberg).
/// </summary>
public static class ModuleSourceResolver
{
    public static string? Resolve(
        ModuleInfo module,
        string? remoteZipUrl = null,
        string? remoteChangelogUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(module.RepositoryUrl))
        {
            var normalizedExplicit = TryExtractRepositoryUrl(module.RepositoryUrl);
            if (normalizedExplicit is not null)
                return normalizedExplicit;

            if (TryValidateHttpUrl(module.RepositoryUrl, out var safeExplicit))
                return safeExplicit;
        }

        return TryExtractRepositoryUrl(module.UpdateJson)
               ?? TryExtractRepositoryUrl(remoteZipUrl)
               ?? TryExtractRepositoryUrl(remoteChangelogUrl)
               ?? TryExtractRepositoryUrl(module.BannerUrl);
    }

    public static string? TryExtractRepositoryUrl(string? rawUrl)
    {
        if (!TryParseHttpUri(rawUrl, out var uri))
            return null;

        var host = uri.Host.ToLowerInvariant();
        var segments = uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (host == "raw.githubusercontent.com" && segments.Length >= 2)
            return BuildRepoUrl("github.com", segments[0], segments[1]);

        if (host is "github.com" or "www.github.com" && segments.Length >= 2)
            return BuildRepoUrl("github.com", segments[0], StripGitSuffix(segments[1]));

        if (host.EndsWith(".jsdelivr.net", StringComparison.Ordinal)
            && segments.Length >= 3
            && segments[0].Equals("gh", StringComparison.OrdinalIgnoreCase))
        {
            var repo = segments[2];
            var atIndex = repo.IndexOf('@');
            if (atIndex > 0)
                repo = repo[..atIndex];
            return BuildRepoUrl("github.com", segments[1], StripGitSuffix(repo));
        }

        if (host is "gitlab.com" or "www.gitlab.com" && segments.Length >= 2)
            return BuildRepoUrl("gitlab.com", segments[0], StripGitSuffix(segments[1]));

        if (host is "codeberg.org" or "www.codeberg.org" && segments.Length >= 2)
            return BuildRepoUrl("codeberg.org", segments[0], StripGitSuffix(segments[1]));

        return null;
    }

    public static bool TryValidateHttpUrl(string? rawUrl, out string? safeUrl)
    {
        if (TryParseHttpUri(rawUrl, out var uri))
        {
            safeUrl = uri.AbsoluteUri;
            return true;
        }

        safeUrl = null;
        return false;
    }

    private static bool TryParseHttpUri(string? rawUrl, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(rawUrl))
            return false;

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var parsed))
            return false;

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
            return false;

        uri = parsed;
        return true;
    }

    private static string? BuildRepoUrl(string host, string owner, string repo)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
            return null;

        return $"https://{host}/{owner}/{repo}";
    }

    private static string StripGitSuffix(string repo)
        => repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && repo.Length > 4
            ? repo[..^4]
            : repo;
}
