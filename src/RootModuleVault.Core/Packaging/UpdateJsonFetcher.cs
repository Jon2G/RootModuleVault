using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Packaging;

public sealed class UpdateJsonFetcher(HttpClient? httpClient = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private readonly HttpClient _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    private readonly ModuleZipParser _parser = new();
    private readonly ConcurrentDictionary<string, RemoteModuleUpdate> _cache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<RemoteModuleUpdate?> CheckUpdateAsync(
        string? updateJsonUrl,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(updateJsonUrl))
            return null;

        var url = updateJsonUrl.Trim();
        if (!forceRefresh && _cache.TryGetValue(url, out var cached))
            return cached;

        RemoteModuleUpdate result;
        try
        {
            var payload = await _http.GetFromJsonAsync<UpdateJsonPayload>(url, JsonOptions, ct).ConfigureAwait(false);
            if (payload is null)
            {
                result = new RemoteModuleUpdate(url, null, null, null, null, "Empty updateJson response.");
            }
            else
            {
                result = new RemoteModuleUpdate(
                    url,
                    string.IsNullOrWhiteSpace(payload.Version) ? null : payload.Version.Trim(),
                    payload.VersionCode,
                    string.IsNullOrWhiteSpace(payload.ZipUrl) ? null : payload.ZipUrl.Trim(),
                    string.IsNullOrWhiteSpace(payload.Changelog) ? null : payload.Changelog.Trim(),
                    null);
            }
        }
        catch (Exception ex)
        {
            result = new RemoteModuleUpdate(url, null, null, null, null, $"Failed to fetch updateJson: {ex.Message}");
        }

        // Only cache successful responses so transient network failures can recover on next pass.
        if (result.Error is null)
            _cache[url] = result;

        return result;
    }

    public async Task<OriginalZipResult> DownloadLatestZipAsync(
        string expectedModuleId,
        string zipUrl,
        string destinationZipPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(zipUrl))
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", "updateJson missing zipUrl");

        var destDir = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrWhiteSpace(destDir))
            Directory.CreateDirectory(destDir);

        var tempPath = Path.Combine(
            destDir ?? Path.GetTempPath(),
            $".{Path.GetFileName(destinationZipPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var remote = await _http.GetStreamAsync(zipUrl, ct).ConfigureAwait(false))
            await using (var local = File.Create(tempPath))
            {
                await remote.CopyToAsync(local, ct).ConfigureAwait(false);
            }

            var parsed = _parser.Parse(tempPath);
            if (!string.Equals(parsed.Prop.Id, expectedModuleId, StringComparison.OrdinalIgnoreCase))
            {
                return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson",
                    $"Downloaded zip id '{parsed.Prop.Id}' does not match expected '{expectedModuleId}'");
            }

            File.Move(tempPath, destinationZipPath, overwrite: true);
            return new OriginalZipResult(true, destinationZipPath, ZipOrigin.Original, "updateJson->zipUrl", null);
        }
        catch (Exception ex)
        {
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", $"Update download failed: {ex.Message}");
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* ignore */ }
        }
    }

    public async Task<OriginalZipResult?> TryFetchOriginalAsync(ModuleInfo module, string destinationZipPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(module.UpdateJson))
            return null;

        var remote = await CheckUpdateAsync(module.UpdateJson, forceRefresh: false, ct).ConfigureAwait(false);
        if (remote is null)
            return null;

        if (remote.Error is not null)
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", remote.Error);

        if (string.IsNullOrWhiteSpace(remote.ZipUrl))
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", "updateJson missing zipUrl");

        var versionMatches = string.IsNullOrWhiteSpace(remote.Version)
            || string.Equals(remote.Version, module.Version, StringComparison.OrdinalIgnoreCase);
        var versionCodeMatches = remote.VersionCode is null
            || module.VersionCode is null
            || remote.VersionCode == module.VersionCode;

        if (!versionMatches || !versionCodeMatches)
        {
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson",
                $"Version mismatch: installed {module.Version}/{module.VersionCode} vs remote {remote.Version}/{remote.VersionCode}");
        }

        return await DownloadLatestZipAsync(module.Id, remote.ZipUrl, destinationZipPath, ct).ConfigureAwait(false);
    }

    private sealed class UpdateJsonPayload
    {
        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("versionCode")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? VersionCode { get; set; }

        [JsonPropertyName("zipUrl")]
        public string? ZipUrl { get; set; }

        [JsonPropertyName("changelog")]
        public string? Changelog { get; set; }
    }
}

public sealed record RemoteModuleUpdate(
    string UpdateJsonUrl,
    string? Version,
    int? VersionCode,
    string? ZipUrl,
    string? ChangelogUrl,
    string? Error);

public sealed record OriginalZipResult(
    bool Success,
    string? ZipPath,
    ZipOrigin Origin,
    string AcquisitionPath,
    string? Error);
