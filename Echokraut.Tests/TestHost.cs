using System.Runtime.InteropServices;
using Echokraut.Services;
using Echotools.Logging.Services;
using Moq;

namespace Echokraut.Tests;

/// <summary>Host platforms for services that need one; no disk probe.</summary>
internal static class TestHost
{
    public static IHostPlatformService Windows => For(OSPlatform.Windows);
    public static IHostPlatformService MacOs => For(OSPlatform.OSX);

    public static IHostPlatformService For(OSPlatform host) =>
        new HostPlatformService(new Mock<ILogService>().Object, host, _ => false);
}
