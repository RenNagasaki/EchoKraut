using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Echokraut.Enums;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

public enum EngineStatusColor { Online, Offline, Neutral }

/// <param name="HasLiveGeneration">False in audio-files-only mode.</param>
/// <param name="Reachable">The backend's cached reachability, null while unknown.</param>
/// <param name="LocalInstalled">A usable local install of the active engine (EchokrauTTS: <c>LocalInstall</c>;
/// AllTalk: <c>AlltalkLocalRows.HasInstall</c>).</param>
/// <param name="WrapperVersionLabel">The <c>WrapperUpdatePolicy.BuildVersionLabel</c> text; shown only for a
/// local EchokrauTTS install.</param>
/// <param name="PathValid">The install root passes <c>ValidateInstallPath</c>.</param>
/// <param name="LanguageBlocked">EchokrauTTS: the configured engine has no model for the game language.</param>
/// <param name="LocalHostingUnsupported">The host cannot run a local engine (macOS); Local mode never starts.</param>
public sealed record EngineStatusInput(
    bool HasLiveGeneration,
    TTSBackends Engine,
    AlltalkInstanceType InstanceType,
    bool? Reachable,
    bool LocalInstalled,
    bool Installing,
    bool Starting,
    bool Running,
    bool Stopping,
    bool BatchActive,
    string? ModelName,
    string? WrapperVersionLabel,
    bool PathValid = true,
    bool LanguageBlocked = false,
    bool LocalHostingUnsupported = false);

/// <param name="StartStopStops">True when the Start/Stop button stops the instance (label "Stop").</param>
/// <param name="StartEnabled">The Start guard, also for a separate Start button.</param>
/// <param name="StopEnabled">The Stop guard, also for a separate Stop button.</param>
public sealed record EngineStatus(
    string StateText,
    EngineStatusColor Color,
    string TitleLine,
    string DetailLine,
    bool ShowsStartStop,
    bool StartStopEnabled,
    string StartStopLabel,
    bool StartStopStops,
    bool StartEnabled,
    bool StopEnabled);

/// <summary>
/// The engine status shown on Home, and the only place of the local
/// Start/Stop guards. Texts are localized.
/// </summary>
public static class EngineStatusView
{
    public static readonly Vector4 OnlineRgba = new(0.6f, 0.85f, 0.6f, 1f);
    public static readonly Vector4 OfflineRgba = new(1.0f, 0.4f, 0.4f, 1f);
    public static readonly Vector4 NeutralRgba = new(0.75f, 0.75f, 0.75f, 1f);

    public static Vector4 Rgba(EngineStatusColor color) => color switch
    {
        EngineStatusColor.Offline => OfflineRgba,
        EngineStatusColor.Neutral => NeutralRgba,
        _ => OnlineRgba,
    };

    public static EngineStatus For(EngineStatusInput input)
    {
        var (stateText, color) = State(input);
        var local = input.HasLiveGeneration && input.InstanceType == AlltalkInstanceType.Local;
        var shows = local && input.LocalInstalled;
        var stops = input.Running || input.Starting || input.Stopping;
        // Mirrors the Engine tab buttons: Stop stays usable during a batch job, Start does not.
        var startEnabled = input.LocalInstalled && input.PathValid && !input.LanguageBlocked && !input.LocalHostingUnsupported
            && !input.Running && !input.Starting && !input.Installing && !input.BatchActive;
        var stopEnabled = (input.Running || input.Starting) && !input.Stopping;

        return new EngineStatus(
            stateText,
            color,
            TitleLine(input),
            DetailLine(input),
            shows,
            shows && (stops ? stopEnabled : startEnabled),
            Loc.S(stops ? "Stop" : "Start"),
            stops,
            startEnabled,
            stopEnabled);
    }

    private static (string Text, EngineStatusColor Color) State(EngineStatusInput input)
    {
        if (!input.HasLiveGeneration) return (Loc.S("Audio Files Only"), EngineStatusColor.Neutral);
        if (LocalUnsupported(input)) return (Loc.S(HostPlatformRules.LocalUnsupportedStatus), EngineStatusColor.Offline);
        return input.Reachable switch
        {
            true => (Loc.S("Backend: online"), EngineStatusColor.Online),
            false => (Loc.S("Backend: offline"), EngineStatusColor.Offline),
            // Unknown shows green like online, as the status label always did.
            _ => (Loc.S("Backend: checking..."), EngineStatusColor.Online),
        };
    }

    private static string TitleLine(EngineStatusInput input)
    {
        if (!input.HasLiveGeneration) return Loc.S("Audio Files Only");
        var engine = input.Engine == TTSBackends.EchokrauTTS ? "EchokrauTTS" : "AllTalk";
        var mode = Loc.S(input.InstanceType == AlltalkInstanceType.Local ? "Local" : "Remote");
        return $"{engine} - {mode} - {TitleState(input)}";
    }

    private static string TitleState(EngineStatusInput input)
    {
        if (LocalUnsupported(input)) return Loc.S(HostPlatformRules.LocalUnsupportedStatus);
        if (input.InstanceType == AlltalkInstanceType.Local)
        {
            if (input.Installing) return Loc.S("Installing...");
            if (input.Stopping) return Loc.S("Stopping...");
            if (input.Starting) return Loc.S("Starting...");
        }
        return input.Reachable switch
        {
            true => Loc.S("online"),
            false => Loc.S("offline"),
            _ => Loc.S("checking..."),
        };
    }

    private static bool LocalUnsupported(EngineStatusInput input) =>
        input.LocalHostingUnsupported && input.InstanceType == AlltalkInstanceType.Local;

    private static string DetailLine(EngineStatusInput input)
    {
        if (!input.HasLiveGeneration) return "";
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(input.ModelName))
            parts.Add(string.Format(CultureInfo.InvariantCulture, Loc.S("TTS model: {0}"), input.ModelName.Trim()));
        if (input.Engine == TTSBackends.EchokrauTTS && input.InstanceType == AlltalkInstanceType.Local
            && input.LocalInstalled && !string.IsNullOrWhiteSpace(input.WrapperVersionLabel))
            parts.Add(input.WrapperVersionLabel.Trim());
        return string.Join(" - ", parts);
    }
}
