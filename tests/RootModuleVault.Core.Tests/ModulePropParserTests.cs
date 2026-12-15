using RootModuleVault.Core.Parsing;

namespace RootModuleVault.Core.Tests;

public class ModulePropParserTests
{
    [Fact]
    public void Parses_standard_module_prop()
    {
        var prop = ModulePropParser.Parse("""
            id=example
            name=Example Module
            version=v1.2.3
            versionCode=123
            author=Jon
            description=Hello
            updateJson=https://example.com/update.json
            """);

        Assert.Equal("example", prop.Id);
        Assert.Equal("Example Module", prop.Name);
        Assert.Equal("v1.2.3", prop.Version);
        Assert.Equal(123, prop.VersionCode);
        Assert.Equal("Jon", prop.Author);
        Assert.Equal("Hello", prop.Description);
        Assert.Equal("https://example.com/update.json", prop.UpdateJson);
        Assert.False(prop.IsMetamodule);
    }

    [Fact]
    public void Parses_banner_url_and_webui_icon()
    {
        var prop = ModulePropParser.Parse("""
            id=rezygisk
            name=Meow Zygisk
            version=v1.0.0
            versionCode=1
            banner=https://4kwallpapers.com/images/walls/thumbs_3t/22116.jpg
            webuiIcon=shortcut.png
            """);

        Assert.Equal("https://4kwallpapers.com/images/walls/thumbs_3t/22116.jpg", prop.Banner);
        Assert.Equal("shortcut.png", prop.WebuiIcon);
    }
}
