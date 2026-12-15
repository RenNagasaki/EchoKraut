using System;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;

namespace Echokraut.Windows.Native;

/// <summary>
/// The one Start/Stop action of the local engines, shared by Home, the Engine tab and the first-time wizard. The
/// guards are <see cref="EngineStatusView"/>'s; this builds its input from the live state and runs the start or
/// stop off the frame thread (both block: process launch, graceful-shutdown HTTP call, process kill).
/// </summary>
internal static class EngineStartStop
{
    private static readonly EKEventId StopEventId = new(0, TextSource.Backend);

    public static EngineStatusInput EchokrauTtsInput(
        Configuration config, IEchokrauTtsInstanceService instance, bool batchActive,
        bool? reachable = null, string? modelName = null, string? wrapperVersionLabel = null) =>
        new(config.EchokrauTts.HasLiveGeneration,
            TTSBackends.EchokrauTTS,
            config.EchokrauTts.InstanceType,
            reachable,
            config.EchokrauTts.LocalInstall,
            instance.Installing,
            instance.InstanceStarting,
            instance.InstanceRunning,
            instance.InstanceStopping,
            batchActive,
            modelName,
            wrapperVersionLabel,
            NativeAlltalkBuilder.ValidateInstallPath(config.TtsInstallRoot).isValid,
            instance.ConfiguredEngineBlockedByLanguage,
            !instance.LocalHostingSupported);

    /// <param name="installed">A usable local install (<see cref="AlltalkLocalRows.HasInstall"/>).</param>
    public static EngineStatusInput AlltalkInput(
        Configuration config, IAlltalkInstanceService instance, bool installed, bool batchActive, bool? reachable = null) =>
        new(config.Alltalk.HasLiveGeneration,
            TTSBackends.Alltalk,
            config.Alltalk.InstanceType,
            reachable,
            installed,
            false,
            instance.InstanceStarting,
            instance.InstanceRunning,
            instance.InstanceStopping,
            batchActive,
            null,
            null,
            NativeAlltalkBuilder.ValidateInstallPath(config.TtsInstallRoot).isValid,
            LocalHostingUnsupported: !instance.LocalHostingSupported);

    /// <summary>The single Start/Stop button (Home): starts or stops the active engine. False when refused.</summary>
    public static bool Toggle(EngineStatus? status, TTSBackends engine,
        IAlltalkInstanceService alltalk, IEchokrauTtsInstanceService echokrauTts)
    {
        if (status is not { ShowsStartStop: true, StartStopEnabled: true }) return false;
        if (engine == TTSBackends.EchokrauTTS)
            return status.StartStopStops ? Stop(status, echokrauTts) : Start(status, echokrauTts);
        return status.StartStopStops ? Stop(status, alltalk) : Start(status, alltalk);
    }

    public static bool Start(EngineStatus? status, IEchokrauTtsInstanceService instance) =>
        Run(status is { StartEnabled: true }, instance.StartInstance);

    public static bool Start(EngineStatus? status, IAlltalkInstanceService instance) =>
        Run(status is { StartEnabled: true }, instance.StartInstance);

    public static bool Stop(EngineStatus? status, IEchokrauTtsInstanceService instance) =>
        Run(status is { StopEnabled: true }, () => instance.StopInstance(StopEventId));

    public static bool Stop(EngineStatus? status, IAlltalkInstanceService instance) =>
        Run(status is { StopEnabled: true }, () => instance.StopInstance(StopEventId));

    /// <summary>
    /// Install, test install and wrapper update replace the files of a running wrapper: stop it first. Runs on the
    /// caller's thread, which is already off the frame thread there.
    /// </summary>
    public static void StopBeforeInstall(IEchokrauTtsInstanceService instance)
    {
        if (instance.InstanceRunning || instance.InstanceStarting)
            instance.StopInstance(StopEventId);
    }

    /// <summary>
    /// The backend's cached reachability (30 s cache in the service); unknown kicks a check, at most once per
    /// <see cref="ReachabilityKickMs"/> per caller (<paramref name="nextKickDue"/>, <c>Environment.TickCount64</c>).
    /// </summary>
    public static bool? CachedReachability(IBackendService backend, ref long nextKickDue)
    {
        var reachability = backend.CachedReachability;
        var now = Environment.TickCount64;
        if (reachability == null && now >= nextKickDue)
        {
            nextKickDue = now + ReachabilityKickMs;
            _ = backend.IsBackendReachableAsync();
        }
        return reachability;
    }

    public const long ReachabilityKickMs = 5000;

    private static bool Run(bool allowed, Action action)
    {
        if (!allowed) return false;
        Task.Run(action);
        return true;
    }
}
