using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RootModuleVault.Core.Adapters;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Composition;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Parsing;
using RootModuleVault.Core.Restore;
using RootModuleVault.Core.Storage;
using RootModuleVault.Desktop.Services;

namespace RootModuleVault.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const double ExpandedAdbLogHeight = 200;
    private const double CollapsedAdbLogHeight = 42;
    private readonly IDialogService _dialogs;
    private readonly ModuleRowActions _installedRowActions;
    private readonly ModuleRowActions _libraryRowActions;
    private AppSettings _settings;
    private AppServices? _services;
    private IRootManagerAdapter? _adapter;
    private string? _serial;
    private bool _hasLoadedDeviceModules;
    private double _savedAdbLogHeight = ExpandedAdbLogHeight;

    public MainViewModel(IDialogService? dialogs = null)
    {
        _dialogs = dialogs ?? new UiDialogService();
        _installedRowActions = new ModuleRowActions(
            ToggleDisabled: ToggleDisabledAsync,
            Remove: RemoveSelectedAsync,
            Update: UpdateInstalledModuleAsync,
            CheckUpdate: CheckSingleModuleUpdateAsync,
            OpenSourceRepository: OpenSourceRepository);
        _libraryRowActions = new ModuleRowActions(
            Install: InstallFromLibraryAsync,
            Update: UpdateLibraryModuleAsync,
            CheckUpdate: CheckSingleModuleUpdateAsync,
            OpenSourceRepository: OpenSourceRepository);
        _settings = AppSettingsStore.Load();
        AdbLog = new AdbCommandLog();
        DataPath = AppPaths.DataRoot;
        LibrariesPath = AppPaths.LibrariesRoot;
        SettingsFilePath = AppPaths.SettingsFilePath;
        AppVersion = ResolveAppVersion();
        UseCustomAdbPath = !string.IsNullOrWhiteSpace(_settings.AdbPath);
        CustomAdbPath = _settings.AdbPath ?? "";
        RefreshEffectiveAdbPath();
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
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedLibrary))]
    public partial string? SelectedLibrary { get; set; } = "default";
    public bool HasSelectedLibrary =>
        !string.IsNullOrWhiteSpace(SelectedLibrary)
        && Libraries.Any(l => string.Equals(l, SelectedLibrary, StringComparison.OrdinalIgnoreCase));
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial int BatchSizeChoice { get; set; } // 0=1, 1=3, 2=all
    [ObservableProperty] public partial RootManagerKind? OverrideManager { get; set; }
    [ObservableProperty] public partial ModuleRowViewModel? SelectedInstalledModule { get; set; }
    [ObservableProperty] public partial ModuleRowViewModel? SelectedLibraryModule { get; set; }
    [ObservableProperty] public partial bool IsAdbLogExpanded { get; set; } = true;
    [ObservableProperty] public partial double AdbLogPanelHeight { get; set; } = ExpandedAdbLogHeight;
    [ObservableProperty] public partial bool IsInstalledLoading { get; set; }
    [ObservableProperty] public partial string InstalledLoadingText { get; set; } = "";
    [ObservableProperty] public partial bool IsInstalledBusy { get; set; }
    [ObservableProperty] public partial string InstalledBusyText { get; set; } = "";
    [ObservableProperty] public partial bool IsLibraryLoading { get; set; }
    [ObservableProperty] public partial string LibraryLoadingText { get; set; } = "";
    [ObservableProperty] public partial bool IsLibraryBusy { get; set; }
    [ObservableProperty] public partial string LibraryBusyText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckedInstalledModules), nameof(InstalledSelectionSummary))]
    public partial int InstalledCheckedCount { get; set; }
    public bool HasCheckedInstalledModules => InstalledCheckedCount > 0;
    public string InstalledSelectionSummary => $"{InstalledCheckedCount} selected";
    [ObservableProperty] public partial bool CanBulkEnableInstalled { get; set; }
    [ObservableProperty] public partial bool CanBulkDisableInstalled { get; set; }
    [ObservableProperty] public partial bool CanBulkUpdateInstalled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckedLibraryModules), nameof(LibrarySelectionSummary))]
    public partial int LibraryCheckedCount { get; set; }
    public bool HasCheckedLibraryModules => LibraryCheckedCount > 0;
    public string LibrarySelectionSummary => $"{LibraryCheckedCount} selected";
    [ObservableProperty] public partial bool CanBulkUpdateLibrary { get; set; }

    // Settings & About
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseAutoDetectAdb))]
    public partial bool UseCustomAdbPath { get; set; }

    public bool UseAutoDetectAdb
    {
        get => !UseCustomAdbPath;
        set
        {
            if (UseCustomAdbPath == value)
                UseCustomAdbPath = !value;
        }
    }

    [ObservableProperty] public partial string CustomAdbPath { get; set; } = "";
    [ObservableProperty] public partial string EffectiveAdbPathDisplay { get; set; } = "";
    [ObservableProperty] public partial string SettingsFilePath { get; set; } = "";
    [ObservableProperty] public partial string AdbTestResult { get; set; } = "";
    [ObservableProperty] public partial bool IsTestingAdb { get; set; }

    public string AppVersion { get; }
    public string AboutSubtitle => ".NET 10 · Avalonia (Cross-Platform Fluent Theme)";
    public string AdbPathPlaceholder => OperatingSystem.IsWindows()
        ? @"C:\platform-tools\adb.exe"
        : "/usr/bin/adb";
    public string RepositoryUrl => "https://github.com/Jon2G/RootModuleVault";
    public string ReleasesUrl => "https://github.com/Jon2G/RootModuleVault/releases";
    public string IssuesUrl => "https://github.com/Jon2G/RootModuleVault/issues";

    partial void OnUseCustomAdbPathChanged(bool value)
    {
        RefreshEffectiveAdbPath();
        AdbTestResult = "";
    }

    partial void OnCustomAdbPathChanged(string value)
    {
        if (UseCustomAdbPath)
            RefreshEffectiveAdbPath();
    }

    public double AdbLogPanelMinHeight => IsAdbLogExpanded ? 120 : CollapsedAdbLogHeight;

    /// <summary>Live ADB console (Avalonia TextBox; capped; no undo/scrollback history).</summary>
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
        IsInstalledLoading = true;
        InstalledLoadingText = "Connecting to ADB device…";
        try
        {
            EnsureServices();
            var devices = await _services!.Adb.ListDevicesAsync();
            var device = devices.FirstOrDefault(d => d.State == "device");
            if (device.Serial is null)
            {
                _serial = null;
                _hasLoadedDeviceModules = false;
                ClearInstalledRows();
                RecomputeDeviceBackupDiff();
                Status = "No ADB device in 'device' state.";
                DeviceSerial = "(none)";
                return;
            }

            _serial = device.Serial;
            DeviceSerial = device.Serial;
            InstalledLoadingText = "Detecting root manager…";
            DeviceModel = await _services.Adb.GetPropAsync(device.Serial, "ro.product.model") ?? "";
            await ResolveManagerAsync();
            await ReloadModulesAsync();
            Status = $"Connected to {DeviceSerial} ({DeviceModel}).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledLoading = false;
        }
    }

    [RelayCommand]
    private async Task ApplyManagerOverrideAsync()
    {
        IsInstalledLoading = true;
        InstalledLoadingText = "Applying manager override…";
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
        finally
        {
            IsInstalledLoading = false;
        }
    }

    [RelayCommand]
    private async Task ReloadModulesAsync()
    {
        IsInstalledLoading = true;
        InstalledLoadingText = "Loading installed modules…";
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "No device/manager selected.";
                return;
            }

            ClearInstalledRows();
            var list = await _adapter.ListModulesAsync(_serial);
            foreach (var m in list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
                AddInstalledRow(new ModuleRowViewModel(m, _installedRowActions));
            _hasLoadedDeviceModules = true;
            RecomputeDeviceBackupDiff();
            IsInstalledLoading = false;

            IsInstalledBusy = true;
            InstalledBusyText = "Loading images…";
            Status = $"Listed {Modules.Count} module(s). Loading banners…";
            await EnrichBannersAsync(Modules, useDevice: true);

            InstalledBusyText = "Checking updates…";
            Status = $"Listed {Modules.Count} module(s). Checking updates…";
            var updatesFound = await CheckUpdatesForRowsAsync(Modules, forceRefresh: false);
            Status = updatesFound > 0
                ? $"Listed {Modules.Count} module(s). {updatesFound} update(s) available."
                : $"Listed {Modules.Count} module(s).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledLoading = false;
            IsInstalledBusy = false;
            InstalledBusyText = "";
        }
    }

    [RelayCommand]
    private void ClearAdbLog()
        => AdbLog.Clear();

    [RelayCommand]
    private async Task SaveLibraryAsync()
    {
        var name = LibraryName?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(name))
        {
            Status = "Enter or select a library name first.";
            return;
        }

        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            if (Libraries.Any(l => string.Equals(l, name, StringComparison.OrdinalIgnoreCase)))
            {
                if (!await _dialogs.ConfirmAsync(
                        "Overwrite library",
                        $"Library '{name}' already exists. Overwrite it with the current device modules?",
                        isDestructive: true))
                    return;
            }

            LibraryName = name;
            IsInstalledLoading = true;
            InstalledLoadingText = $"Saving library '{name}'…";

            var modules = Modules.Select(m => m.Module).ToList();
            var progress = new Progress<string>(msg => ProgressText = msg);
            var manifest = await _services!.LibraryStore.SaveFromDeviceAsync(_serial, name, modules, progress: progress);
            var savedFolder = _services.LibraryStore.GetLibraryFolderName(name);
            RefreshLibraries(selectLibrary: savedFolder);
            LibraryName = savedFolder;
            IsInstalledLoading = false;
            await LoadLibraryAsync();
            var extrasNote = manifest.Extras?.LspdArchive is not null
                ? " LSPosed scopes backed up."
                : " (no LSPosed scopes found — open LSPosed once and re-save).";
            if (manifest.Extras?.ModuleData is { Count: > 0 } md)
                extrasNote += $" Module data dirs: {md.Count}.";
            var skippedCount = manifest.Extras?.Warnings.Count(w => w.StartsWith("Skipped module during save:", StringComparison.Ordinal)) ?? 0;
            if (skippedCount > 0)
                extrasNote += $" Skipped {skippedCount} module(s) — check ADB log.";
            Status = $"Saved library '{savedFolder}' with {manifest.Modules.Count} module(s).{extrasNote}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledLoading = false;
            ProgressText = "";
        }
    }

    [RelayCommand]
    private async Task DeleteLibraryAsync()
    {
        var name = SelectedLibrary?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(name)
            || !Libraries.Any(l => string.Equals(l, name, StringComparison.OrdinalIgnoreCase)))
        {
            Status = "Select a saved library to delete.";
            return;
        }

        try
        {
            EnsureServices();
            if (!await _dialogs.ConfirmAsync(
                    "Delete library",
                    $"Permanently delete library '{name}' and all its backed-up zips and extras from disk? This cannot be undone.",
                    isDestructive: true))
                return;

            var deleted = _services!.LibraryStore.DeleteLibrary(name);
            if (!deleted)
            {
                Status = $"Library '{name}' was not found on disk.";
                RefreshLibraries();
                return;
            }

            ClearLibraryRows();
            RecomputeDeviceBackupDiff();
            RefreshLibraries();
            Status = $"Deleted library '{name}'.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task LoadLibraryAsync()
    {
        var name = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
        IsLibraryLoading = true;
        LibraryLoadingText = $"Loading library '{name}'…";
        try
        {
            await Task.Yield();
            EnsureServices();
            ClearLibraryRows();
            var manifest = _services!.LibraryStore.Load(name);
            var zipPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in manifest.Modules)
            {
                var zip = _services.LibraryStore.GetZipFullPath(name, entry);
                var zipExists = File.Exists(zip);
                if (zipExists)
                    zipPaths[entry.Id] = zip;

                var isMeta = entry.IsMetamodule || entry.RequiresRebootBeforeNextInstall;
                if (!isMeta && zipExists)
                {
                    try
                    {
                        var hints = RootModuleVault.Core.Parsing.ModuleInstallerProbe.InspectZip(zip);
                        isMeta = hints.IsMetamodule;
                        entry.IsMetamodule = hints.IsMetamodule;
                        entry.HasMetaInstallScript = hints.HasMetaInstallScript;
                        entry.RequiresRebootBeforeNextInstall = hints.RequiresRebootBeforeNextInstall;
                    }
                    catch { /* ignore */ }
                }

                if (zipExists
                    && (string.IsNullOrWhiteSpace(entry.BannerUrl)
                        || string.IsNullOrWhiteSpace(entry.WebuiIcon)
                        || string.IsNullOrWhiteSpace(entry.RepositoryUrl)))
                {
                    HydrateMetadataFromZip(zip, entry);
                }

                byte[]? bannerBytes = null;
                byte[]? iconBytes = null;
                var bannerPath = _services.LibraryStore.GetBannerFullPath(name, entry);
                var iconPath = _services.LibraryStore.GetIconFullPath(name, entry);
                var hasExplicitIconFile = iconPath is not null && File.Exists(iconPath);
                if (hasExplicitIconFile)
                    iconBytes = await File.ReadAllBytesAsync(iconPath!);

                byte[]? legacyBannerFileBytes = null;
                if (bannerPath is not null && File.Exists(bannerPath))
                {
                    var raw = await File.ReadAllBytesAsync(bannerPath);
                    if (hasExplicitIconFile || !string.IsNullOrWhiteSpace(entry.BannerUrl))
                        bannerBytes = raw;
                    else
                        legacyBannerFileBytes = raw;
                }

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
                    RepositoryUrl = entry.RepositoryUrl,
                    BannerUrl = entry.BannerUrl,
                    WebuiIcon = entry.WebuiIcon,
                    SizeBytes = entry.SizeBytes,
                    Enabled = entry.Enabled,
                    PendingRemove = entry.PendingRemove,
                    PendingUpdate = entry.PendingUpdate,
                    IsMetamodule = entry.IsMetamodule,
                    HasMetaInstallScript = entry.HasMetaInstallScript,
                    RequiresRebootBeforeNextInstall = entry.RequiresRebootBeforeNextInstall || isMeta,
                    BannerBytes = bannerBytes,
                    IconBytes = iconBytes
                };
                var rowVm = new ModuleRowViewModel(info, _libraryRowActions, bannerBytes, iconBytes);
                if (legacyBannerFileBytes is { Length: > 0 })
                    rowVm.TrySetLegacyMedia(legacyBannerFileBytes);
                AddLibraryRow(rowVm);
            }

            RecomputeDeviceBackupDiff();
            IsLibraryLoading = false;

            IsLibraryBusy = true;
            LibraryBusyText = "Loading images…";
            Status = $"Loaded library '{name}' ({LibraryModules.Count}). Resolving banners…";
            await EnrichBannersAsync(LibraryModules, useDevice: false, zipPaths);

            LibraryBusyText = "Checking updates…";
            Status = $"Loaded library '{name}' ({LibraryModules.Count}). Checking updates…";
            var updatesFound = await CheckUpdatesForRowsAsync(LibraryModules, forceRefresh: false);
            Status = updatesFound > 0
                ? $"Loaded library '{name}' ({LibraryModules.Count}). {updatesFound} update(s) available."
                : $"Loaded library '{name}' ({LibraryModules.Count}).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsLibraryLoading = false;
            IsLibraryBusy = false;
            LibraryBusyText = "";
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
            if (!await _dialogs.ConfirmAsync(
                    "Remove module",
                    $"Mark '{row.Id}' for removal on next reboot?",
                    isDestructive: true))
                return;
            row.BeginBusy("Removing…");
            try
            {
                await _adapter.RemoveAsync(_serial, row.Id);
            }
            finally
            {
                row.EndBusy();
            }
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

            row.BeginBusy(disable ? "Disabling…" : "Enabling…");
            try
            {
                await _adapter.SetDisabledAsync(_serial, row.Id, disable);
            }
            finally
            {
                row.EndBusy();
            }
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
            if (!await _dialogs.ConfirmAsync(
                    "Remove all",
                    "Mark ALL modules for removal? On-disk library will NOT be deleted.",
                    isDestructive: true))
                return;

            IsInstalledLoading = true;
            InstalledLoadingText = "Removing all modules…";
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
        finally
        {
            IsInstalledLoading = false;
            ProgressText = "";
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
            row.BeginBusy("Installing…");
            bool installed;
            try
            {
                installed = await InstallZipWithMetamoduleHandlingAsync(
                    zip,
                    entry.Id,
                    disableAfterInstall: !entry.Enabled,
                    confirmActionLabel: $"Install '{entry.Id}' now?");
            }
            finally
            {
                row.EndBusy();
            }
            if (!installed)
                return;

            await ReloadModulesAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task CheckInstalledUpdatesAsync()
    {
        IsInstalledBusy = true;
        InstalledBusyText = "Checking updates…";
        try
        {
            EnsureServices();
            if (Modules.Count == 0)
            {
                Status = "No installed modules loaded.";
                return;
            }

            Status = "Checking updates for installed modules…";
            var count = await CheckUpdatesForRowsAsync(Modules, forceRefresh: true);
            Status = count > 0
                ? $"Checked {Modules.Count} installed module(s): {count} update(s) available."
                : $"Checked {Modules.Count} installed module(s): all up to date.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledBusy = false;
            InstalledBusyText = "";
        }
    }

    [RelayCommand]
    private async Task CheckLibraryUpdatesAsync()
    {
        IsLibraryBusy = true;
        LibraryBusyText = "Checking updates…";
        try
        {
            EnsureServices();
            if (LibraryModules.Count == 0)
            {
                Status = "No library modules loaded.";
                return;
            }

            Status = "Checking updates for backed-up modules…";
            var count = await CheckUpdatesForRowsAsync(LibraryModules, forceRefresh: true);
            Status = count > 0
                ? $"Checked {LibraryModules.Count} library module(s): {count} update(s) available."
                : $"Checked {LibraryModules.Count} library module(s): all up to date.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsLibraryBusy = false;
            LibraryBusyText = "";
        }
    }

    [RelayCommand]
    private async Task CheckSingleModuleUpdateAsync(ModuleRowViewModel? row)
    {
        if (row is null)
            return;

        if (!row.CanCheckUpdate)
        {
            Status = $"'{row.Name}' has no updateJson URL.";
            return;
        }

        try
        {
            EnsureServices();
            row.IsCheckingUpdate = true;
            row.BeginBusy("Checking update…");
            Status = $"Checking update for '{row.Name}'…";
            var remote = await _services!.UpdateJsonFetcher.CheckUpdateAsync(row.Module.UpdateJson, forceRefresh: true);
            row.ApplyRemoteUpdate(remote);

            if (remote?.Error is not null)
                Status = $"Update check failed for '{row.Name}': {remote.Error}";
            else if (row.HasRemoteUpdate)
                Status = $"Update available for '{row.Name}': {row.LatestRemoteVersion ?? $"#{row.LatestRemoteVersionCode}"} (current: {row.Version}).";
            else
                Status = $"'{row.Name}' is up to date ({row.Version}).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            row.IsCheckingUpdate = false;
            row.EndBusy();
        }
    }

    [RelayCommand]
    private async Task UpdateInstalledModuleAsync(ModuleRowViewModel? row)
    {
        row ??= SelectedInstalledModule;
        if (row is null)
            return;

        row.BeginBusy("Updating…");
        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            if (!row.HasRemoteUpdate && row.CanCheckUpdate)
            {
                var remote = await _services!.UpdateJsonFetcher.CheckUpdateAsync(row.Module.UpdateJson, forceRefresh: true);
                row.ApplyRemoteUpdate(remote);
            }

            if (row.HasRemoteUpdate && !string.IsNullOrWhiteSpace(row.LatestRemoteZipUrl))
            {
                var targetVersion = row.LatestRemoteVersion ?? $"#{row.LatestRemoteVersionCode}";
                if (!await _dialogs.ConfirmAsync(
                        "Update module on device",
                        $"Download and install '{row.Name}' ({row.Version} → {targetVersion}) on device?"))
                    return;

                var tempZip = Path.Combine(
                    Path.GetTempPath(),
                    "RootModuleVault",
                    "updates",
                    $"{row.Id}-{Guid.NewGuid():N}.zip");
                try
                {
                    ProgressText = $"Downloading {row.Id} {targetVersion}…";
                    var download = await _services!.UpdateJsonFetcher.DownloadLatestZipAsync(
                        row.Id,
                        row.LatestRemoteZipUrl,
                        tempZip);
                    if (!download.Success || download.ZipPath is null)
                    {
                        Status = download.Error ?? $"Failed to download update for '{row.Id}'.";
                        return;
                    }

                    ProgressText = $"Installing {row.Id} {targetVersion}…";
                    var installed = await InstallZipWithMetamoduleHandlingAsync(
                        download.ZipPath,
                        row.Id,
                        disableAfterInstall: !row.Module.Enabled,
                        confirmActionLabel: $"Install updated '{row.Id}' ({targetVersion}) now?");
                    if (!installed)
                        return;

                    ProgressText = "";
                    await ReloadModulesAsync();
                    Status = $"Updated '{row.Name}' to {targetVersion} on device. Reboot may be required.";
                }
                finally
                {
                    try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* ignore */ }
                }

                return;
            }

            if (row.IsOutdatedVsPeer)
            {
                var lib = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
                var manifest = _services!.LibraryStore.Load(lib);
                var entry = manifest.Modules.FirstOrDefault(m =>
                    string.Equals(m.Id, row.Id, StringComparison.OrdinalIgnoreCase));
                if (entry is not null)
                {
                    var zip = _services.LibraryStore.GetZipFullPath(lib, entry);
                    if (File.Exists(zip))
                    {
                        if (!await _dialogs.ConfirmAsync(
                                "Update module from backup",
                                $"Install newer backup copy of '{row.Name}' ({row.Version} → {entry.Version}) from library '{lib}' onto device?"))
                            return;

                        var installed = await InstallZipWithMetamoduleHandlingAsync(
                            zip,
                            entry.Id,
                            disableAfterInstall: !row.Module.Enabled,
                            confirmActionLabel: $"Install '{entry.Id}' ({entry.Version}) from backup now?");
                        if (!installed)
                            return;

                        await ReloadModulesAsync();
                        Status = $"Updated '{row.Name}' to {entry.Version} from library '{lib}'.";
                        return;
                    }
                }
            }

            Status = $"No newer update available for '{row.Name}'.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            row.EndBusy();
            ProgressText = "";
        }
    }

    [RelayCommand]
    private async Task UpdateLibraryModuleAsync(ModuleRowViewModel? row)
    {
        row ??= SelectedLibraryModule;
        if (row is null)
            return;

        row.BeginBusy("Updating backup…");
        try
        {
            EnsureServices();
            var lib = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;

            if (!row.HasRemoteUpdate && row.CanCheckUpdate)
            {
                var remote = await _services!.UpdateJsonFetcher.CheckUpdateAsync(row.Module.UpdateJson, forceRefresh: true);
                row.ApplyRemoteUpdate(remote);
            }

            if (row.HasRemoteUpdate && !string.IsNullOrWhiteSpace(row.LatestRemoteZipUrl))
            {
                var targetVersion = row.LatestRemoteVersion ?? $"#{row.LatestRemoteVersionCode}";
                if (!await _dialogs.ConfirmAsync(
                        "Update module in backup",
                        $"Download '{row.Name}' ({row.Version} → {targetVersion}) into library '{lib}'?"))
                    return;

                var tempZip = Path.Combine(
                    Path.GetTempPath(),
                    "RootModuleVault",
                    "updates",
                    $"{row.Id}-{Guid.NewGuid():N}.zip");
                try
                {
                    ProgressText = $"Downloading {row.Id} {targetVersion}…";
                    var download = await _services!.UpdateJsonFetcher.DownloadLatestZipAsync(
                        row.Id,
                        row.LatestRemoteZipUrl,
                        tempZip);
                    if (!download.Success || download.ZipPath is null)
                    {
                        Status = download.Error ?? $"Failed to download update for '{row.Id}'.";
                        return;
                    }

                    ProgressText = $"Updating {row.Id} in library '{lib}'…";
                    var updated = await _services.LibraryStore.UpdateModuleFromZipAsync(
                        lib,
                        row.Id,
                        download.ZipPath,
                        download.AcquisitionPath,
                        download.Origin);
                    await LoadLibraryAsync();
                    Status = $"Updated '{updated.Name}' in library '{lib}' to {updated.Version}.";
                }
                finally
                {
                    try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* ignore */ }
                }

                return;
            }

            if (_serial is not null && _hasLoadedDeviceModules)
            {
                var deviceRow = Modules.FirstOrDefault(m =>
                    string.Equals(m.Id, row.Id, StringComparison.OrdinalIgnoreCase));
                if (deviceRow is not null
                    && ModuleVersionComparer.IsOutdated(
                        row.Module.VersionCode,
                        row.Module.Version,
                        deviceRow.Module.VersionCode,
                        deviceRow.Module.Version))
                {
                    if (!await _dialogs.ConfirmAsync(
                            "Update backup from device",
                            $"Update '{row.Name}' in library '{lib}' from the connected device ({row.Version} → {deviceRow.Version})?"))
                        return;

                    ProgressText = $"Packaging {row.Id} from device into '{lib}'…";
                    var updated = await _services!.LibraryStore.UpdateModuleFromDeviceAsync(
                        _serial,
                        lib,
                        deviceRow.Module);
                    await LoadLibraryAsync();
                    Status = $"Updated '{updated.Name}' in library '{lib}' from device ({updated.Version}).";
                    return;
                }
            }

            Status = $"No newer online or device version available for '{row.Name}'.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            row.EndBusy();
            ProgressText = "";
        }
    }

    [RelayCommand]
    private void SelectAllInstalled()
    {
        foreach (var row in Modules)
            row.IsChecked = true;
        UpdateInstalledSelectionState();
    }

    [RelayCommand]
    private void ClearInstalledSelection()
    {
        foreach (var row in Modules)
            row.IsChecked = false;
        UpdateInstalledSelectionState();
    }

    [RelayCommand]
    private void SelectAllLibrary()
    {
        foreach (var row in LibraryModules)
            row.IsChecked = true;
        UpdateLibrarySelectionState();
    }

    [RelayCommand]
    private void ClearLibrarySelection()
    {
        foreach (var row in LibraryModules)
            row.IsChecked = false;
        UpdateLibrarySelectionState();
    }

    [RelayCommand]
    private async Task BulkEnableInstalledAsync()
    {
        var targets = Modules.Where(r => r.IsChecked && !r.IsEnabled).ToList();
        if (targets.Count == 0)
            return;

        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            if (!await _dialogs.ConfirmAsync(
                    "Enable selected modules",
                    $"Enable {targets.Count} module(s)? Takes effect after reboot on most managers.\n\n{FormatModuleListPreview(targets)}"))
                return;

            IsInstalledBusy = true;
            var succeeded = 0;
            var failed = new List<string>();
            for (var i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                InstalledBusyText = $"Enabling {i + 1}/{targets.Count}: {row.Id}…";
                row.BeginBusy("Enabling…");
                try
                {
                    await _adapter.SetDisabledAsync(_serial, row.Id, disabled: false);
                    succeeded++;
                }
                catch (Exception ex)
                {
                    failed.Add($"{row.Id}: {ex.Message}");
                }
                finally
                {
                    row.EndBusy();
                }
            }

            IsInstalledBusy = false;
            InstalledBusyText = "";
            await ReloadModulesAsync();
            Status = failed.Count == 0
                ? $"Enabled {succeeded} module(s). Reboot may be required."
                : $"Enabled {succeeded}/{targets.Count} module(s). Failed: {string.Join(" | ", failed)}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledBusy = false;
            InstalledBusyText = "";
        }
    }

    [RelayCommand]
    private async Task BulkDisableInstalledAsync()
    {
        var targets = Modules.Where(r => r.IsChecked && r.IsEnabled).ToList();
        if (targets.Count == 0)
            return;

        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            if (!await _dialogs.ConfirmAsync(
                    "Disable selected modules",
                    $"Disable {targets.Count} module(s)? Takes effect after reboot on most managers.\n\n{FormatModuleListPreview(targets)}"))
                return;

            IsInstalledBusy = true;
            var succeeded = 0;
            var failed = new List<string>();
            for (var i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                InstalledBusyText = $"Disabling {i + 1}/{targets.Count}: {row.Id}…";
                row.BeginBusy("Disabling…");
                try
                {
                    await _adapter.SetDisabledAsync(_serial, row.Id, disabled: true);
                    succeeded++;
                }
                catch (Exception ex)
                {
                    failed.Add($"{row.Id}: {ex.Message}");
                }
                finally
                {
                    row.EndBusy();
                }
            }

            IsInstalledBusy = false;
            InstalledBusyText = "";
            await ReloadModulesAsync();
            Status = failed.Count == 0
                ? $"Disabled {succeeded} module(s). Reboot may be required."
                : $"Disabled {succeeded}/{targets.Count} module(s). Failed: {string.Join(" | ", failed)}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledBusy = false;
            InstalledBusyText = "";
        }
    }

    [RelayCommand]
    private async Task BulkUninstallInstalledAsync()
    {
        var targets = Modules.Where(r => r.IsChecked).ToList();
        if (targets.Count == 0)
            return;

        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            if (!await _dialogs.ConfirmAsync(
                    "Uninstall selected modules",
                    $"Mark {targets.Count} module(s) for removal on next reboot? On-disk libraries will NOT be deleted.\n\n{FormatModuleListPreview(targets)}",
                    isDestructive: true))
                return;

            IsInstalledBusy = true;
            var succeeded = 0;
            var failed = new List<string>();
            for (var i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                InstalledBusyText = $"Removing {i + 1}/{targets.Count}: {row.Id}…";
                row.BeginBusy("Removing…");
                try
                {
                    await _adapter.RemoveAsync(_serial, row.Id);
                    succeeded++;
                }
                catch (Exception ex)
                {
                    failed.Add($"{row.Id}: {ex.Message}");
                }
                finally
                {
                    row.EndBusy();
                }
            }

            IsInstalledBusy = false;
            InstalledBusyText = "";
            await ReloadModulesAsync();
            Status = failed.Count == 0
                ? $"Marked {succeeded} module(s) for removal on next reboot."
                : $"Marked {succeeded}/{targets.Count} module(s) for removal. Failed: {string.Join(" | ", failed)}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledBusy = false;
            InstalledBusyText = "";
        }
    }

    [RelayCommand]
    private async Task BulkUpdateInstalledAsync()
    {
        var targets = Modules.Where(r => r.IsChecked && r.CanUpdate).ToList();
        if (targets.Count == 0)
            return;

        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            if (!await _dialogs.ConfirmAsync(
                    "Update selected modules on device",
                    $"Update {targets.Count} module(s) on device?\n\n{FormatModuleListPreview(targets)}"))
                return;

            var lib = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
            LibraryManifest? loadedManifest = null;
            try { loadedManifest = _services!.LibraryStore.Load(lib); } catch { /* optional */ }

            IsInstalledBusy = true;
            var succeeded = 0;
            var failed = new List<string>();

            for (var i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                InstalledBusyText = $"Updating {i + 1}/{targets.Count}: {row.Id}…";
                row.BeginBusy("Updating…");
                string? tempZip = null;
                try
                {
                    string? zipToInstall = null;
                    if (row.HasRemoteUpdate && !string.IsNullOrWhiteSpace(row.LatestRemoteZipUrl))
                    {
                        tempZip = Path.Combine(
                            Path.GetTempPath(),
                            "RootModuleVault",
                            "updates",
                            $"{row.Id}-{Guid.NewGuid():N}.zip");
                        var dl = await _services!.UpdateJsonFetcher.DownloadLatestZipAsync(row.Id, row.LatestRemoteZipUrl, tempZip);
                        if (!dl.Success || dl.ZipPath is null)
                            throw new InvalidOperationException(dl.Error ?? "Download failed.");
                        zipToInstall = dl.ZipPath;
                    }
                    else if (row.IsOutdatedVsPeer && loadedManifest is not null)
                    {
                        var entry = loadedManifest.Modules.FirstOrDefault(m =>
                            string.Equals(m.Id, row.Id, StringComparison.OrdinalIgnoreCase));
                        if (entry is not null)
                        {
                            var candidate = _services!.LibraryStore.GetZipFullPath(lib, entry);
                            if (File.Exists(candidate))
                                zipToInstall = candidate;
                        }
                    }

                    if (zipToInstall is null)
                        throw new InvalidOperationException("No update package found.");

                    var ok = await InstallZipWithMetamoduleHandlingAsync(
                        zipToInstall,
                        row.Id,
                        disableAfterInstall: !row.Module.Enabled,
                        confirmActionLabel: $"Install updated '{row.Id}' now?",
                        skipMetamodulePreConfirm: true);
                    if (ok)
                        succeeded++;
                }
                catch (Exception ex)
                {
                    failed.Add($"{row.Id}: {ex.Message}");
                }
                finally
                {
                    row.EndBusy();
                    if (tempZip is not null)
                    {
                        try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* ignore */ }
                    }
                }
            }

            IsInstalledBusy = false;
            InstalledBusyText = "";
            await ReloadModulesAsync();
            Status = failed.Count == 0
                ? $"Updated {succeeded} module(s) on device. Reboot may be required."
                : $"Updated {succeeded}/{targets.Count} module(s). Failed: {string.Join(" | ", failed)}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsInstalledBusy = false;
            InstalledBusyText = "";
            ProgressText = "";
        }
    }

    [RelayCommand]
    private async Task BulkInstallLibraryAsync()
    {
        var checkedRows = LibraryModules.Where(r => r.IsChecked).ToList();
        if (checkedRows.Count == 0)
            return;

        try
        {
            EnsureServices();
            if (_serial is null || _adapter is null)
            {
                Status = "Connect a device first.";
                return;
            }

            var lib = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
            var manifest = _services!.LibraryStore.Load(lib);
            var rowById = checkedRows
                .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var selectedEntries = manifest.Modules
                .Where(e => rowById.ContainsKey(e.Id))
                .ToList();
            if (selectedEntries.Count == 0)
            {
                Status = "No matching modules found in library manifest.";
                return;
            }

            foreach (var entry in selectedEntries)
            {
                if (entry.IsMetamodule && entry.RequiresRebootBeforeNextInstall)
                    continue;
                try
                {
                    var zip = _services.LibraryStore.GetZipFullPath(lib, entry);
                    if (File.Exists(zip))
                    {
                        var hints = ModuleInstallerProbe.InspectZip(zip);
                        entry.IsMetamodule |= hints.IsMetamodule;
                        entry.HasMetaInstallScript |= hints.HasMetaInstallScript;
                        entry.RequiresRebootBeforeNextInstall |= hints.RequiresRebootBeforeNextInstall;
                    }
                }
                catch { /* best-effort */ }
            }

            var ordered = StagedRestoreEngine.OrderForInstall(selectedEntries);
            var metamodules = ordered
                .Where(m => m.IsMetamodule || m.RequiresRebootBeforeNextInstall)
                .Select(m => m.Id)
                .ToList();
            var metaWarn = metamodules.Count > 0
                ? $"\n\nMetamodule(s) requiring a reboot before subsequent installs: {string.Join(", ", metamodules)}."
                : "";
            var orderedPreview = string.Join(", ", ordered.Take(8).Select(m => m.Name))
                                 + (ordered.Count > 8 ? $" (+{ordered.Count - 8} more)" : "");

            if (!await _dialogs.ConfirmAsync(
                    "Install selected modules",
                    $"Install {ordered.Count} module(s) from library '{lib}' in priority order?\n\n{orderedPreview}{metaWarn}"))
                return;

            IsLibraryBusy = true;
            var succeeded = 0;
            var failed = new List<string>();

            for (var i = 0; i < ordered.Count; i++)
            {
                var entry = ordered[i];
                var row = rowById[entry.Id];
                LibraryBusyText = $"Installing {i + 1}/{ordered.Count}: {entry.Id}…";
                row.BeginBusy("Installing…");
                try
                {
                    var zip = _services.LibraryStore.GetZipFullPath(lib, entry);
                    if (!File.Exists(zip))
                        throw new FileNotFoundException($"Missing zip for '{entry.Id}'.", zip);

                    var ok = await InstallZipWithMetamoduleHandlingAsync(
                        zip,
                        entry.Id,
                        disableAfterInstall: !entry.Enabled,
                        confirmActionLabel: $"Install '{entry.Id}' now?",
                        skipMetamodulePreConfirm: true);
                    if (ok)
                        succeeded++;
                }
                catch (Exception ex)
                {
                    failed.Add($"{entry.Id}: {ex.Message}");
                }
                finally
                {
                    row.EndBusy();
                }
            }

            IsLibraryBusy = false;
            LibraryBusyText = "";
            ClearLibrarySelection();
            await ReloadModulesAsync();
            Status = failed.Count == 0
                ? $"Installed {succeeded} module(s) from '{lib}'. Reboot may be required."
                : $"Installed {succeeded}/{ordered.Count} module(s). Failed: {string.Join(" | ", failed)}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsLibraryBusy = false;
            LibraryBusyText = "";
            ProgressText = "";
        }
    }

    [RelayCommand]
    private async Task BulkUpdateLibraryAsync()
    {
        var targets = LibraryModules.Where(r => r.IsChecked && r.CanUpdate).ToList();
        if (targets.Count == 0)
            return;

        try
        {
            EnsureServices();
            var lib = string.IsNullOrWhiteSpace(SelectedLibrary) ? LibraryName : SelectedLibrary;
            if (!await _dialogs.ConfirmAsync(
                    "Update selected modules in backup",
                    $"Update {targets.Count} module(s) in library '{lib}'?\n\n{FormatModuleListPreview(targets)}"))
                return;

            IsLibraryBusy = true;
            var succeeded = 0;
            var failed = new List<string>();

            for (var i = 0; i < targets.Count; i++)
            {
                var row = targets[i];
                LibraryBusyText = $"Updating backup {i + 1}/{targets.Count}: {row.Id}…";
                row.BeginBusy("Updating backup…");
                string? tempZip = null;
                try
                {
                    if (row.HasRemoteUpdate && !string.IsNullOrWhiteSpace(row.LatestRemoteZipUrl))
                    {
                        tempZip = Path.Combine(
                            Path.GetTempPath(),
                            "RootModuleVault",
                            "updates",
                            $"{row.Id}-{Guid.NewGuid():N}.zip");
                        var dl = await _services!.UpdateJsonFetcher.DownloadLatestZipAsync(row.Id, row.LatestRemoteZipUrl, tempZip);
                        if (!dl.Success || dl.ZipPath is null)
                            throw new InvalidOperationException(dl.Error ?? "Download failed.");

                        await _services.LibraryStore.UpdateModuleFromZipAsync(
                            lib,
                            row.Id,
                            dl.ZipPath,
                            dl.AcquisitionPath,
                            dl.Origin);
                        succeeded++;
                    }
                    else if (_serial is not null && _hasLoadedDeviceModules)
                    {
                        var deviceRow = Modules.FirstOrDefault(m =>
                            string.Equals(m.Id, row.Id, StringComparison.OrdinalIgnoreCase));
                        if (deviceRow is null
                            || !ModuleVersionComparer.IsOutdated(
                                row.Module.VersionCode,
                                row.Module.Version,
                                deviceRow.Module.VersionCode,
                                deviceRow.Module.Version))
                        {
                            throw new InvalidOperationException("No newer online or device version available.");
                        }

                        await _services!.LibraryStore.UpdateModuleFromDeviceAsync(_serial, lib, deviceRow.Module);
                        succeeded++;
                    }
                    else
                    {
                        throw new InvalidOperationException("No newer online or device version available.");
                    }
                }
                catch (Exception ex)
                {
                    failed.Add($"{row.Id}: {ex.Message}");
                }
                finally
                {
                    row.EndBusy();
                    if (tempZip is not null)
                    {
                        try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* ignore */ }
                    }
                }
            }

            IsLibraryBusy = false;
            LibraryBusyText = "";
            await LoadLibraryAsync();
            Status = failed.Count == 0
                ? $"Updated {succeeded} module(s) in library '{lib}'."
                : $"Updated {succeeded}/{targets.Count} module(s) in '{lib}'. Failed: {string.Join(" | ", failed)}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsLibraryBusy = false;
            LibraryBusyText = "";
            ProgressText = "";
        }
    }

    [RelayCommand]
    private void OpenSourceRepository(ModuleRowViewModel? row)
    {
        if (row is null || !ModuleSourceResolver.TryValidateHttpUrl(row.SourceRepositoryUrl, out var safeUrl) || safeUrl is null)
        {
            Status = row is null ? "No module selected." : $"No source repository URL available for '{row.Name}'.";
            return;
        }

        OpenExternalUrl(safeUrl);
    }

    [RelayCommand]
    private void OpenExternalUrl(string? url)
    {
        if (!ModuleSourceResolver.TryValidateHttpUrl(url, out var safeUrl) || safeUrl is null)
        {
            Status = "Invalid or unsupported URL.";
            return;
        }

        try
        {
            DesktopLauncher.OpenTarget(safeUrl);
            Status = $"Opened: {safeUrl}";
        }
        catch (Exception ex)
        {
            Status = $"Failed to open URL: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            DesktopLauncher.OpenTarget(AppPaths.DataRoot);
            Status = $"Opened data folder: {AppPaths.DataRoot}";
        }
        catch (Exception ex)
        {
            Status = $"Failed to open data folder: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task BrowseAdbPathAsync()
    {
        try
        {
            string? initialDir = null;
            if (!string.IsNullOrWhiteSpace(CustomAdbPath))
            {
                var candidate = Directory.Exists(CustomAdbPath)
                    ? CustomAdbPath
                    : Path.GetDirectoryName(CustomAdbPath);
                if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate))
                    initialDir = candidate;
            }

            var selected = await _dialogs.PickFileAsync("Select ADB executable", initialDir);
            if (!string.IsNullOrWhiteSpace(selected))
            {
                CustomAdbPath = selected;
                UseCustomAdbPath = true;
                AdbTestResult = "";
            }
        }
        catch (Exception ex)
        {
            Status = $"Failed to open file picker: {ex.Message}";
        }
    }

    [RelayCommand]
    private void SaveAdbSettings()
    {
        if (UseCustomAdbPath && string.IsNullOrWhiteSpace(CustomAdbPath))
        {
            AdbTestResult = "Enter or browse to an adb executable path, or choose Auto-detect.";
            Status = AdbTestResult;
            return;
        }

        var configured = UseCustomAdbPath ? CustomAdbPath.Trim() : null;
        var resolution = AdbDiscovery.ResolveAdbPath(configured);
        if (UseCustomAdbPath && resolution.Error is not null)
        {
            AdbTestResult = resolution.Error;
            Status = resolution.Error;
            return;
        }

        _settings = new AppSettings { AdbPath = configured };
        AppSettingsStore.Save(_settings);

        // Force AppServices to rebuild with the newly configured ADB executable.
        _services = null;
        _adapter = null;
        RefreshEffectiveAdbPath();
        RefreshLibraries();

        AdbTestResult = resolution.ResolvedPath is not null
            ? $"Saved. Active ADB: {resolution.ResolvedPath}"
            : "Saved (Auto-detect enabled; adb not currently found on PATH).";
        Status = AdbTestResult;
    }

    [RelayCommand]
    private void ResetAdbToAutoDetect()
    {
        UseCustomAdbPath = false;
        CustomAdbPath = "";
        _settings = new AppSettings { AdbPath = null };
        AppSettingsStore.Save(_settings);

        _services = null;
        _adapter = null;
        RefreshEffectiveAdbPath();
        RefreshLibraries();

        var resolution = AdbDiscovery.ResolveAdbPath(null);
        AdbTestResult = resolution.ResolvedPath is not null
            ? $"Reset to auto-detect: {resolution.ResolvedPath}"
            : "Reset to auto-detect (adb not currently found on PATH).";
        Status = AdbTestResult;
    }

    [RelayCommand]
    private async Task TestAdbAsync()
    {
        var configured = UseCustomAdbPath ? CustomAdbPath.Trim() : null;
        var resolution = AdbDiscovery.ResolveAdbPath(configured);
        if (resolution.ResolvedPath is null)
        {
            AdbTestResult = resolution.Error ?? "ADB executable not found.";
            Status = AdbTestResult;
            return;
        }

        IsTestingAdb = true;
        AdbTestResult = "Testing ADB…";
        try
        {
            var client = new AdbClient(resolution.ResolvedPath, AdbLog);
            var res = await client.GetVersionAsync();
            if (!res.Success)
            {
                AdbTestResult = $"ADB exited with code {res.ExitCode}: {res.Stderr.Trim()}";
                Status = AdbTestResult;
                return;
            }

            var firstLine = res.Stdout
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault() ?? "ADB responded cleanly.";
            AdbTestResult = $"OK — {firstLine}";
            Status = $"ADB test succeeded ({firstLine}).";
        }
        catch (Exception ex)
        {
            AdbTestResult = $"ADB test failed: {ex.Message}";
            Status = AdbTestResult;
        }
        finally
        {
            IsTestingAdb = false;
        }
    }

    private async Task<bool> InstallZipWithMetamoduleHandlingAsync(
        string zipPath,
        string moduleId,
        bool disableAfterInstall,
        string confirmActionLabel,
        bool skipMetamodulePreConfirm = false)
    {
        var hints = ModuleInstallerProbe.InspectZip(zipPath);
        if (!skipMetamodulePreConfirm && hints.RequiresRebootBeforeNextInstall)
        {
            if (!await _dialogs.ConfirmAsync(
                    "Metamodule warning",
                    $"{hints.UserWarning}\n\n{confirmActionLabel}"))
                return false;
        }

        try
        {
            await _adapter!.InstallAsync(_serial!, zipPath);
        }
        catch (Exception ex) when (ModuleInstallerProbe.IsMetamoduleBlocked(ex.Message))
        {
            if (!await _dialogs.ConfirmAsync(
                    "Reboot required",
                    "KernelSU: \"A metamodule with custom installer is active\". Reboot now and retry this install?"))
            {
                Status = ex.Message;
                return false;
            }

            await _services!.Adb.RebootAsync(_serial!);
            ProgressText = "Waiting for device after metamodule block...";
            await _services.Adb.WaitForDeviceAsync(_serial!, TimeSpan.FromMinutes(5));
            await Task.Delay(5000);
            await _adapter!.InstallAsync(_serial!, zipPath);
        }

        if (disableAfterInstall)
            await _adapter!.SetDisabledAsync(_serial!, moduleId, true);

        if (hints.RequiresRebootBeforeNextInstall)
        {
            Status = $"Installed metamodule {moduleId}. Reboot before installing anything else.";
            if (await _dialogs.ConfirmAsync("Reboot now?",
                    $"'{moduleId}' is a metamodule. Reboot now so further installs are not blocked?"))
            {
                await _services!.Adb.RebootAsync(_serial!);
                await _services.Adb.WaitForDeviceAsync(_serial!, TimeSpan.FromMinutes(5));
            }
        }
        else
        {
            Status = $"Installed {moduleId}. Reboot may be required for it to become active.";
        }

        return true;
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

            IsLibraryLoading = true;
            LibraryLoadingText = $"Running staged restore ('{lib}')…";
            var progress = new Progress<string>(msg => ProgressText = msg);
            await _services!.RestoreEngine.RestoreAsync(
                _serial,
                _adapter,
                lib,
                batch,
                async msg => await _dialogs.ConfirmAsync("Reboot checkpoint", msg),
                progress);

            Status = "Staged restore finished.";
            IsLibraryLoading = false;
            await ReloadModulesAsync();
            await LoadLibraryAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsLibraryLoading = false;
            ProgressText = "";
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
        _services = AppServices.TryCreate(out var error, AdbLog, _settings.AdbPath);
        if (_services is null)
            throw new InvalidOperationException(error ?? "Failed to initialize services.");
    }

    private void RefreshEffectiveAdbPath()
    {
        var configured = UseCustomAdbPath ? CustomAdbPath : null;
        var resolution = AdbDiscovery.ResolveAdbPath(configured);
        if (resolution.ResolvedPath is not null)
        {
            var mode = resolution.IsCustom ? "Custom" : "Auto-detected";
            EffectiveAdbPathDisplay = $"{mode}: {resolution.ResolvedPath}";
        }
        else
        {
            EffectiveAdbPathDisplay = resolution.Error ?? "ADB not found";
        }
    }

    private static string ResolveAppVersion()
    {
        var asm = Assembly.GetExecutingAssembly();
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }

        return asm.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    public void RefreshLibraries(string? selectLibrary = null)
    {
        List<string> latest = [];
        try
        {
            EnsureServices();
            latest = _services!.LibraryStore.ListLibraries().ToList();
        }
        catch
        {
            // adb may be missing at startup; ignore
            return;
        }

        var preservedLibraryName = LibraryName;
        var desiredSelected = !string.IsNullOrWhiteSpace(selectLibrary) ? selectLibrary : SelectedLibrary;

        // Diff in-place instead of Clear()+Add() so Avalonia ComboBox bindings never reset Text/SelectedItem.
        for (var i = Libraries.Count - 1; i >= 0; i--)
        {
            if (!latest.Any(n => string.Equals(n, Libraries[i], StringComparison.OrdinalIgnoreCase)))
                Libraries.RemoveAt(i);
        }

        for (var i = 0; i < latest.Count; i++)
        {
            var target = latest[i];
            var existingIdx = -1;
            for (var j = 0; j < Libraries.Count; j++)
            {
                if (string.Equals(Libraries[j], target, StringComparison.OrdinalIgnoreCase))
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx < 0)
                Libraries.Insert(Math.Min(i, Libraries.Count), target);
            else if (existingIdx != i)
                Libraries.Move(existingIdx, i);
        }

        LibraryName = preservedLibraryName;

        if (!string.IsNullOrWhiteSpace(desiredSelected)
            && Libraries.Any(l => string.Equals(l, desiredSelected, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedLibrary = Libraries.First(l => string.Equals(l, desiredSelected, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            SelectedLibrary = Libraries.FirstOrDefault() ?? "";
        }

        OnPropertyChanged(nameof(HasSelectedLibrary));
    }

    private async Task EnrichBannersAsync(
        IEnumerable<ModuleRowViewModel> rows,
        bool useDevice,
        IReadOnlyDictionary<string, string>? zipPaths = null)
    {
        EnsureServices();
        var targets = rows.Where(r => !r.HasBanner || !r.HasIcon).ToList();
        var tasks = targets.Select(async row =>
        {
            await RunOnUiAsync(() => row.BeginBusy("Loading image…")).ConfigureAwait(false);
            try
            {
                string? zipPath = null;
                zipPaths?.TryGetValue(row.Id, out zipPath);
                var media = await _services!.BannerResolver.ResolveMediaAsync(
                    row.Module,
                    useDevice ? _services.Adb : null,
                    useDevice ? _serial : null,
                    zipPath: zipPath).ConfigureAwait(false);
                if (media.BannerBytes is { Length: > 0 } || media.IconBytes is { Length: > 0 })
                {
                    await RunOnUiAsync(() =>
                    {
                        if (!row.HasBanner && media.BannerBytes is { Length: > 0 })
                            row.TrySetBanner(media.BannerBytes);
                        if (!row.HasIcon && media.IconBytes is { Length: > 0 })
                            row.TrySetIcon(media.IconBytes);
                    }).ConfigureAwait(false);
                }
            }
            catch
            {
                // Banners and icons are best-effort.
            }
            finally
            {
                await RunOnUiAsync(row.EndBusy).ConfigureAwait(false);
            }
        });
        await Task.WhenAll(tasks);
    }

    private void ClearInstalledRows()
    {
        var removed = Modules.ToArray();
        foreach (var row in removed)
            row.PropertyChanged -= OnInstalledRowPropertyChanged;
        Modules.Clear();
        foreach (var row in removed)
            row.Dispose();
        UpdateInstalledSelectionState();
    }

    private void AddInstalledRow(ModuleRowViewModel row)
    {
        row.PropertyChanged += OnInstalledRowPropertyChanged;
        Modules.Add(row);
    }

    private void ClearLibraryRows()
    {
        var removed = LibraryModules.ToArray();
        foreach (var row in removed)
            row.PropertyChanged -= OnLibraryRowPropertyChanged;
        LibraryModules.Clear();
        foreach (var row in removed)
            row.Dispose();
        UpdateLibrarySelectionState();
    }

    private void AddLibraryRow(ModuleRowViewModel row)
    {
        row.PropertyChanged += OnLibraryRowPropertyChanged;
        LibraryModules.Add(row);
    }

    private void OnInstalledRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModuleRowViewModel.IsChecked)
            or nameof(ModuleRowViewModel.CanUpdate)
            or nameof(ModuleRowViewModel.HasRemoteUpdate)
            or nameof(ModuleRowViewModel.IsOutdatedVsPeer)
            or nameof(ModuleRowViewModel.LatestRemoteZipUrl))
        {
            UpdateInstalledSelectionState();
        }
    }

    private void OnLibraryRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModuleRowViewModel.IsChecked)
            or nameof(ModuleRowViewModel.CanUpdate)
            or nameof(ModuleRowViewModel.HasRemoteUpdate)
            or nameof(ModuleRowViewModel.IsOutdatedVsPeer)
            or nameof(ModuleRowViewModel.LatestRemoteZipUrl))
        {
            UpdateLibrarySelectionState();
        }
    }

    private void UpdateInstalledSelectionState()
    {
        var count = 0;
        var canEnable = false;
        var canDisable = false;
        var canUpdate = false;

        foreach (var row in Modules)
        {
            if (!row.IsChecked)
                continue;
            count++;
            if (row.IsEnabled)
                canDisable = true;
            else
                canEnable = true;
            if (row.CanUpdate)
                canUpdate = true;
        }

        InstalledCheckedCount = count;
        CanBulkEnableInstalled = canEnable;
        CanBulkDisableInstalled = canDisable;
        CanBulkUpdateInstalled = canUpdate;
    }

    private void UpdateLibrarySelectionState()
    {
        var count = 0;
        var canUpdate = false;

        foreach (var row in LibraryModules)
        {
            if (!row.IsChecked)
                continue;
            count++;
            if (row.CanUpdate)
                canUpdate = true;
        }

        LibraryCheckedCount = count;
        CanBulkUpdateLibrary = canUpdate;
    }

    private static string FormatModuleListPreview(IReadOnlyList<ModuleRowViewModel> rows)
    {
        var preview = string.Join(", ", rows.Take(8).Select(r => r.Name));
        return rows.Count > 8 ? $"{preview} (+{rows.Count - 8} more)" : preview;
    }

    private void RecomputeDeviceBackupDiff()
    {
        var deviceById = Modules
            .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Module, StringComparer.OrdinalIgnoreCase);

        var libraryById = LibraryModules
            .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Module, StringComparer.OrdinalIgnoreCase);

        foreach (var libRow in LibraryModules)
        {
            deviceById.TryGetValue(libRow.Id, out var devicePeer);
            libRow.ApplyDeviceDiff(isLibraryRow: true, deviceLoaded: _hasLoadedDeviceModules, peerModule: devicePeer);
        }

        foreach (var devRow in Modules)
        {
            libraryById.TryGetValue(devRow.Id, out var libraryPeer);
            devRow.ApplyDeviceDiff(isLibraryRow: false, deviceLoaded: LibraryModules.Count > 0, peerModule: libraryPeer);
        }
    }

    private async Task<int> CheckUpdatesForRowsAsync(IEnumerable<ModuleRowViewModel> rows, bool forceRefresh)
    {
        EnsureServices();
        var targets = rows.Where(r => r.CanCheckUpdate).ToList();
        if (targets.Count == 0)
            return 0;

        using var throttle = new SemaphoreSlim(6);
        var tasks = targets.Select(async row =>
        {
            await throttle.WaitAsync().ConfigureAwait(false);
            await RunOnUiAsync(() =>
            {
                row.IsCheckingUpdate = true;
                row.BeginBusy("Checking update…");
            }).ConfigureAwait(false);
            try
            {
                var remote = await _services!.UpdateJsonFetcher
                    .CheckUpdateAsync(row.Module.UpdateJson, forceRefresh)
                    .ConfigureAwait(false);
                await RunOnUiAsync(() => row.ApplyRemoteUpdate(remote)).ConfigureAwait(false);
            }
            catch
            {
                // Update checks are best-effort.
            }
            finally
            {
                await RunOnUiAsync(() =>
                {
                    row.IsCheckingUpdate = false;
                    row.EndBusy();
                }).ConfigureAwait(false);
                throttle.Release();
            }
        });

        await Task.WhenAll(tasks);
        return targets.Count(r => r.HasRemoteUpdate);
    }

    private static Task RunOnUiAsync(Action action)
    {
        if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    private static void HydrateMetadataFromZip(string zipPath, LibraryModuleEntry entry)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var propEntry = archive.Entries.FirstOrDefault(e =>
                e.FullName.Equals("module.prop", StringComparison.OrdinalIgnoreCase)
                || e.FullName.EndsWith("/module.prop", StringComparison.OrdinalIgnoreCase));
            if (propEntry is null)
                return;

            using var reader = new StreamReader(propEntry.Open());
            var prop = ModulePropParser.Parse(reader.ReadToEnd());
            entry.BannerUrl ??= prop.Banner;
            entry.WebuiIcon ??= prop.WebuiIcon;
            entry.RepositoryUrl ??= prop.Repository;
        }
        catch
        {
            // Best-effort metadata hydration for older manifests.
        }
    }
}
