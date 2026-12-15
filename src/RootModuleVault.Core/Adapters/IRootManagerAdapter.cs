using RootModuleVault.Core.Models;

namespace RootModuleVault.Core.Adapters;

public interface IRootManagerAdapter
{
    RootManagerKind Kind { get; }
    Task<bool> DetectAsync(string serial, CancellationToken ct = default);
    Task<IReadOnlyList<ModuleInfo>> ListModulesAsync(string serial, CancellationToken ct = default);
    Task InstallAsync(string serial, string localZipPath, CancellationToken ct = default);
    Task RemoveAsync(string serial, string moduleId, CancellationToken ct = default);
    Task RemoveAllAsync(string serial, CancellationToken ct = default);
    Task SetDisabledAsync(string serial, string moduleId, bool disabled, CancellationToken ct = default);
}
