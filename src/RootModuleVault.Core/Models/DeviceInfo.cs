namespace RootModuleVault.Core.Models;

public sealed class DeviceInfo
{
    public required string Serial { get; init; }
    public string State { get; init; } = "";
    public string? Model { get; init; }
    public RootManagerKind Manager { get; init; } = RootManagerKind.None;
    public IReadOnlyList<RootManagerKind> DetectedManagers { get; init; } = [];
}
