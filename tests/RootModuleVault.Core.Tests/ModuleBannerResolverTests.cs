using System.IO.Compression;
using System.Text;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Tests;

public sealed class ModuleBannerResolverTests
{
    [Fact]
    public void IsSupportedImageBytes_RejectsHtmlAndAcceptsValidHeaders()
    {
        Assert.False(ModuleBannerResolver.IsSupportedImageBytes(Encoding.UTF8.GetBytes("<!DOCTYPE html><html></html>")));
        Assert.False(ModuleBannerResolver.IsSupportedImageBytes([]));
        Assert.False(ModuleBannerResolver.IsSupportedImageBytes(null));

        Assert.True(ModuleBannerResolver.IsSupportedImageBytes([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.True(ModuleBannerResolver.IsSupportedImageBytes([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.True(ModuleBannerResolver.IsSupportedImageBytes("RIFF1234WEBP"u8.ToArray()));
        Assert.True(ModuleBannerResolver.IsSupportedImageBytes("GIF89a"u8.ToArray()));
    }

    [Fact]
    public async Task ResolveMediaAsync_SeparatesBannerAndNestedWebuiIconFromZip()
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"rmv-banner-{Guid.NewGuid():N}.zip");
        var bannerPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02 };
        var iconPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x03, 0x04 };
        try
        {
            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                using (var s = archive.CreateEntry("banner.png").Open())
                    s.Write(bannerPng);
                using (var s = archive.CreateEntry("webroot/icon.png").Open())
                    s.Write(iconPng);
            }

            var resolver = new ModuleBannerResolver();
            var module = new ModuleInfo
            {
                Id = "sample",
                Name = "Sample",
                BannerUrl = "banner.png",
                WebuiIcon = "webroot/icon.png"
            };

            var media = await resolver.ResolveMediaAsync(module, zipPath: tempZip);
            Assert.Equal(bannerPng, media.BannerBytes);
            Assert.Equal(iconPng, media.IconBytes);
        }
        finally
        {
            if (File.Exists(tempZip))
                File.Delete(tempZip);
        }
    }

    [Fact]
    public async Task ResolveMediaAsync_IconOnlyModuleLeavesBannerNull()
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"rmv-icon-{Guid.NewGuid():N}.zip");
        var iconPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x05, 0x06 };
        try
        {
            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                using (var s = archive.CreateEntry("shortcut.png").Open())
                    s.Write(iconPng);
            }

            var resolver = new ModuleBannerResolver();
            var module = new ModuleInfo
            {
                Id = "rezygisk",
                Name = "Meow Zygisk",
                WebuiIcon = "shortcut.png"
            };

            var media = await resolver.ResolveMediaAsync(module, zipPath: tempZip);
            Assert.Null(media.BannerBytes);
            Assert.Equal(iconPng, media.IconBytes);
        }
        finally
        {
            if (File.Exists(tempZip))
                File.Delete(tempZip);
        }
    }
}
