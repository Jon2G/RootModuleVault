using RootModuleVault.Core.Adapters;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Library;
using RootModuleVault.Core.Packaging;
using RootModuleVault.Core.Parsing;
using RootModuleVault.Core.Restore;

namespace RootModuleVault.Core.Composition;

/// <summary>
/// Manual composition root for desktop (and future mobile) hosts.
/// </summary>
public sealed class AppServices
{
    public AdbCommandLog CommandLog { get; }
    public AdbClient Adb { get; }
    public RootManagerSelector ManagerSelector { get; }
    public ModuleZipParser ZipParser { get; }
    public ModuleBannerResolver BannerResolver { get; }
    public UpdateJsonFetcher UpdateJsonFetcher { get; }
    public ModulePackager Packager { get; }
    public LibraryStore LibraryStore { get; }
    public StagedRestoreEngine RestoreEngine { get; }

    public AppServices(string? adbPath = null, AdbCommandLog? commandLog = null)
    {
        CommandLog = commandLog ?? new AdbCommandLog();
        Adb = adbPath is null
            ? AdbClient.CreateDefault(CommandLog)
            : new AdbClient(adbPath, CommandLog);
        ManagerSelector = new RootManagerSelector(Adb);
        ZipParser = new ModuleZipParser();
        BannerResolver = new ModuleBannerResolver();
        UpdateJsonFetcher = new UpdateJsonFetcher();
        Packager = new ModulePackager(Adb, UpdateJsonFetcher);
        LibraryStore = new LibraryStore(Adb, Packager, BannerResolver);
        RestoreEngine = new StagedRestoreEngine(Adb, LibraryStore);
    }

    public static AppServices? TryCreate(out string? error, AdbCommandLog? commandLog = null)
    {
        try
        {
            var path = AdbDiscovery.FindAdbPath();
            if (path is null)
            {
                error = "adb not found. Install Android platform-tools or add adb to PATH.";
                return null;
            }
            error = null;
            return new AppServices(path, commandLog);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }
}
