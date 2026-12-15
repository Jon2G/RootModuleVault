using RootModuleVault.Core.Models;
using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Tests;

public sealed class ModuleSourceResolverTests
{
    [Theory]
    [InlineData("https://raw.githubusercontent.com/ZG089/Re-Malwack/main/update.json", "https://github.com/ZG089/Re-Malwack")]
    [InlineData("https://raw.githubusercontent.com/MeowDump/MeowZygisk/refs/heads/main/release.json", "https://github.com/MeowDump/MeowZygisk")]
    [InlineData("https://fastly.jsdelivr.net/gh/KOWX712/playintegrityfix@inject_s/update.json", "https://github.com/KOWX712/playintegrityfix")]
    [InlineData("https://github.com/MeowDump/MeowSimulator/releases/download/v4.0/TEESimulator.zip", "https://github.com/MeowDump/MeowSimulator")]
    [InlineData("https://gitlab.com/some-org/some-module/-/raw/main/update.json", "https://gitlab.com/some-org/some-module")]
    [InlineData("https://codeberg.org/user/mod/raw/branch/main/update.json", "https://codeberg.org/user/mod")]
    public void TryExtractRepositoryUrl_NormalizesKnownHosts(string input, string expected)
    {
        Assert.Equal(expected, ModuleSourceResolver.TryExtractRepositoryUrl(input));
    }

    [Fact]
    public void Resolve_UsesRemoteZipUrlFallbackForCustomUpdateJsonHost()
    {
        var module = new ModuleInfo
        {
            Id = "zygisk_lsposed",
            UpdateJson = "https://lsposed.zip/update.json"
        };

        Assert.Null(ModuleSourceResolver.Resolve(module));
        Assert.Equal(
            "https://github.com/JingMatrix/LSPosed",
            ModuleSourceResolver.Resolve(module, remoteZipUrl: "https://github.com/JingMatrix/LSPosed/releases/download/v2.2.2/LSPosed.zip"));
    }

    [Fact]
    public void Resolve_RejectsUnsafeSchemes()
    {
        var module = new ModuleInfo
        {
            Id = "bad",
            RepositoryUrl = "file:///C:/Windows/System32/calc.exe"
        };

        Assert.Null(ModuleSourceResolver.Resolve(module));
        Assert.False(ModuleSourceResolver.TryValidateHttpUrl("javascript:alert(1)", out _));
    }
}
