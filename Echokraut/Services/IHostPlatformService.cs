using System.Runtime.InteropServices;

namespace Echokraut.Services;

/// <summary>The host system under the game and what it allows; computed once per plugin load.</summary>
public interface IHostPlatformService
{
    OSPlatform Host { get; }
    bool IsWindows { get; }
    bool LocalHostingSupported { get; }
    bool GpuAvailable { get; }
}
