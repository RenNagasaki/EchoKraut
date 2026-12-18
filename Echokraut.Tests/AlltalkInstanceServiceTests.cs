using System;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public class AlltalkInstanceServiceTests
{
    private static AlltalkInstanceService Create(IHostPlatformService host)
    {
        // No dashes: the install path validation refuses them. Nothing is written there.
        var config = new Configuration { TtsInstallRoot = Path.Join(Path.GetTempPath(), "ek_alltalk_" + Guid.NewGuid().ToString("N")) };
        var urls = new Mock<IRemoteUrlService>();
        // Fails the start thread at its first step, before any download or process.
        urls.SetupGet(u => u.Urls).Throws(new InvalidOperationException("no urls in this test"));
        return new AlltalkInstanceService(new Mock<ILogService>().Object, config, new Mock<IGoogleDriveSyncService>().Object,
            urls.Object, new Mock<IClientState>().Object, new Mock<IVoicePackService>().Object, host);
    }

    [Fact]
    public void StartInstance_OnMacOs_StartsNothing()
    {
        var service = Create(TestHost.MacOs);

        service.StartInstance();

        Assert.Null(service.LastRun);
        Assert.False(service.LocalHostingSupported);
    }

    [Fact]
    public async Task StartInstance_OnWindows_StartsTheThread()
    {
        var service = Create(TestHost.Windows);

        service.StartInstance();

        Assert.NotNull(service.LastRun);
        await service.LastRun!;
        Assert.False(service.InstanceRunning);
    }
}
