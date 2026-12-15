using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Tests;

public sealed class ModuleVersionComparerTests
{
    [Fact]
    public void Compare_PrefersVersionCodeWhenBothPresent()
    {
        Assert.True(ModuleVersionComparer.IsOutdated(820, "v8.2", 830, "v8.3"));
        Assert.False(ModuleVersionComparer.IsOutdated(84, "v4.0 (84-9faac1d-release)", 34, "v4.0"));
        Assert.Equal(0, ModuleVersionComparer.Compare(4000, "v4 (custom)", 4000, "v4"));
    }

    [Fact]
    public void Compare_FallsBackToNormalizedNumericVersionStrings()
    {
        Assert.True(ModuleVersionComparer.IsOutdated(null, "v2.4.0", null, "v2.10.0"));
        Assert.True(ModuleVersionComparer.IsOutdated(null, "1.9.2", 110, "1.10.0"));
        Assert.False(ModuleVersionComparer.IsOutdated(null, "v3.5.2", null, "3.5.2"));
        Assert.False(ModuleVersionComparer.IsOutdated(null, "v2.10.0", null, "v2.4.0"));
    }
}
