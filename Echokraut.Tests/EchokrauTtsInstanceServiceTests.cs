using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Services;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// EchokrauTtsInstanceService: where StopInstance sends /shutdown. Before the fix it posted to
/// BaseUrl, which after a Local -> Remote switch names the remote server, so the plugin shut down a
/// server it never started.
/// </summary>
public class EchokrauTtsInstanceServiceTests
{
    [Theory]
    [InlineData(8765, "/shutdown", "http://127.0.0.1:8765/shutdown")]
    [InlineData(9000, "shutdown", "http://127.0.0.1:9000/shutdown")]
    public void LocalShutdownUrl_AlwaysLoopback(int port, string path, string expected)
    {
        Assert.Equal(expected, EchokrauTtsInstanceService.LocalShutdownUrl(port, path));
    }

    // ── SelectWrapperReleaseAsync (E2E request wrapperVersion, plan › B8) ──

    private const string LatestUrl = "https://api.github.com/repos/o/Echokrautts/releases/latest";

    private sealed class ReleaseHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public readonly List<string> Urls = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static string Release(string tag) =>
        $$"""{ "tag_name": "{{tag}}", "assets": [ { "name": "EchokrauTTS.zip", "browser_download_url": "https://github.com/o/Echokrautts/releases/download/{{tag}}/EchokrauTTS.zip" } ] }""";

    private static EchokrauTtsInstanceService Service(ReleaseHandler handler, Configuration? config = null)
    {
        var urls = new Mock<IRemoteUrlService>();
        urls.SetupGet(u => u.Urls).Returns(new RemoteUrlsData { EchokrauTtsReleasesUrl = LatestUrl, EchokrauTtsVersion = "0.0.2.0" });
        return new EchokrauTtsInstanceService(new Mock<ILogService>().Object, config ?? new Configuration(), urls.Object,
            new Mock<IClientState>().Object, new Mock<IVoicePackService>().Object, new Mock<ITtsEngineCatalogService>().Object,
            releaseClient: new HttpClient(handler), isWindows: true);
    }

    [Fact]
    public async Task SelectWrapperRelease_AsksForThatTag_AndTheInstallRecordsIt()
    {
        var handler = new ReleaseHandler(HttpStatusCode.OK, Release("0.0.1.9"));
        var service = Service(handler);

        Assert.Null(await service.SelectWrapperReleaseAsync("0.0.1.9"));

        Assert.Equal(["https://api.github.com/repos/o/Echokrautts/releases/tags/0.0.1.9"], handler.Urls);
        Assert.Equal("0.0.1.9", service.LatestWrapperVersion);
        // The check afterwards must still be possible: the button keeps offering it.
        Assert.Equal(WrapperUpdateState.NotChecked, service.UpdateState);
    }

    [Fact]
    public async Task SelectWrapperRelease_OtherTagInTheAnswer_IsRefusedAndKeepsTheBaseline()
    {
        var service = Service(new ReleaseHandler(HttpStatusCode.OK, Release("0.0.2.0")));

        var error = await service.SelectWrapperReleaseAsync("0.0.1.9");

        Assert.Equal("GitHub answered release 0.0.2.0 for 0.0.1.9", error);
        Assert.Equal("0.0.2.0", service.LatestWrapperVersion);
    }

    [Fact]
    public async Task SelectWrapperRelease_UnknownTag_NamesTheStatus()
    {
        var service = Service(new ReleaseHandler(HttpStatusCode.NotFound, "{}"));

        Assert.Equal("release 9.9.9.9: GitHub returned 404", await service.SelectWrapperReleaseAsync("9.9.9.9"));
        Assert.Equal("0.0.2.0", service.LatestWrapperVersion);
    }

    [Fact]
    public async Task CheckForWrapperUpdate_AfterASelectedOldRelease_OffersTheLatest()
    {
        var handler = new ReleaseHandler(HttpStatusCode.OK, Release("0.0.2.0"));
        var config = new Configuration { EchokrauTts = { LocalInstall = true, InstalledWrapperVersion = "0.0.1.9" } };
        var service = Service(handler, config);

        await service.CheckForWrapperUpdateAsync();

        Assert.Equal(WrapperUpdateState.UpdateAvailable, service.UpdateState);
        Assert.Equal("0.0.2.0", service.LatestWrapperVersion);
        Assert.Equal([LatestUrl], handler.Urls);
    }
}
