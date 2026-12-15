using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Storage;

namespace RootModuleVault.Core.Parsing;

public sealed record ResolvedModuleMedia(byte[]? BannerBytes, byte[]? IconBytes);

/// <summary>
/// Resolves Magisk/KSU module card images (wide banners and square icons) from local zip entries,
/// on-device files, or remote URLs in module.prop (e.g. banner=https://..., webuiIcon=...).
/// </summary>
public sealed class ModuleBannerResolver(HttpClient? httpClient = null)
{
    private static readonly string[] LocalBannerNames =
    [
        "banner.png", "banner.jpg", "banner.jpeg", "banner.webp",
        "header.png", "header.jpg"
    ];

    private static readonly string[] LocalIconFallbackNames =
    [
        "icon.png", "icon.jpg", "webroot/icon.png", "webroot/icon.jpg",
        "launcher.png", "shortcut.png"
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

    public static bool IsSupportedImageBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < 4)
            return false;

        // PNG: 89 50 4E 47
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return true;

        // JPEG: FF D8 FF
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return true;

        // GIF: GIF8
        if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38)
            return true;

        // BMP: BM
        if (bytes[0] == 0x42 && bytes[1] == 0x4D)
            return true;

        // ICO: 00 00 01 00
        if (bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0x01 && bytes[3] == 0x00)
            return true;

        // WebP: RIFF....WEBP
        if (bytes.Length >= 12
            && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
            && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
            return true;

        return false;
    }

    public async Task<byte[]?> ResolveAsync(
        ModuleInfo module,
        AdbClient? adb = null,
        string? serial = null,
        string? zipPath = null,
        CancellationToken ct = default)
    {
        var media = await ResolveMediaAsync(module, adb, serial, zipPath, ct).ConfigureAwait(false);
        return media.BannerBytes ?? media.IconBytes;
    }

    public async Task<ResolvedModuleMedia> ResolveMediaAsync(
        ModuleInfo module,
        AdbClient? adb = null,
        string? serial = null,
        string? zipPath = null,
        CancellationToken ct = default)
    {
        var bannerTask = ResolveBannerOnlyAsync(module, adb, serial, zipPath, ct);
        var iconTask = ResolveIconOnlyAsync(module, adb, serial, zipPath, ct);
        await Task.WhenAll(bannerTask, iconTask).ConfigureAwait(false);
        return new ResolvedModuleMedia(await bannerTask.ConfigureAwait(false), await iconTask.ConfigureAwait(false));
    }

    private async Task<byte[]?> ResolveBannerOnlyAsync(
        ModuleInfo module,
        AdbClient? adb,
        string? serial,
        string? zipPath,
        CancellationToken ct)
    {
        if (IsSupportedImageBytes(module.BannerBytes))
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
                var fromZip = TryReadZipEntry(zipPath, module.BannerUrl);
                if (fromZip is not null)
                    return fromZip;
            }
            else if (adb is not null && serial is not null && !string.IsNullOrWhiteSpace(module.DevicePath))
            {
                var pulled = await PullModuleRelativeFileAsync(adb, serial, module.DevicePath, module.BannerUrl, ct)
                    .ConfigureAwait(false);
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
        }

        return null;
    }

    private static async Task<byte[]?> ResolveIconOnlyAsync(
        ModuleInfo module,
        AdbClient? adb,
        string? serial,
        string? zipPath,
        CancellationToken ct)
    {
        if (IsSupportedImageBytes(module.IconBytes))
            return module.IconBytes;

        if (zipPath is not null)
        {
            if (!string.IsNullOrWhiteSpace(module.WebuiIcon))
            {
                var icon = TryReadZipEntry(zipPath, module.WebuiIcon);
                if (icon is not null)
                    return icon;
            }

            foreach (var name in LocalIconFallbackNames)
            {
                var bytes = TryReadZipEntry(zipPath, name);
                if (bytes is not null)
                    return bytes;
            }
        }

        if (adb is not null && serial is not null && !string.IsNullOrWhiteSpace(module.DevicePath))
        {
            if (!string.IsNullOrWhiteSpace(module.WebuiIcon))
            {
                var pulled = await PullModuleRelativeFileAsync(adb, serial, module.DevicePath, module.WebuiIcon, ct)
                    .ConfigureAwait(false);
                if (pulled is not null)
                    return pulled;
            }

            foreach (var name in LocalIconFallbackNames)
            {
                var pulled = await PullDeviceFileAsync(adb, serial, $"{module.DevicePath.TrimEnd('/')}/{name}", ct)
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
        if (File.Exists(cacheFile))
        {
            var cached = await File.ReadAllBytesAsync(cacheFile, ct).ConfigureAwait(false);
            if (IsSupportedImageBytes(cached))
                return cached;

            try { File.Delete(cacheFile); } catch { /* ignore */ }
        }

        try
        {
            using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (!IsSupportedImageBytes(bytes))
                return null;
            await File.WriteAllBytesAsync(cacheFile, bytes, ct).ConfigureAwait(false);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<byte[]?> PullModuleRelativeFileAsync(
        AdbClient adb,
        string serial,
        string devicePath,
        string relativeOrAbsolute,
        CancellationToken ct)
    {
        var normalized = relativeOrAbsolute.Replace('\\', '/').Trim();
        if (normalized.Length == 0)
            return null;

        var primaryPath = normalized.StartsWith('/')
            ? normalized
            : $"{devicePath.TrimEnd('/')}/{normalized.TrimStart('/')}";

        var pulled = await PullDeviceFileAsync(adb, serial, primaryPath, ct).ConfigureAwait(false);
        if (pulled is not null)
            return pulled;

        var fileName = Path.GetFileName(normalized);
        if (!string.IsNullOrWhiteSpace(fileName) && !string.Equals(fileName, normalized, StringComparison.Ordinal))
        {
            var fallbackPath = $"{devicePath.TrimEnd('/')}/{fileName}";
            if (!string.Equals(fallbackPath, primaryPath, StringComparison.Ordinal))
                return await PullDeviceFileAsync(adb, serial, fallbackPath, ct).ConfigureAwait(false);
        }

        return null;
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
            var bytes = await File.ReadAllBytesAsync(local, ct).ConfigureAwait(false);
            return IsSupportedImageBytes(bytes) ? bytes : null;
        }
        finally
        {
            try { if (File.Exists(local)) File.Delete(local); } catch { /* ignore */ }
        }
    }

    private static byte[]? TryReadZipEntry(string zipPath, string relativeOrFileName)
    {
        if (string.IsNullOrWhiteSpace(relativeOrFileName) || !File.Exists(zipPath))
            return null;
        try
        {
            var normalized = relativeOrFileName.Replace('\\', '/').Trim().TrimStart('/');
            var fileName = Path.GetFileName(normalized);
            using var archive = ZipFile.OpenRead(zipPath);

            var entry = archive.Entries.FirstOrDefault(e =>
                            e.FullName.Replace('\\', '/').TrimStart('/').Equals(normalized, StringComparison.OrdinalIgnoreCase))
                        ?? archive.Entries.FirstOrDefault(e =>
                            !string.IsNullOrWhiteSpace(fileName)
                            && Path.GetFileName(e.FullName).Equals(fileName, StringComparison.OrdinalIgnoreCase));

            if (entry is null || entry.Length == 0)
                return null;
            using var stream = entry.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var bytes = ms.ToArray();
            return IsSupportedImageBytes(bytes) ? bytes : null;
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
