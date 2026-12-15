using RootModuleVault.Core.Parsing;
using RootModuleVault.Core.Restore;

namespace RootModuleVault.Core.Tests;

public class ModuleInstallerProbeTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData("yes", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    public void Parses_metamodule_prop(string value, bool expected)
    {
        var prop = ModulePropParser.Parse($"""
            id=mountify
            name=mountify
            metamodule={value}
            """);
        Assert.Equal(expected, prop.IsMetamodule);
    }

    [Fact]
    public void MetaInstall_script_marks_reboot_before_next()
    {
        var hints = ModuleInstallerProbe.FromPropAndMarkers(new ModuleProp { Id = "x" }, hasMetaInstallScript: true, hasMetaMountScript: false);
        Assert.True(hints.IsMetamodule);
        Assert.True(hints.RequiresRebootBeforeNextInstall);
        Assert.Contains("metainstall.sh", hints.UserWarning);
    }

    [Fact]
    public void IsMetamoduleBlocked_matches_user_facing_message()
    {
        const string msg = """
            ❌ Installation Blocked
            │ A metamodule with custom installer is active
            │ Current state: Pending changes
            │ Action required: Reboot to apply changes first
            Error: Metamodule installation blocked
            """;
        Assert.True(ModuleInstallerProbe.IsMetamoduleBlocked(msg));
    }

    [Fact]
    public void BuildBatches_puts_metamodule_in_first_batch()
    {
        var modules = new List<RootModuleVault.Core.Models.LibraryModuleEntry>
        {
            new() { Id = "AfterHours" },
            new() { Id = "mountify", IsMetamodule = true, RequiresRebootBeforeNextInstall = true, HasMetaInstallScript = true },
            new() { Id = "rezygisk" },
        };
        var ordered = modules
            .OrderBy(StagedRestoreEngine.InstallPriority)
            .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var batches = StagedRestoreEngine.BuildBatches(ordered, int.MaxValue);
        Assert.True(batches.Count >= 2);
        Assert.Contains(batches[0], m => m.Id == "mountify");
        Assert.DoesNotContain(batches[0], m => m.Id == "AfterHours");
    }
}
