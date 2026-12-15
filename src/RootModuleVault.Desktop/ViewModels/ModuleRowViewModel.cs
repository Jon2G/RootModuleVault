using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RootModuleVault.Core.Models;

namespace RootModuleVault.Desktop.ViewModels;

public sealed partial class ModuleRowViewModel : ObservableObject
{
    public ModuleRowViewModel(ModuleInfo module, byte[]? bannerBytes = null)
    {
        Module = module;
        if (bannerBytes is { Length: > 0 })
            TrySetBanner(bannerBytes);
        else if (module.BannerBytes is { Length: > 0 })
            TrySetBanner(module.BannerBytes);
    }

    public ModuleInfo Module { get; }
    public string Id => Module.Id;
    public string Name => Module.Name;
    public string Version => Module.Version;
    public string Author => Module.Author;
    public string Description => Module.Description;
    public string State => Module.DisplayState;
    public string Source => Module.SourceHost ?? "";
    public string Size => Module.SizeBytes is long b ? $"{b / 1024.0:0.#} KB" : "";
    public bool IsMetamodule => Module.IsMetamodule;
    public bool RequiresRebootBeforeNextInstall => Module.RequiresRebootBeforeNextInstall;
    public bool IsEnabled => Module.Enabled;
    public bool IsDisabled => !Module.Enabled;
    public string EnableDisableLabel => Module.Enabled ? "Disable" : "Enable";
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

    [ObservableProperty] public partial Bitmap? Banner { get; set; }
    [ObservableProperty] public partial bool HasBanner { get; set; }

    public void TrySetBanner(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            Banner = new Bitmap(ms);
            HasBanner = true;
        }
        catch
        {
            Banner = null;
            HasBanner = false;
        }
    }
}
