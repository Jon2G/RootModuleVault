using System.IO.Compression;
using System.Net;
using System.Text;
using RootModuleVault.Core.Packaging;

namespace RootModuleVault.Core.Tests;

public sealed class UpdateJsonFetcherTests
{
    [Fact]
    public async Task CheckUpdateAsync_ParsesStringVersionCodeAndCachesUntilForceRefresh()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler(req =>
        {
            calls++;
            var json = calls == 1
                ? """{"version":"v2.0","versionCode":"200","zipUrl":"https://github.com/o/r/releases/download/v2.0/m.zip","changelog":"https://github.com/o/r/blob/main/CHANGELOG.md"}"""
                : """{"version":"v2.1","versionCode":210,"zipUrl":"https://github.com/o/r/releases/download/v2.1/m.zip"}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var fetcher = new UpdateJsonFetcher(new HttpClient(handler));
        var first = await fetcher.CheckUpdateAsync("https://example.test/update.json");
        var second = await fetcher.CheckUpdateAsync("https://example.test/update.json");
        var refreshed = await fetcher.CheckUpdateAsync("https://example.test/update.json", forceRefresh: true);

        Assert.NotNull(first);
        Assert.Equal("v2.0", first.Version);
        Assert.Equal(200, first.VersionCode);
        Assert.Equal("https://github.com/o/r/blob/main/CHANGELOG.md", first.ChangelogUrl);
        Assert.Equal(200, second?.VersionCode);
        Assert.Equal(210, refreshed?.VersionCode);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task DownloadLatestZipAsync_ValidatesModuleIdAndReplacesDestination()
    {
        var validZipBytes = CreateModuleZipBytes("demo_mod", "v2.0", 200);
        var wrongZipBytes = CreateModuleZipBytes("other_mod", "v2.0", 200);

        var handler = new StubHttpMessageHandler(req =>
        {
            var payload = req.RequestUri!.AbsolutePath.Contains("wrong", StringComparison.Ordinal)
                ? wrongZipBytes
                : validZipBytes;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload)
            };
        });

        var fetcher = new UpdateJsonFetcher(new HttpClient(handler));
        var dest = Path.Combine(Path.GetTempPath(), $"rmv-dl-{Guid.NewGuid():N}.zip");
        try
        {
            var bad = await fetcher.DownloadLatestZipAsync("demo_mod", "https://example.test/wrong.zip", dest);
            Assert.False(bad.Success);
            Assert.False(File.Exists(dest));

            var ok = await fetcher.DownloadLatestZipAsync("demo_mod", "https://example.test/ok.zip", dest);
            Assert.True(ok.Success);
            Assert.True(File.Exists(dest));
        }
        finally
        {
            if (File.Exists(dest))
                File.Delete(dest);
        }
    }

    private static byte[] CreateModuleZipBytes(string id, string version, int versionCode)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("module.prop").Open());
            writer.Write($"id={id}\nname=Demo\nversion={version}\nversionCode={versionCode}\nauthor=Test\ndescription=Desc\n");
        }

        return ms.ToArray();
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
