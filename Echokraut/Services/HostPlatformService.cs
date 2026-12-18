using System;
using System.IO;
using System.Runtime.InteropServices;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;

namespace Echokraut.Services;

public sealed class HostPlatformService : IHostPlatformService
{
    public OSPlatform Host { get; }
    public bool IsWindows => Host == OSPlatform.Windows;
    public bool LocalHostingSupported { get; }
    public bool GpuAvailable { get; }

    /// <param name="host">Tests pass the platform; Dalamud's probe only works inside the game.</param>
    /// <param name="pathExists">Tests pass the probe; device nodes are neither files nor directories everywhere.</param>
    public HostPlatformService(ILogService log, OSPlatform? host = null, Func<string, bool>? pathExists = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        Host = host ?? Dalamud.Utility.Util.GetHostPlatform();
        var exists = pathExists ?? (p => File.Exists(p) || Directory.Exists(p));
        LocalHostingSupported = HostPlatformRules.LocalHostingSupported(Host);
        GpuAvailable = HostPlatformRules.GpuAvailable(Host, exists);
        log.Info(nameof(HostPlatformService),
            $"Host platform: {Host}, local hosting supported: {LocalHostingSupported}, GPU available: {GpuAvailable}",
            new EKEventId(0, TextSource.Backend));
    }
}
