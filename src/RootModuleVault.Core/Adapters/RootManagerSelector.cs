using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Adapters;

public sealed class RootManagerSelector
{
    private readonly IReadOnlyList<IRootManagerAdapter> _adapters;

    public RootManagerSelector(AdbClient adb)
    {
        _adapters =
        [
            new MagiskAdapter(adb),
            new KernelSuAdapter(adb),
            new APatchAdapter(adb)
        ];
    }

    public RootManagerSelector(IEnumerable<IRootManagerAdapter> adapters)
    {
        _adapters = adapters.ToList();
    }

    public async Task<ManagerSelectionResult> SelectAsync(string serial, RootManagerKind? userOverride = null, CancellationToken ct = default)
    {
        var detected = new List<IRootManagerAdapter>();
        foreach (var adapter in _adapters)
        {
            if (await adapter.DetectAsync(serial, ct).ConfigureAwait(false))
                detected.Add(adapter);
        }

        if (userOverride is { } o && o is not RootManagerKind.None and not RootManagerKind.Ambiguous)
        {
            var chosen = detected.FirstOrDefault(a => a.Kind == o) ?? _adapters.FirstOrDefault(a => a.Kind == o);
            if (chosen is null)
                return new ManagerSelectionResult(RootManagerKind.None, null, detected.Select(d => d.Kind).ToList(), "Requested manager not available.");
            return new ManagerSelectionResult(chosen.Kind, chosen, detected.Select(d => d.Kind).ToList(), null);
        }

        if (detected.Count == 0)
            return new ManagerSelectionResult(RootManagerKind.None, null, [], "No supported root manager daemon detected (magisk/ksud/apd).");

        if (detected.Count > 1)
            return new ManagerSelectionResult(RootManagerKind.Ambiguous, null, detected.Select(d => d.Kind).ToList(),
                "Multiple root manager daemons detected. Choose which one owns the modules.");

        var only = detected[0];
        return new ManagerSelectionResult(only.Kind, only, detected.Select(d => d.Kind).ToList(), null);
    }
}

public sealed record ManagerSelectionResult(
    RootManagerKind Kind,
    IRootManagerAdapter? Adapter,
    IReadOnlyList<RootManagerKind> Detected,
    string? Message);
