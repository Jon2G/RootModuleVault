using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RootModuleVault.Core.Models;
using RootModuleVault.Core.Packaging;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Desktop.ViewModels;

public sealed partial class ModuleRowViewModel : ObservableObject
{
    private int _busyCount;

    public ModuleRowViewModel(ModuleInfo module, byte[]? bannerBytes = null, byte[]? iconBytes = null)
    {
        Module = module;
        SourceRepositoryUrl = ModuleSourceResolver.Resolve(module);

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
    public string Id => Module.Id;
    public string Name => Module.Name;
    public string Version => Module.Version;
    public string Author => Module.Author;
    public string Description => Module.Description;
    public string State => Module.DisplayState;
    public string Source => Module.SourceHost ?? "";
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
            if (Module.IsMetamodule && Module.HasMetaInstallScript)
                return "metamodule · reboot before next install";
            if (Module.IsMetamodule)
                return "metamodule · reboot before next install";
            if (Module.RequiresRebootBeforeNextInstall)
                return "reboot before next install";
            return "";
        }
    }

    [ObservableProperty] public partial bool IsChecked { get; set; }
    [ObservableProperty] public partial BitmapImage? Banner { get; set; }
    [ObservableProperty] public partial bool HasBanner { get; set; }
    [ObservableProperty] public partial BitmapImage? Icon { get; set; }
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
        var bitmap = TryDecodeBitmap(bytes);
        Banner = bitmap;
        HasBanner = bitmap is not null;
    }

    public void TrySetIcon(byte[] bytes)
    {
        var bitmap = TryDecodeBitmap(bytes);
        Icon = bitmap;
        HasIcon = bitmap is not null;
    }

    /// <summary>
    /// Classifies a single legacy cached library image as a square icon or a wide banner by aspect ratio.
    /// </summary>
    public void TrySetLegacyMedia(byte[] bytes)
    {
        var bitmap = TryDecodeBitmap(bytes);
        if (bitmap is null)
            return;

        var isSquareish = bitmap.PixelWidth > 0
                          && bitmap.PixelHeight > 0
                          && (double)bitmap.PixelWidth / bitmap.PixelHeight < 1.35;
        if (isSquareish)
        {
            Icon = bitmap;
            HasIcon = true;
        }
        else
        {
            Banner = bitmap;
            HasBanner = true;
        }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024L)
            return $"{bytes / (1024.0 * 1024.0):0.#} MB";
        if (bytes >= 1024L)
            return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes} B";
    }

    private static BitmapImage? TryDecodeBitmap(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
