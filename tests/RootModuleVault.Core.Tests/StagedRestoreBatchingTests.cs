using RootModuleVault.Core.Models;
using RootModuleVault.Core.Restore;

namespace RootModuleVault.Core.Tests;

public class StagedRestoreBatchingTests
{
    [Fact]
    public void BuildBatches_isolates_zygisk_providers_before_dependents()
    {
        var modules = new List<LibraryModuleEntry>
        {
            new() { Id = "hma_oss_zygisk" },
            new() { Id = "AfterHours" },
            new() { Id = "rezygisk" },
            new() { Id = "zygisk_lsposed" },
        };

        var ordered = modules
            .OrderBy(StagedRestoreEngine.InstallPriority)
            .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var batches = StagedRestoreEngine.BuildBatches(ordered, int.MaxValue);
        Assert.Equal(2, batches.Count);
        Assert.Contains(batches[0], m => m.Id == "rezygisk");
        Assert.Contains(batches[0], m => m.Id == "zygisk_lsposed");
        Assert.DoesNotContain(batches[0], m => m.Id == "hma_oss_zygisk");
        Assert.Contains(batches[1], m => m.Id == "hma_oss_zygisk");
        Assert.Contains(batches[1], m => m.Id == "AfterHours");
    }
}
