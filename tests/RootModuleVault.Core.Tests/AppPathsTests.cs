using RootModuleVault.Core.Storage;

namespace RootModuleVault.Core.Tests;

public class AppPathsTests
{
    [Fact]
    public void DataRoot_is_under_AppData_RootModuleVault()
    {
        var root = AppPaths.DataRoot;
        Assert.True(Directory.Exists(root));
        Assert.Equal("RootModuleVault", Path.GetFileName(root));
        Assert.Contains(
            Path.DirectorySeparatorChar + "RootModuleVault",
            root,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Path.Combine(root, "libraries"), AppPaths.LibrariesRoot);
    }
}
