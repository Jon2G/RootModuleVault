using System.Net.Http.Json;
using System.Text.Json.Serialization;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Packaging;

public sealed class UpdateJsonFetcher(HttpClient? httpClient = null)
{
    private readonly HttpClient _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    private readonly ModuleZipParser _parser = new();

    public async Task<OriginalZipResult?> TryFetchOriginalAsync(ModuleInfo module, string destinationZipPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(module.UpdateJson))
            return null;

        UpdateJsonPayload? payload;
        try
        {
            payload = await _http.GetFromJsonAsync<UpdateJsonPayload>(module.UpdateJson, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", $"Failed to fetch updateJson: {ex.Message}");
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.ZipUrl))
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", "updateJson missing zipUrl");

        var versionMatches = string.IsNullOrWhiteSpace(payload.Version)
            || string.Equals(payload.Version, module.Version, StringComparison.OrdinalIgnoreCase);
        var versionCodeMatches = payload.VersionCode is null
            || module.VersionCode is null
            || payload.VersionCode == module.VersionCode;

        if (!versionMatches || !versionCodeMatches)
        {
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson",
                $"Version mismatch: installed {module.Version}/{module.VersionCode} vs remote {payload.Version}/{payload.VersionCode}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destinationZipPath)!);
        try
        {
            await using var remote = await _http.GetStreamAsync(payload.ZipUrl, ct).ConfigureAwait(false);
            await using var local = File.Create(destinationZipPath);
            await remote.CopyToAsync(local, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", $"zipUrl download failed: {ex.Message}");
        }

        try
        {
            var parsed = _parser.Parse(destinationZipPath);
            if (!string.Equals(parsed.Prop.Id, module.Id, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(destinationZipPath);
                return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson",
                    $"Downloaded zip id '{parsed.Prop.Id}' does not match installed '{module.Id}'");
            }
        }
        catch (Exception ex)
        {
            if (File.Exists(destinationZipPath))
                File.Delete(destinationZipPath);
            return new OriginalZipResult(false, null, ZipOrigin.Original, "updateJson", $"Downloaded zip invalid: {ex.Message}");
        }

        return new OriginalZipResult(true, destinationZipPath, ZipOrigin.Original, "updateJson->zipUrl", null);
    }

    private sealed class UpdateJsonPayload
    {
        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("versionCode")]
        public int? VersionCode { get; set; }

        [JsonPropertyName("zipUrl")]
        public string? ZipUrl { get; set; }
    }
}

public sealed record OriginalZipResult(
    bool Success,
    string? ZipPath,
    ZipOrigin Origin,
    string AcquisitionPath,
    string? Error);
