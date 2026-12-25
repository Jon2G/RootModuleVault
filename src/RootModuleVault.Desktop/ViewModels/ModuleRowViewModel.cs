using System.IO;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Packaging;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Desktop.ViewModels;

public sealed record ModuleRowActions(
    Func<ModuleRowViewModel, Task>? ToggleDisabled = null,
    Func<ModuleRowViewModel, Task>? Remove = null,
    Func<ModuleRowViewModel, Task>? Install = null,
    Func<ModuleRowViewModel, Task>? Update = null,
    Func<ModuleRowViewModel, Task>? CheckUpdate = null,
    Action<ModuleRowViewModel>? OpenSourceRepository = null);

public sealed partial class ModuleRowViewModel : ObservableObject, IDisposable
{
    private readonly AsyncRelayCommand? _updateCommand;
    private readonly AsyncRelayCommand? _checkUpdateCommand;
    private readonly RelayCommand? _openSourceRepositoryCommand;
    private int _busyCount;
    private bool _disposed;

    public ModuleRowViewModel(
        ModuleInfo module,
        ModuleRowActions? actions = null,
        byte[]? bannerBytes = null,
        byte[]? iconBytes = null)
    {
        Module = module;
        SourceRepositoryUrl = ModuleSourceResolver.Resolve(module);

        ToggleDisabledCommand = actions?.ToggleDisabled is { } toggle
            ? new AsyncRelayCommand(() => toggle(this))
            : null;
        RemoveCommand = actions?.Remove is { } remove
            ? new AsyncRelayCommand(() => remove(this))
            : null;
        InstallCommand = actions?.Install is { } install
            ? new AsyncRelayCommand(() => install(this))
            : null;
        _updateCommand = actions?.Update is { } update
            ? new AsyncRelayCommand(() => update(this), () => CanUpdate)
            : null;
        _checkUpdateCommand = actions?.CheckUpdate is { } check
            ? new AsyncRelayCommand(() => check(this), () => CanCheckUpdate)
            : null;
        _openSourceRepositoryCommand = actions?.OpenSourceRepository is { } openRepo
            ? new RelayCommand(() => openRepo(this), () => HasSourceRepository)
            : null;

        if (bannerBytes is { Length: > 0 })
            TrySetBanner(bannerBytes);
        else if (module.BannerBytes is { Length: > 0 })
            TrySetBanner(module.BannerBytes);

        if (iconBytes is { Length: > 0 })
            TrySetIcon(iconBytes);
        else if (module.IconBytes is { Length: > 0 })
            TrySetIcon(module.IconBytes);
    }

    public ModuleInfo Module { get; }
    public ICommand? ToggleDisabledCommand { get; }
    public ICommand? RemoveCommand { get; }
    public ICommand? InstallCommand { get; }
    public ICommand? UpdateCommand => _updateCommand;
    public ICommand? CheckUpdateCommand => _checkUpdateCommand;
    public ICommand? OpenSourceRepositoryCommand => _openSourceRepositoryCommand;

    public string Id => Module.Id;
    public string Name => Module.Name;
    public string Version => Module.Version;
    public string Author => Module.Author;
    public string AuthorDisplay => string.IsNullOrWhiteSpace(Module.Author) ? "" : $"Author: {Module.Author}";
    public string Description => Module.Description;
    public string State => Module.DisplayState;
    public string Source => Module.SourceHost ?? "";
    public string SourceDisplay => string.IsNullOrWhiteSpace(Module.SourceHost) ? "" : $"Source: {Module.SourceHost}";
    public string Size => Module.SizeBytes is long b and > 0 ? FormatSize(b) : "";
    public string StatusKind => Module.PendingRemove
        ? "PendingRemove"
        : Module.PendingUpdate
            ? "PendingUpdate"
            : Module.Enabled
                ? "Enabled"
                : "Disabled";
    public bool IsMetamodule => Module.IsMetamodule;
    public bool RequiresRebootBeforeNextInstall => Module.RequiresRebootBeforeNextInstall;
    public bool IsEnabled => Module.Enabled;
    public bool IsDisabled => !Module.Enabled;
    public string EnableDisableLabel => Module.Enabled ? "Disable" : "Enable";
    public bool CanCheckUpdate => !string.IsNullOrWhiteSpace(Module.UpdateJson);
    public bool HasSourceRepository => !string.IsNullOrWhiteSpace(SourceRepositoryUrl);
    public bool CanUpdate => (HasRemoteUpdate && !string.IsNullOrWhiteSpace(LatestRemoteZipUrl)) || IsOutdatedVsPeer;

    public string UpdateMenuLabel
    {
        get
        {
            if (HasRemoteUpdate && !string.IsNullOrWhiteSpace(LatestRemoteZipUrl))
            {
                var target = !string.IsNullOrWhiteSpace(LatestRemoteVersion)
                    ? LatestRemoteVersion
                    : LatestRemoteVersionCode is int vc
                        ? $"#{vc}"
                        : "latest";
                return $"Update to {target}…";
            }

            if (IsOutdatedVsPeer)
            {
                return !string.IsNullOrWhiteSpace(PeerVersion)
                    ? $"Update to {PeerVersion}…"
                    : "Update from newer copy…";
            }

            return "Update…";
        }
    }

    public string CardToolTip
    {
        get
        {
            var lines = new List<string>
            {
                Module.Name,
                $"Id: {Module.Id}",
                $"Version: {Module.Version}",
                $"State: {Module.DisplayState}"
            };
            if (!string.IsNullOrWhiteSpace(Module.Author))
                lines.Add($"Author: {Module.Author}");
            if (IsMissingOnDevice)
                lines.Add("Status vs device: missing on connected device");
            if (IsOutdatedVsPeer && !string.IsNullOrWhiteSpace(PeerDiffBadgeText))
                lines.Add($"Version diff: {PeerDiffBadgeText}");
            if (HasRemoteUpdate && !string.IsNullOrWhiteSpace(RemoteUpdateBadgeText))
                lines.Add($"Upstream: {RemoteUpdateBadgeText}");
            if (!string.IsNullOrWhiteSpace(SourceRepositoryUrl))
                lines.Add($"Repository: {SourceRepositoryUrl}");
            if (!string.IsNullOrWhiteSpace(Flags))
                lines.Add(Flags);
            if (!string.IsNullOrWhiteSpace(Module.Description))
                lines.Add(Module.Description.Trim());
            return string.Join(Environment.NewLine, lines);
        }
    }

    public string Flags
    {
        get
        {
            if (Module.IsMetamodule)
                return "metamodule · reboot before next install";
            if (Module.RequiresRebootBeforeNextInstall)
                return "reboot before next install";
            return "";
        }
    }

    [ObservableProperty] public partial bool IsChecked { get; set; }
    [ObservableProperty] public partial Bitmap? Banner { get; set; }
    [ObservableProperty] public partial bool HasBanner { get; set; }
    [ObservableProperty] public partial Bitmap? Icon { get; set; }
    [ObservableProperty] public partial bool HasIcon { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardToolTip))]
    public partial bool IsMissingOnDevice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate), nameof(UpdateMenuLabel), nameof(CardToolTip))]
    public partial bool IsOutdatedVsPeer { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardToolTip))]
    public partial string PeerDiffBadgeText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateMenuLabel))]
    public partial string? PeerVersion { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate), nameof(UpdateMenuLabel), nameof(CardToolTip))]
    public partial bool HasRemoteUpdate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardToolTip))]
    public partial string RemoteUpdateBadgeText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateMenuLabel))]
    public partial string? LatestRemoteVersion { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateMenuLabel))]
    public partial int? LatestRemoteVersionCode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate), nameof(UpdateMenuLabel))]
    public partial string? LatestRemoteZipUrl { get; set; }

    [ObservableProperty]
    public partial string? LatestRemoteChangelogUrl { get; set; }

    [ObservableProperty]
    public partial bool IsCheckingUpdate { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSourceRepository), nameof(CardToolTip))]
    public partial string? SourceRepositoryUrl { get; set; }

    partial void OnIsOutdatedVsPeerChanged(bool value) => _updateCommand?.NotifyCanExecuteChanged();
    partial void OnHasRemoteUpdateChanged(bool value) => _updateCommand?.NotifyCanExecuteChanged();
    partial void OnLatestRemoteZipUrlChanged(string? value) => _updateCommand?.NotifyCanExecuteChanged();
    partial void OnSourceRepositoryUrlChanged(string? value) => _openSourceRepositoryCommand?.NotifyCanExecuteChanged();

    public void BeginBusy(string text)
    {
        _busyCount++;
        BusyText = text;
        IsBusy = true;
    }

    public void EndBusy()
    {
        if (_busyCount > 0)
            _busyCount--;
        if (_busyCount == 0)
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    public void ApplyRemoteUpdate(RemoteModuleUpdate? update)
    {
        if (update is null || update.Error is not null)
        {
            HasRemoteUpdate = false;
            RemoteUpdateBadgeText = "";
            LatestRemoteVersion = null;
            LatestRemoteVersionCode = null;
            LatestRemoteZipUrl = null;
            LatestRemoteChangelogUrl = null;
            return;
        }

        var resolvedRepo = ModuleSourceResolver.Resolve(Module, update.ZipUrl, update.ChangelogUrl);
        if (!string.IsNullOrWhiteSpace(resolvedRepo))
            SourceRepositoryUrl = resolvedRepo;

        LatestRemoteVersion = update.Version;
        LatestRemoteVersionCode = update.VersionCode;
        LatestRemoteZipUrl = update.ZipUrl;
        LatestRemoteChangelogUrl = update.ChangelogUrl;

        var outdated = ModuleVersionComparer.IsOutdated(
            Module.VersionCode,
            Module.Version,
            update.VersionCode,
            update.Version);

        HasRemoteUpdate = outdated;
        if (outdated)
        {
            var label = !string.IsNullOrWhiteSpace(update.Version)
                ? update.Version
                : update.VersionCode is int vc
                    ? $"#{vc}"
                    : "new";
            RemoteUpdateBadgeText = $"update: {label}";
        }
        else
        {
            RemoteUpdateBadgeText = "";
        }
    }

    public void ApplyDeviceDiff(bool isLibraryRow, bool deviceLoaded, ModuleInfo? peerModule)
    {
        if (!deviceLoaded)
        {
            IsMissingOnDevice = false;
            IsOutdatedVsPeer = false;
            PeerDiffBadgeText = "";
            PeerVersion = null;
            return;
        }

        if (isLibraryRow && peerModule is null)
        {
            IsMissingOnDevice = true;
            IsOutdatedVsPeer = false;
            PeerDiffBadgeText = "";
            PeerVersion = null;
            return;
        }

        IsMissingOnDevice = false;
        if (peerModule is null)
        {
            IsOutdatedVsPeer = false;
            PeerDiffBadgeText = "";
            PeerVersion = null;
            return;
        }

        var outdated = ModuleVersionComparer.IsOutdated(
            Module.VersionCode,
            Module.Version,
            peerModule.VersionCode,
            peerModule.Version);

        IsOutdatedVsPeer = outdated;
        if (outdated)
        {
            var peerLabel = !string.IsNullOrWhiteSpace(peerModule.Version)
                ? peerModule.Version
                : peerModule.VersionCode is int vc
                    ? $"#{vc}"
                    : "newer";
            PeerVersion = peerLabel;
            PeerDiffBadgeText = isLibraryRow
                ? $"older than device ({peerLabel})"
                : $"older than backup ({peerLabel})";
        }
        else
        {
            PeerVersion = null;
            PeerDiffBadgeText = "";
        }
    }

    public void TrySetBanner(byte[] bytes)
    {
        if (_disposed)
            return;

        ReplaceBanner(TryDecodeBitmap(bytes));
    }

    public void TrySetIcon(byte[] bytes)
    {
        if (_disposed)
            return;

        ReplaceIcon(TryDecodeBitmap(bytes));
    }

    // Classifies a single legacy cached library image as a square icon or a wide banner by aspect ratio.
    public void TrySetLegacyMedia(byte[] bytes)
    {
        if (_disposed)
            return;

        var bitmap = TryDecodeBitmap(bytes);
        if (bitmap is null)
            return;

        var isSquareish = bitmap.PixelSize.Width > 0
                          && bitmap.PixelSize.Height > 0
                          && (double)bitmap.PixelSize.Width / bitmap.PixelSize.Height < 1.35;
        if (isSquareish)
            ReplaceIcon(bitmap);
        else
            ReplaceBanner(bitmap);
    }

    public void DisposeMedia()
    {
        ReplaceBanner(null);
        ReplaceIcon(null);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeMedia();
    }

    private void ReplaceBanner(Bitmap? bitmap)
    {
        var previous = Banner;
        Banner = bitmap;
        HasBanner = bitmap is not null;
        if (!ReferenceEquals(previous, bitmap))
            previous?.Dispose();
    }

    private void ReplaceIcon(Bitmap? bitmap)
    {
        var previous = Icon;
        Icon = bitmap;
        HasIcon = bitmap is not null;
        if (!ReferenceEquals(previous, bitmap))
            previous?.Dispose();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024L)
            return $"{bytes / (1024.0 * 1024.0):0.#} MB";
        if (bytes >= 1024L)
            return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes} B";
    }

    private static Bitmap? TryDecodeBitmap(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }
}
