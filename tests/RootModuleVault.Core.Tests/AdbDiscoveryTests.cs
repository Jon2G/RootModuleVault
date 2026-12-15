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
}
