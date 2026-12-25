using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using RootModuleVault.Core.Logging;

namespace RootModuleVault.Core.Adb;

/// <summary>
/// Live ADB console session: Plattools-style batching + <see cref="LiveLogUiBatching.MaxLiveLines"/>
/// cap. No disk spill / no scrollback history — dropped lines are gone.
/// </summary>
public sealed class AdbCommandLog : INotifyPropertyChanged, IDisposable
{
    private readonly SynchronizationContext? _sync = SynchronizationContext.Current;
    private readonly object _batchSync = new();
    private readonly object _liveSync = new();
    private readonly Timer _flushTimer;
    private List<string> _pending = [];
    private int _droppedPending;
    private bool _autoScrollLiveLog = true;
    private bool _disposed;

    public AdbCommandLog()
    {
        LiveLines = [];
        _flushTimer = new Timer(_ => OnFlushTimerElapsed(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LiveLinesChanged;

    public ObservableCollection<string> LiveLines { get; }

    /// <summary>Always false — this log keeps no older history.</summary>
    public bool HasOlderHistory => false;

    public bool AutoScrollLiveLog
    {
        get => _autoScrollLiveLog;
        set
        {
            if (_autoScrollLiveLog == value)
                return;
            _autoScrollLiveLog = value;
            OnPropertyChanged();
        }
    }

    public void Append(string command, string? stdout, string? stderr, int exitCode)
    {
        if (IsDisposed())
            return;

        var stamp = DateTime.Now.ToString("HH:mm:ss");
        AppendLine($"[{stamp}] [{exitCode}] {command}");

        foreach (var line in SplitNonEmpty(stdout))
            AppendLine($"  out| {line}");
        foreach (var line in SplitNonEmpty(stderr))
            AppendLine($"  err| {line}");
    }

    public void AppendLine(string rawLine)
    {
        var line = NormalizeLine(rawLine);
        if (line.Length == 0)
            return;

        lock (_batchSync)
        {
            if (_disposed)
                return;

            _pending.Add(line);
            _droppedPending += LiveLogUiBatching.TrimPendingOverflow(_pending);
            if (_pending.Count >= LiveLogUiBatching.FlushLineThreshold)
                RequestImmediateFlush();
            else
                ScheduleDebouncedFlush();
        }
    }

    public void Clear()
    {
        lock (_batchSync)
        {
            if (_disposed)
                return;
            StopFlushTimerLocked();
            _pending = [];
            _droppedPending = 0;
        }

        PostUi(() =>
        {
            lock (_liveSync)
                LiveLines.Clear();
            LiveLinesChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public void FlushPending()
    {
        lock (_batchSync)
        {
            if (_disposed)
                return;
            StopFlushTimerLocked();
        }

        PostUi(FlushUiBatch);
    }

    public string ExportLiveText(int maxLines = int.MaxValue)
    {
        FlushPendingSynchronously();
        lock (_liveSync)
        {
            if (LiveLines.Count == 0)
                return "";

            var start = 0;
            var count = LiveLines.Count;
            if (maxLines < count)
            {
                start = count - maxLines;
                count = maxLines;
            }

            return string.Join(Environment.NewLine, LiveLines.Skip(start).Take(count));
        }
    }

    public void Dispose()
    {
        lock (_batchSync)
        {
            if (_disposed)
                return;
            _disposed = true;
            _flushTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        FlushPendingSynchronously();
        _flushTimer.Dispose();
    }

    private static IEnumerable<string> SplitNonEmpty(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            yield break;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = NormalizeLine(raw);
            if (line.Length > 0)
                yield return line;
        }
    }

    private static string NormalizeLine(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return "";
        var stripped = raw.TrimEnd('\r', '\n');
        if (stripped.Length == 0)
            return "";
        var lastCr = stripped.LastIndexOf('\r');
        if (lastCr >= 0)
            stripped = stripped[(lastCr + 1)..];
        return stripped.TrimEnd('\r', '\n');
    }

    private void OnFlushTimerElapsed()
    {
        if (IsDisposed())
            return;
        PostUi(FlushUiBatch);
    }

    private bool IsDisposed()
    {
        lock (_batchSync)
            return _disposed;
    }

    private void StopFlushTimerLocked()
    {
        if (!_disposed)
            _flushTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    private void ScheduleDebouncedFlush()
        => _flushTimer.Change(LiveLogUiBatching.FlushIntervalMs, Timeout.Infinite);

    private void RequestImmediateFlush()
        => _flushTimer.Change(0, Timeout.Infinite);

    private void FlushPendingSynchronously()
    {
        lock (_batchSync)
            StopFlushTimerLocked();

        if (_sync is null || ReferenceEquals(SynchronizationContext.Current, _sync))
        {
            FlushUiBatch();
            return;
        }

        using var done = new ManualResetEventSlim(false);
        Exception? error = null;
        _sync.Post(_ =>
        {
            try { FlushUiBatch(); }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        }, null);
        done.Wait(TimeSpan.FromSeconds(2));
        if (error is not null)
            throw error;
    }

    private void FlushUiBatch()
    {
        List<string> batch;
        int dropped;
        lock (_batchSync)
        {
            StopFlushTimerLocked();
            if (_pending.Count == 0 && _droppedPending == 0)
                return;

            batch = _pending;
            _pending = [];
            dropped = _droppedPending;
            _droppedPending = 0;
        }

        if (dropped > 0)
        {
            batch.Insert(0,
                $"[{DateTime.Now:HH:mm:ss}] [live-log] Dropped {dropped} pending lines (UI flood throttle).");
        }

        if (batch.Count == 0)
            return;

        lock (_liveSync)
        {
            foreach (var line in batch)
                LiveLines.Add(line);

            LiveLogUiBatching.TrimToCap(LiveLines);
        }

        LiveLinesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PostUi(Action action)
    {
        if (_sync is null)
        {
            action();
            return;
        }

        _sync.Post(_ => action(), null);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
