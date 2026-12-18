using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Echokraut.Helper.Functional;

/// <summary>
/// What the host system under the game (Windows, or macOS/Linux through Wine) allows: local hosting of a TTS
/// engine and a GPU for the GPU-only engine options. The plugin always runs inside Windows or Wine, so host
/// binaries cannot be started to ask; Linux is probed through Wine's Z: drive instead.
/// </summary>
public static class HostPlatformRules
{
    public const string LocalUnsupportedHint =
        "Local hosting is not available on macOS yet. Use a remote server or Audio Files Only.";

    public const string LocalUnsupportedStatus = "Local hosting is not available on macOS";

    public static readonly string[] LocKeys = [LocalUnsupportedHint, LocalUnsupportedStatus];

    /// <summary>NVIDIA driver (procfs file, device node) and ROCm compute interface (sysfs class, device node).</summary>
    public static readonly IReadOnlyList<string> LinuxGpuProbePaths =
    [
        @"Z:\proc\driver\nvidia\version",
        @"Z:\dev\nvidia0",
        @"Z:\sys\class\kfd",
        @"Z:\dev\kfd",
    ];

    /// <summary>The EchokrauTTS wrapper and AllTalk do not run on macOS yet.</summary>
    public static bool LocalHostingSupported(OSPlatform host) => host != OSPlatform.OSX;

    /// <summary>Windows keeps its old answer (the wrapper detects the GPU itself); macOS has no CUDA or ROCm.</summary>
    public static bool GpuAvailable(OSPlatform host, Func<string, bool> pathExists)
    {
        if (host == OSPlatform.Windows) return true;
        if (host == OSPlatform.Linux) return LinuxGpuProbePaths.Any(pathExists);
        return false;
    }

    /// <summary>The Local mode button: usable only where local hosting is supported, and never while modes are locked.</summary>
    public static bool LocalModeEnabled(bool modeLocked, bool localHostingSupported) =>
        !modeLocked && localHostingSupported;

    public static bool ShowsLocalUnsupportedHint(bool localHostingSupported) => !localHostingSupported;
}
