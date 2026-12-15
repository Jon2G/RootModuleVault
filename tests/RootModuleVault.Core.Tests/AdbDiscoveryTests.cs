using RootModuleVault.Core.Adb;

namespace RootModuleVault.Core.Tests;

public class AdbDiscoveryTests
{
    [Fact]
    public void FindAdbPath_does_not_throw()
    {
        var path = AdbDiscovery.FindAdbPath();
        // May be null in CI without platform-tools; just ensure no exception.
        Assert.True(path is null || File.Exists(path));
    }

    [Fact]
    public void ResolveAdbPath_supports_custom_file_and_directory_and_reports_missing_path()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rmv-adb-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var exeName = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        var fakeAdb = Path.Combine(tempDir, exeName);
        File.WriteAllText(fakeAdb, "");

        try
        {
            var byFile = AdbDiscovery.ResolveAdbPath($"\"{fakeAdb}\"");
            Assert.True(byFile.IsCustom);
            Assert.Null(byFile.Error);
            Assert.Equal(fakeAdb, byFile.ResolvedPath);

            var byDir = AdbDiscovery.ResolveAdbPath(tempDir);
            Assert.True(byDir.IsCustom);
            Assert.Null(byDir.Error);
            Assert.Equal(fakeAdb, byDir.ResolvedPath);

            var missing = AdbDiscovery.ResolveAdbPath(Path.Combine(tempDir, "does-not-exist.exe"));
            Assert.True(missing.IsCustom);
            Assert.Null(missing.ResolvedPath);
            Assert.NotNull(missing.Error);

            var auto = AdbDiscovery.ResolveAdbPath("   ");
            Assert.False(auto.IsCustom);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
