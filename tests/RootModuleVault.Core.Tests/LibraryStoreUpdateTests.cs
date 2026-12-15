using System.IO.Compression;
using System.Text.Json;
using RootModuleVault.Core.Library;
using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Tests;

public sealed class LibraryStoreUpdateTests
{
    [Fact]
    public async Task UpdateModuleFromZipAsync_UpdatesTargetEntryAndPreservesSiblings()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"rmv-lib-upd-{Guid.NewGuid():N}");
        var libDir = Path.Combine(tempRoot, "test-lib");
        var modulesDir = Path.Combine(libDir, "modules");
        Directory.CreateDirectory(modulesDir);

        var downloadedZip = Path.Combine(tempRoot, "downloaded.zip");
        try
        {
            var initialManifest = new LibraryManifest
            {
                Name = "test-lib",
                Modules =
                [
                    new LibraryModuleEntry
                    {
                        Id = "mod_a",
                        Name = "Mod A",
                        Version = "v1.0",
                        VersionCode = 10,
                        Enabled = false,
                        ZipRelativePath = "modules/mod_a.zip",
                        Sha256 = "oldhash"
                    },
                    new LibraryModuleEntry
                    {
                        Id = "mod_b",
                        Name = "Mod B",
                        Version = "v3.0",
                        VersionCode = 30,
                        ZipRelativePath = "modules/mod_b.zip",
                        Sha256 = "keephash"
                    }
                ]
            };

            await File.WriteAllTextAsync(
                Path.Combine(libDir, "manifest.json"),
                JsonSerializer.Serialize(initialManifest));

            var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01 };
            using (var archive = ZipFile.Open(downloadedZip, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("module.prop").Open()))
                    writer.Write("id=mod_a\nname=Mod A Updated\nversion=v2.0\nversionCode=20\nauthor=Dev\ndescription=New\nwebuiIcon=icon.png\n");
                using (var icon = archive.CreateEntry("icon.png").Open())
                    icon.Write(pngBytes);
            }

            var store = new LibraryStore();
            var updated = await store.UpdateModuleFromZipAsync(
                "test-lib",
                "mod_a",
                downloadedZip,
                "updateJson->zipUrl",
                ZipOrigin.Original,
                root: tempRoot);

            Assert.Equal("v2.0", updated.Version);
            Assert.Equal(20, updated.VersionCode);
            Assert.False(updated.Enabled); // preserves existing disabled state
            Assert.NotEqual("oldhash", updated.Sha256);
            Assert.Equal("modules/mod_a.icon.png", updated.IconRelativePath);
            Assert.True(File.Exists(Path.Combine(modulesDir, "mod_a.zip")));
            Assert.True(File.Exists(Path.Combine(modulesDir, "mod_a.icon.png")));

            var reloaded = store.Load("test-lib", root: tempRoot);
            Assert.Equal(2, reloaded.Modules.Count);
            Assert.Equal("v2.0", reloaded.Modules[0].Version);
            Assert.Equal("keephash", reloaded.Modules[1].Sha256);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void DeleteLibrary_RemovesTargetDirectoryAndLeavesSiblingsIntact()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"rmv-lib-del-{Guid.NewGuid():N}");
        var libA = Path.Combine(tempRoot, "lib-a");
        var libB = Path.Combine(tempRoot, "lib-b");
        Directory.CreateDirectory(libA);
        Directory.CreateDirectory(libB);
        File.WriteAllText(Path.Combine(libA, "manifest.json"), "{}");
        File.WriteAllText(Path.Combine(libB, "manifest.json"), "{}");

        try
        {
            var store = new LibraryStore();
            Assert.True(store.DeleteLibrary("lib-a", root: tempRoot));
            Assert.False(Directory.Exists(libA));
            Assert.True(Directory.Exists(libB));
            Assert.False(store.DeleteLibrary("lib-a", root: tempRoot));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
