using RootModuleVault.Core.Storage;

namespace RootModuleVault.Core.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsCustomAndAutoDetectAdbPath()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rmv-settings-{Guid.NewGuid():N}");
        var path = Path.Combine(tempDir, "settings.json");
        try
        {
            Assert.Null(AppSettingsStore.Load(path).AdbPath);

            AppSettingsStore.Save(new AppSettings { AdbPath = @"  C:\tools\adb.exe  " }, path);
            var loaded = AppSettingsStore.Load(path);
            Assert.Equal(@"C:\tools\adb.exe", loaded.AdbPath);

            AppSettingsStore.Save(new AppSettings { AdbPath = "   " }, path);
            var reset = AppSettingsStore.Load(path);
            Assert.Null(reset.AdbPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Load_ReturnsDefaultsWhenFileIsCorrupt()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"rmv-bad-settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, "{ not valid json");
            var loaded = AppSettingsStore.Load(tempFile);
            Assert.Null(loaded.AdbPath);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
}
