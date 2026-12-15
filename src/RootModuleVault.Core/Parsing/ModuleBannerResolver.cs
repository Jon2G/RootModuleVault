using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Storage;

namespace RootModuleVault.Core.Parsing;

/// <summary>
/// Resolves Magisk/KSU module card images from local zip entries, on-device files,
/// or remote URLs in module.prop (e.g. banner=https://...).
/// </summary>
public sealed class ModuleBannerResolver(HttpClient? httpClient = null)
{
    private static readonly string[] LocalBannerNames =
    [
        "banner.png", "banner.jpg", "banner.jpeg", "banner.webp",
        "header.png", "header.jpg"
    ];

    private readonly HttpClient _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

    public static string BannerCacheRoot
    {
        get
        {
            var path = Path.Combine(AppPaths.DataRoot, "cache", "banners");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public async Task<byte[]?> ResolveAsync(
        ModuleInfo module,
        AdbClient? adb = null,
        string? serial = null,
        string? zipPath = null,
        CancellationToken ct = default)
    {
        if (module.BannerBytes is { Length: > 0 })
            return module.BannerBytes;

        if (!string.IsNullOrWhiteSpace(module.BannerUrl))
        {
            if (Uri.TryCreate(module.BannerUrl, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                var remote = await FetchUrlCachedAsync(uri.ToString(), ct).ConfigureAwait(false);
                if (remote is not null)
                    return remote;
            }
            else if (zipPath is not null)
            {
                var fromZip = TryReadZipEntry(zipPath, Path.GetFileName(module.BannerUrl));
                if (fromZip is not null)
                    return fromZip;
            }
            else if (adb is not null && serial is not null && !string.IsNullOrWhiteSpace(module.DevicePath))
            {
                var remotePath = module.BannerUrl.Contains('/')
                    ? module.BannerUrl
                    : $"{module.DevicePath.TrimEnd('/')}/{module.BannerUrl}";
                var pulled = await PullDeviceFileAsync(adb, serial, remotePath, ct).ConfigureAwait(false);
                if (pulled is not null)
                    return pulled;
            }
        }

        if (zipPath is not null)
        {
            foreach (var name in LocalBannerNames)
            {
                var bytes = TryReadZipEntry(zipPath, name);
                if (bytes is not null)
                    return bytes;
            }

            if (!string.IsNullOrWhiteSpace(module.WebuiIcon))
            {
                var icon = TryReadZipEntry(zipPath, Path.GetFileName(module.WebuiIcon));
                if (icon is not null)
                    return icon;
            }
        }

        if (adb is not null && serial is not null && !string.IsNullOrWhiteSpace(module.DevicePath))
        {
            foreach (var name in LocalBannerNames)
            {
                var pulled = await PullDeviceFileAsync(adb, serial, $"{module.DevicePath.TrimEnd('/')}/{name}", ct)
                    .ConfigureAwait(false);
                if (pulled is not null)
                    return pulled;
            }

            if (!string.IsNullOrWhiteSpace(module.WebuiIcon))
            {
                var pulled = await PullDeviceFileAsync(
                        adb, serial, $"{module.DevicePath.TrimEnd('/')}/{Path.GetFileName(module.WebuiIcon)}", ct)
                    .ConfigureAwait(false);
                if (pulled is not null)
                    return pulled;
            }
        }

        return null;
    }

    public async Task<byte[]?> FetchUrlCachedAsync(string url, CancellationToken ct = default)
    {
        var cacheFile = Path.Combine(BannerCacheRoot, CacheKey(url));
        if (File.Exists(cacheFile) && new FileInfo(cacheFile).Length > 0)
            return await File.ReadAllBytesAsync(cacheFile, ct).ConfigureAwait(false);

        try
        {
            using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length == 0)
                return null;
            await File.WriteAllBytesAsync(cacheFile, bytes, ct).ConfigureAwait(false);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<byte[]?> PullDeviceFileAsync(AdbClient adb, string serial, string remotePath, CancellationToken ct)
    {
        var exists = await adb.ShellPreferRootAsync(serial, $"test -f \"{remotePath}\" && echo yes || echo no", ct)
            .ConfigureAwait(false);
        if (!exists.Stdout.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase))
            return null;

        var local = Path.Combine(AppPaths.DataRoot, "cache", "banner-pull", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        try
        {
            var pull = await adb.PullAsync(serial, remotePath, local, ct).ConfigureAwait(false);
            if (!pull.Success || !File.Exists(local))
                return null;
            return await File.ReadAllBytesAsync(local, ct).ConfigureAwait(false);
        }
        finally
        {
            try { if (File.Exists(local)) File.Delete(local); } catch { /* ignore */ }
        }
    }

    private static byte[]? TryReadZipEntry(string zipPath, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !File.Exists(zipPath))
            return null;
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var entry = archive.Entries.FirstOrDefault(e =>
                Path.GetFileName(e.FullName).Equals(fileName, StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Length == 0)
                return null;
            using var stream = entry.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static string CacheKey(string url)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        var sb = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
            sb.Append(b.ToString("x2"));
        var ext = ".img";
        if (url.Contains(".png", StringComparison.OrdinalIgnoreCase)) ext = ".png";
        else if (url.Contains(".webp", StringComparison.OrdinalIgnoreCase)) ext = ".webp";
        else if (url.Contains(".jpg", StringComparison.OrdinalIgnoreCase) || url.Contains(".jpeg", StringComparison.OrdinalIgnoreCase))
            ext = ".jpg";
        return sb + ext;
    }
}
