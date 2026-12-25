using System.Diagnostics;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Logging;

namespace RootModuleVault.Core.Tests;

public class AdbCommandLogTests
{
    private sealed class QueuedSynchronizationContext : SynchronizationContext
    {
        private int _postCount;
        public int PostCount => Volatile.Read(ref _postCount);

        public override void Post(SendOrPostCallback d, object? state)
            => Interlocked.Increment(ref _postCount);
    }

    [Fact]
    public void Dispose_OnSameSynchronizationContext_FlushesPendingImmediatelyWithoutBlocking()
    {
        var previous = SynchronizationContext.Current;
        var context = new QueuedSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var log = new AdbCommandLog();
            log.AppendLine("pending-before-dispose");
            var postsBeforeDispose = context.PostCount;

            var sw = Stopwatch.StartNew();
            log.Dispose();
            sw.Stop();

            Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(500),
                $"Expected Dispose to complete quickly, took {sw.Elapsed.TotalMilliseconds:F1}ms.");
            Assert.Contains("pending-before-dispose", log.LiveLines);
            Assert.Equal(postsBeforeDispose, context.PostCount);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void Dispose_CalledTwice_IsIdempotent()
    {
        var log = new AdbCommandLog();
        log.AppendLine("line-1");

        log.Dispose();
        var ex = Record.Exception(() => log.Dispose());

        Assert.Null(ex);
        Assert.Contains("line-1", log.LiveLines);
    }

    [Fact]
    public async Task ConcurrentAppendClearExportAndDispose_WithoutSynchronizationContext_DoesNotThrowOrExceedCap()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var log = new AdbCommandLog();
            using var cts = new CancellationTokenSource();
            var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

            var tasks = new List<Task>();
            for (var t = 0; t < 4; t++)
            {
                var workerId = t;
                tasks.Add(Task.Run(() =>
                {
                    try
                    {
                        for (var i = 0; i < 400 && !cts.IsCancellationRequested; i++)
                            log.AppendLine($"worker-{workerId}-line-{i}");
                    }
                    catch (Exception ex)
                    {
                        errors.Enqueue(ex);
                    }
                }));
            }

            tasks.Add(Task.Run(() =>
            {
                try
                {
                    for (var i = 0; i < 120 && !cts.IsCancellationRequested; i++)
                        log.Clear();
                }
                catch (Exception ex)
                {
                    errors.Enqueue(ex);
                }
            }));

            tasks.Add(Task.Run(() =>
            {
                try
                {
                    for (var i = 0; i < 120 && !cts.IsCancellationRequested; i++)
                        _ = log.ExportLiveText(50);
                }
                catch (Exception ex)
                {
                    errors.Enqueue(ex);
                }
            }));

            await Task.Delay(25);
            log.Dispose();
            await cts.CancelAsync();
            await Task.WhenAll(tasks);

            Assert.Empty(errors);
            Assert.True(log.LiveLines.Count <= LiveLogUiBatching.MaxLiveLines,
                $"Expected LiveLines.Count <= {LiveLogUiBatching.MaxLiveLines}, got {log.LiveLines.Count}.");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
