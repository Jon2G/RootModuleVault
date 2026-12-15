using System.Collections.ObjectModel;
using RootModuleVault.Core.Logging;

namespace RootModuleVault.Core.Tests;

public class LiveLogUiBatchingTests
{
    [Fact]
    public void TrimPendingOverflow_Drops_Oldest_Over_Cap()
    {
        var pending = Enumerable.Range(0, LiveLogUiBatching.MaxPendingLines + 25).Select(i => $"l{i}").ToList();
        var dropped = LiveLogUiBatching.TrimPendingOverflow(pending);
        Assert.Equal(25, dropped);
        Assert.Equal(LiveLogUiBatching.MaxPendingLines, pending.Count);
        Assert.Equal("l25", pending[0]);
    }

    [Fact]
    public void TrimToCap_Keeps_Newest_Live_Lines()
    {
        var live = new ObservableCollection<string>(
            Enumerable.Range(0, LiveLogUiBatching.MaxLiveLines + 10).Select(i => $"l{i}"));
        LiveLogUiBatching.TrimToCap(live);
        Assert.Equal(LiveLogUiBatching.MaxLiveLines, live.Count);
        Assert.Equal($"l{10}", live[0]);
        Assert.Equal($"l{LiveLogUiBatching.MaxLiveLines + 9}", live[^1]);
    }
}
