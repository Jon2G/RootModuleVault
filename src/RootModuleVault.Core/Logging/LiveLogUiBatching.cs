using System.Collections.ObjectModel;

namespace RootModuleVault.Core.Logging;

/// <summary>
/// Shared flush timing and live-line caps — same strategy as Plattools
/// (<c>LiveLogUiBatching</c>): capped in-memory tail, no unbounded UI growth.
/// </summary>
public static class LiveLogUiBatching
{
    /// <summary>In-memory live tail (older lines are dropped; no disk scrollback).</summary>
    public const int MaxLiveLines = 500;

    /// <summary>Max lines rendered in the AvaloniaEdit viewer.</summary>
    public const int MaxViewerLines = 2_000;

    public const int MaxPendingLines = 1_000;
    public const int FlushIntervalMs = 200;
    public const int FlushLineThreshold = 100;

    /// <summary>
    /// Drops oldest pending items when the off-UI buffer exceeds <see cref="MaxPendingLines"/>.
    /// Returns how many were dropped (0 if under the cap).
    /// </summary>
    public static int TrimPendingOverflow<T>(List<T> pending)
    {
        var excess = pending.Count - MaxPendingLines;
        if (excess <= 0)
            return 0;

        pending.RemoveRange(0, excess);
        return excess;
    }

    /// <summary>Drop oldest lines when over <see cref="MaxLiveLines"/>.</summary>
    public static void TrimToCap(ObservableCollection<string> liveLines)
    {
        var excess = liveLines.Count - MaxLiveLines;
        if (excess <= 0)
            return;

        if (excess >= liveLines.Count / 2)
        {
            var keep = liveLines.Skip(excess).ToList();
            liveLines.Clear();
            foreach (var line in keep)
                liveLines.Add(line);
            return;
        }

        for (var i = 0; i < excess; i++)
            liveLines.RemoveAt(0);
    }
}
