using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RootModuleVault.Core.Adapters;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Composition;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Storage;
using RootModuleVault.Desktop.Services;

namespace RootModuleVault.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const double ExpandedAdbLogHeight = 200;
    private const double CollapsedAdbLogHeight = 36;
    private readonly IDialogService _dialogs;
    private AppServices? _services;
    private IRootManagerAdapter? _adapter;
    private string? _serial;
    private double _savedAdbLogHeight = ExpandedAdbLogHeight;

    public MainViewModel(IDialogService? dialogs = null)
    {
        _dialogs = dialogs ?? new UiDialogService();
        AdbLog = new AdbCommandLog();
        DataPath = AppPaths.DataRoot;
        LibrariesPath = AppPaths.LibrariesRoot;
        var migrated = AppPaths.TryMigrateLegacyLibraries();
        Status = migrated is not null
            ? $"{migrated} Ready. Click Refresh Device."
            : "Ready. Click Refresh Device.";
        RefreshLibraries();
    }

    [ObservableProperty] public partial string Status { get; set; }
    [ObservableProperty] public partial string DataPath { get; set; } = "";
    [ObservableProperty] public partial string LibrariesPath { get; set; } = "";
    [ObservableProperty] public partial string DeviceSerial { get; set; } = "(none)";
    [ObservableProperty] public partial string DeviceModel { get; set; } = "";
    [ObservableProperty] public partial string ManagerLabel { get; set; } = "Manager: unknown";
    [ObservableProperty] public partial string LibraryName { get; set; } = "default";
    [ObservableProperty] public partial string SelectedLibrary { get; set; } = "default";
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial int BatchSizeChoice { get; set; } // 0=1, 1=3, 2=all
    [ObservableProperty] public partial RootManagerKind? OverrideManager { get; set; }
    [ObservableProperty] public partial ModuleRowViewModel? SelectedInstalledModule { get; set; }
    [ObservableProperty] public partial ModuleRowViewModel? SelectedLibraryModule { get; set; }
    [ObservableProperty] public partial bool IsAdbLogExpanded { get; set; } = true;
    [ObservableProperty] public partial double AdbLogPanelHeight { get; set; } = ExpandedAdbLogHeight;

    public double AdbLogPanelMinHeight => IsAdbLogExpanded ? 120 : CollapsedAdbLogHeight;

    /// <summary>Live ADB console (AvaloniaEdit; capped; no undo/scrollback history).</summary>
    public AdbCommandLog AdbLog { get; }

    public ObservableCollection<ModuleRowViewModel> Modules { get; } = [];
    public ObservableCollection<ModuleRowViewModel> LibraryModules { get; } = [];
    public ObservableCollection<string> Libraries { get; } = [];
    public ObservableCollection<RootManagerKind> ManagerChoices { get; } =
    [
        RootManagerKind.Magisk,
        RootManagerKind.KernelSu,
        RootManagerKind.APatch
    ];

    partial void OnIsAdbLogExpandedChanged(bool value)
    {
        if (value)
        {
            AdbLogPanelHeight = _savedAdbLogHeight >= 120 ? _savedAdbLogHeight : ExpandedAdbLogHeight;
        }
        else
        {
            if (AdbLogPanelHeight >= 120)
                _savedAdbLogHeight = AdbLogPanelHeight;
            AdbLogPanelHeight = CollapsedAdbLogHeight;
        }

        OnPropertyChanged(nameof(AdbLogPanelMinHeight));
    }

    partial void OnAdbLogPanelHeightChanged(double value)
    {
        if (IsAdbLogExpanded && value >= 120)
            _savedAdbLogHeight = value;
    }

    [RelayCommand]
    private async Task RefreshDeviceAsync()
    {
        try
        {
            EnsureServices();
            var devices = await _services!.Adb.ListDevicesAsync();
            var device = devices.FirstOrDefault(d => d.State == "device");
            if (device.Serial is null)
            {
                Status = "No ADB device in 'device' state.";
                DeviceSerial = "(none)";
                return;
            }

            _serial = device.Serial;
            DeviceSerial = device.Serial;
            DeviceModel = await _services.Adb.GetPropAsync(device.Serial, "ro.product.model") ?? "";
            await ResolveManagerAsync();
            await ReloadModulesAsync();
            Status = $"Connected to {DeviceSerial} ({DeviceModel}).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ApplyManagerOverrideAsync()
    {
        try
        {
            EnsureServices();
            if (_serial is null)
            {
                Status = "Connect a device first.";
                return;
            }
            await ResolveManagerAsync();
            await ReloadModulesAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ReloadModulesAsync()
    {
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "No device/manager selected.";
                return;
            }

            Modules.Clear();
            var list = await _adapter.ListModulesAsync(_serial);
            foreach (var m in list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
                Modules.Add(new ModuleRowViewModel(m));
            Status = $"Listed {Modules.Count} module(s). Loading banners…";
            await EnrichBannersAsync(Modules, useDevice: true);
            Status = $"Listed {Modules.Count} module(s).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private void ClearAdbLog()
        => AdbLog.Clear();

    [RelayCommand]
    private async Task SaveLibraryAsync()
    {
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            var modules = Modules.Select(m => m.Module).ToList();
            var progress = new Progress<string>(msg => ProgressText = msg);
            var manifest = await _services!.LibraryStore.SaveFromDeviceAsync(_serial, LibraryName, modules, progress: progress);
            RefreshLibraries();
            SelectedLibrary = LibraryName;
            await LoadLibraryAsync();
            var extrasNote = manifest.Extras?.LspdArchive is not null
                ? " LSPosed scopes backed up."
                : " (no LSPosed scopes found — open LSPosed once and re-save).";
            if (manifest.Extras?.ModuleData is { Count: > 0 } md)
                extrasNote += $" Module data dirs: {md.Count}.";
            Status = $"Saved library '{LibraryName}' with {manifest.Modules.Count} module(s).{extrasNote}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task LoadLibraryAsync()
    {
        try
        {
            EnsureServices();
            LibraryModules.Clear();
            var name = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
            var manifest = _services!.LibraryStore.Load(name);
            foreach (var entry in manifest.Modules)
            {
                var isMeta = entry.IsMetamodule || entry.RequiresRebootBeforeNextInstall;
                if (!isMeta)
                {
                    try
                    {
                        var zip = _services.LibraryStore.GetZipFullPath(name, entry);
                        if (File.Exists(zip))
                        {
                            var hints = RootModuleVault.Core.Parsing.ModuleInstallerProbe.InspectZip(zip);
                            isMeta = hints.IsMetamodule;
                            entry.IsMetamodule = hints.IsMetamodule;
                            entry.HasMetaInstallScript = hints.HasMetaInstallScript;
                            entry.RequiresRebootBeforeNextInstall = hints.RequiresRebootBeforeNextInstall;
                        }
                    }
                    catch { /* ignore */ }
                }

                byte[]? bannerBytes = null;
                var bannerPath = _services.LibraryStore.GetBannerFullPath(name, entry);
                if (bannerPath is not null && File.Exists(bannerPath))
                    bannerBytes = await File.ReadAllBytesAsync(bannerPath);

                var info = new ModuleInfo
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    Version = entry.Version,
                    VersionCode = entry.VersionCode,
                    Author = entry.Author,
                    Description = $"{entry.Description}\n[{entry.Origin}] {entry.AcquisitionPath}\nSHA256:{entry.Sha256}",
                    UpdateJson = entry.UpdateJson,
                    SourceHost = entry.SourceHost,
                    BannerUrl = entry.BannerUrl,
                    WebuiIcon = entry.WebuiIcon,
                    SizeBytes = entry.SizeBytes,
                    Enabled = entry.Enabled,
                    PendingRemove = entry.PendingRemove,
                    PendingUpdate = entry.PendingUpdate,
                    IsMetamodule = entry.IsMetamodule,
                    HasMetaInstallScript = entry.HasMetaInstallScript,
                    RequiresRebootBeforeNextInstall = entry.RequiresRebootBeforeNextInstall || isMeta,
                    BannerBytes = bannerBytes
                };
                LibraryModules.Add(new ModuleRowViewModel(info, bannerBytes));
            }

            Status = $"Loaded library '{name}' ({LibraryModules.Count}). Resolving banners…";
            await EnrichBannersAsync(LibraryModules, useDevice: false);
            Status = $"Loaded library '{name}' ({LibraryModules.Count}).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task RemoveSelectedAsync(ModuleRowViewModel? row)
    {
        row ??= SelectedInstalledModule;
        if (row is null) return;
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null) return;
            if (!await _dialogs.ConfirmAsync("Remove module", $"Mark '{row.Id}' for removal on next reboot?"))
                return;
            await _adapter.RemoveAsync(_serial, row.Id);
            Status = $"Marked {row.Id} for removal.";
            await ReloadModulesAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ToggleDisabledAsync(ModuleRowViewModel? row)
    {
        row ??= SelectedInstalledModule;
        if (row is null) return;
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null) return;

            var disable = row.Module.Enabled;
            var action = disable ? "Disable" : "Enable";
            if (!await _dialogs.ConfirmAsync(
                    $"{action} module",
                    $"{action} '{row.Id}'? Takes effect after reboot on most managers."))
                return;

            await _adapter.SetDisabledAsync(_serial, row.Id, disable);
            Status = disable ? $"Disabled {row.Id}." : $"Enabled {row.Id}.";
            await ReloadModulesAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task RemoveAllAsync()
    {
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null) return;
            if (!await _dialogs.ConfirmAsync("Remove all", "Mark ALL modules for removal? On-disk library will NOT be deleted."))
                return;

            var progress = new Progress<string>(msg => ProgressText = msg);
            await _services!.RestoreEngine.RemoveAllWithRebootCheckpointAsync(
                _serial,
                _adapter,
                async msg => await _dialogs.ConfirmAsync("Reboot required", msg),
                progress);

            Status = "Remove-all complete and device rebooted.";
            await ReloadModulesAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task InstallFromLibraryAsync(ModuleRowViewModel? row)
    {
        row ??= SelectedLibraryModule;
        if (row is null) return;
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null) return;
            var lib = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
            var manifest = _services!.LibraryStore.Load(lib);
            var entry = manifest.Modules.FirstOrDefault(m => m.Id == row.Id)
                        ?? throw new InvalidOperationException("Module not in library.");
            var zip = _services.LibraryStore.GetZipFullPath(lib, entry);

            var hints = RootModuleVault.Core.Parsing.ModuleInstallerProbe.InspectZip(zip);
            if (hints.RequiresRebootBeforeNextInstall)
            {
                if (!await _dialogs.ConfirmAsync(
                        "Metamodule warning",
                        $"{hints.UserWarning}\n\nInstall '{entry.Id}' now?"))
                    return;
            }

            try
            {
                await _adapter.InstallAsync(_serial, zip);
            }
            catch (Exception ex) when (RootModuleVault.Core.Parsing.ModuleInstallerProbe.IsMetamoduleBlocked(ex.Message))
            {
                if (!await _dialogs.ConfirmAsync(
                        "Reboot required",
                        "KernelSU: \"A metamodule with custom installer is active\". Reboot now and retry this install?"))
                {
                    Status = ex.Message;
                    return;
                }

                await _services.Adb.RebootAsync(_serial);
                ProgressText = "Waiting for device after metamodule block...";
                await _services.Adb.WaitForDeviceAsync(_serial, TimeSpan.FromMinutes(5));
                await Task.Delay(5000);
                await _adapter.InstallAsync(_serial, zip);
            }

            if (!entry.Enabled)
                await _adapter.SetDisabledAsync(_serial, entry.Id, true);

            if (hints.RequiresRebootBeforeNextInstall)
            {
                Status = $"Installed metamodule {row.Id}. Reboot before installing anything else.";
                if (await _dialogs.ConfirmAsync("Reboot now?",
                        $"'{row.Id}' is a metamodule. Reboot now so further installs are not blocked?"))
                {
                    await _services.Adb.RebootAsync(_serial);
                    await _services.Adb.WaitForDeviceAsync(_serial, TimeSpan.FromMinutes(5));
                }
            }
            else
            {
                Status = $"Installed {row.Id}. Reboot may be required for it to become active.";
            }
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task StagedRestoreAsync()
    {
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null) return;
            var lib = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
            var batch = BatchSizeChoice switch
            {
                1 => 3,
                2 => int.MaxValue,
                _ => 1
            };

            var manifest = _services!.LibraryStore.Load(lib);
            var meta = manifest.Modules.Where(m => m.IsMetamodule || m.RequiresRebootBeforeNextInstall).Select(m => m.Id).ToList();
            // Also probe zips for older manifests missing flags
            if (meta.Count == 0)
            {
                foreach (var entry in manifest.Modules)
                {
                    try
                    {
                        var zip = _services.LibraryStore.GetZipFullPath(lib, entry);
                        if (File.Exists(zip) && RootModuleVault.Core.Parsing.ModuleInstallerProbe.InspectZip(zip).RequiresRebootBeforeNextInstall)
                            meta.Add(entry.Id);
                    }
                    catch { /* ignore */ }
                }
            }

            var warn = meta.Count > 0
                ? $"\n\nMetamodule(s) that force reboot before further installs: {string.Join(", ", meta)}."
                : "";
            if (!await _dialogs.ConfirmAsync("Staged restore",
                    $"Restore library '{lib}' in batches of {(batch == int.MaxValue ? "all" : batch.ToString())}? Device will reboot after each batch.{warn}"))
                return;

            var progress = new Progress<string>(msg => ProgressText = msg);
            await _services!.RestoreEngine.RestoreAsync(
                _serial,
                _adapter,
                lib,
                batch,
                async msg => await _dialogs.ConfirmAsync("Reboot checkpoint", msg),
                progress);

            Status = "Staged restore finished.";
            await ReloadModulesAsync();
            await LoadLibraryAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task ResolveManagerAsync()
    {
        var selection = await _services!.ManagerSelector.SelectAsync(_serial!, OverrideManager);
        if (selection.Kind == RootManagerKind.Ambiguous)
        {
            ManagerLabel = $"Ambiguous: {string.Join(", ", selection.Detected)}. Pick a manager override.";
            _adapter = null;
            Status = selection.Message ?? ManagerLabel;
            return;
        }

        if (selection.Adapter is null)
        {
            ManagerLabel = "Manager: none";
            _adapter = null;
            Status = selection.Message ?? "No root manager.";
            return;
        }

        _adapter = selection.Adapter;
        ManagerLabel = $"Manager: {selection.Kind}";
    }

    private void EnsureServices()
    {
        if (_services is not null) return;
        _services = AppServices.TryCreate(out var error, AdbLog);
        if (_services is null)
            throw new InvalidOperationException(error ?? "Failed to initialize services.");
    }

    private void RefreshLibraries()
    {
        Libraries.Clear();
        try
        {
            EnsureServices();
            foreach (var name in _services!.LibraryStore.ListLibraries())
                Libraries.Add(name);
        }
        catch
        {
            // adb may be missing at startup; ignore
        }
    }

    private async Task EnrichBannersAsync(IEnumerable<ModuleRowViewModel> rows, bool useDevice)
    {
        EnsureServices();
        var tasks = rows.Where(r => !r.HasBanner).Select(async row =>
        {
            try
            {
                var bytes = await _services!.BannerResolver.ResolveAsync(
                    row.Module,
                    useDevice ? _services.Adb : null,
                    useDevice ? _serial : null,
                    zipPath: null).ConfigureAwait(false);
                if (bytes is { Length: > 0 })
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => row.TrySetBanner(bytes));
            }
            catch
            {
                // Banners are best-effort.
            }
        });
        await Task.WhenAll(tasks);
    }
}
