using System.Text.Json;
using RootModuleVault.Core.Library;
using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Tests;

public class LibraryStoreLoadTests
{
    [Fact]
    public void Load_roundtrips_manifest_offline()
    {
        var root = Path.Combine(Path.GetTempPath(), "rmv-lib-test", Guid.NewGuid().ToString("N"));
        var libDir = Path.Combine(root, "demo");
        Directory.CreateDirectory(Path.Combine(libDir, "modules"));
        var zipPath = Path.Combine(libDir, "modules", "demo.zip");
        File.WriteAllText(zipPath, "not-a-real-zip");
        var manifest = new LibraryManifest
        {
            SchemaVersion = 1,
            Name = "demo",
            Modules =
            [
                new LibraryModuleEntry
                {
                    Id = "demo",
                    Name = "Demo",
                    Version = "1",
                    VersionCode = 1,
                    Author = "t",
                    Enabled = false,
                    ZipRelativePath = "modules/demo.zip",
                    Origin = "reconstructed",
                    AcquisitionPath = "reconstruct:/data/adb/modules/demo",
                    Sha256 = "abc"
                }
            ]
        };
        File.WriteAllText(Path.Combine(libDir, "manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

        // LibraryStore.Load only needs filesystem; packager unused
        var store = new LibraryStore(new RootModuleVault.Core.Packaging.ModulePackager(
            new RootModuleVault.Core.Adb.AdbClient("adb")));
        var loaded = store.Load("demo", root);
        Assert.Equal(1, loaded.SchemaVersion);
        Assert.Single(loaded.Modules);
        Assert.False(loaded.Modules[0].Enabled);
        Assert.Equal("reconstructed", loaded.Modules[0].Origin);
        Assert.True(File.Exists(store.GetZipFullPath("demo", loaded.Modules[0], root)));
    }
}
