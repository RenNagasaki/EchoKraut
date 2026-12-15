using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>host-platform</c> (plan 2026-12-15-e2e-host-platform-mac): the macOS local-hosting gate as a user meets it.
/// With local hosting the Engine tab's Local button is usable and no hint shows; nothing is clicked or written. Without
/// it the button is dimmed, its click refused and the hint shown; then a stored Local mode (E2E config only, original in
/// a mark) makes Home show the unsupported status with start/stop dimmed, <c>StartInstance</c> refuses with that status
/// and nothing listens on the engine port. The captured mode is put back on every path.
/// </summary>
public sealed partial class UiStage
{
    public const string HostPlatformMark = "ui-host-platform-original";

    /// <summary>How long nothing may answer on the engine port after the refused start.</summary>
    internal static readonly TimeSpan HostPortWatch = TimeSpan.FromSeconds(5);

    private async Task<SelfTestResult> HostPlatformAsync(E2eContext ctx, CancellationToken ct)
    {
        var marks = ctx.State.Marks;
        // A reload or crash in the middle left the stored Local mode behind: the captured original goes back first.
        if (marks.TryGetValue(HostPlatformMark, out var leftover))
        {
            if (Enum.TryParse<AlltalkInstanceType>(leftover, out var restore)) WriteInstanceType(restore);
            marks.Remove(HostPlatformMark);
            ctx.Save();
        }

        var detail = $"Host {_platform.Host}, LocalHostingSupported {_platform.LocalHostingSupported}";
        var opened = await _backendTab.OpenAsync(false, ct).ConfigureAwait(false);
        if (opened.Error != null) return SelfTestResult.Fail($"{opened.Error} | {detail}");
        Seen(opened.State!);
        var controls = await _ui.ControlsAsync(OwnedWindowIds.Config).ConfigureAwait(false);
        var local = controls.FirstOrDefault(c => c.Name == NativeConfigWindow.EngineModeLocalControl);
        var remote = controls.FirstOrDefault(c => c.Name == NativeConfigWindow.EngineModeRemoteControl);
        if (local == null || remote == null)
            return SelfTestResult.Fail($"the Engine tab offers no {NativeConfigWindow.EngineModeLocalControl} / {NativeConfigWindow.EngineModeRemoteControl} control | {detail}");
        // Remote is dimmed only by the lock: then the Local button says nothing about the host.
        if (remote.Value == 0) return SelfTestResult.Fail($"mode locked by a running batch | {detail}");

        var hint = Loc.S(HostPlatformRules.LocalUnsupportedHint);
        var hintProblem = E2eUiChecks.HintProblem(opened.State!.Texts, hint);
        var hintShown = hintProblem == null;
        var problems = new List<string>();
        if (_platform.LocalHostingSupported)
        {
            if (local.Value != 1) problems.Add("Local button dimmed although local hosting is supported");
            if (hintShown) problems.Add($"hint '{hint}' shown although local hosting is supported");
            return FromProblems(problems, $"{detail}: Local usable, no hint, nothing written.");
        }

        if (local.Value != 0) problems.Add("Local button enabled");
        if (hintProblem != null) problems.Add(hintProblem);
        var before = _config.EchokrauTts.InstanceType;
        if (await _ui.StepAsync(OwnedWindowIds.Config, NativeConfigWindow.EngineModeLocalControl, ct).ConfigureAwait(false) == null)
            problems.Add("the Local button took a click");
        if (_config.EchokrauTts.InstanceType != before)
        {
            problems.Add($"the Local click changed the mode {before} to {_config.EchokrauTts.InstanceType}");
            WriteInstanceType(before);
        }

        if (!ctx.State.ConfigIsE2e)
            return FromProblems(problems, $"{detail}: Local dimmed, refused, hint shown; stored Local not checked (not an E2E config).");
        await StoredLocalAsync(ctx, before, problems, ct).ConfigureAwait(false);
        return FromProblems(problems,
            $"{detail}: Local dimmed, refused, hint shown; a stored Local shows the status on Home, start refused, nothing on the engine port; mode put back.");
    }

    /// <summary>Steps 2-5 of the part: Local stored, Home and the start judged, the original mode put back (also on an error).</summary>
    private async Task StoredLocalAsync(E2eContext ctx, AlltalkInstanceType original, List<string> problems, CancellationToken ct)
    {
        ctx.State.Marks[HostPlatformMark] = original.ToString();
        ctx.Save();
        var status = Loc.S(HostPlatformRules.LocalUnsupportedStatus);
        try
        {
            WriteInstanceType(AlltalkInstanceType.Local);
            problems.AddRange(await HomeWithStoredLocalProblemsAsync(status, ct).ConfigureAwait(false));
            await Task.Run(_engine.StartInstance, ct).ConfigureAwait(false);
            if (_engine.LaunchFailure != status) problems.Add($"StartInstance left LaunchFailure '{_engine.LaunchFailure}', expected '{status}'");
            if (await EnginePortAnswersAsync(ct).ConfigureAwait(false) is { } port) problems.Add($"something answers on port {port} after the refused start");
        }
        finally
        {
            WriteInstanceType(original);
            ctx.State.Marks.Remove(HostPlatformMark);
            ctx.Save();
        }
        if (_config.EchokrauTts.InstanceType != original)
            problems.Add($"mode not put back ({_config.EchokrauTts.InstanceType} instead of {original})");
        await _ui.CloseAsync(OwnedWindowIds.Config, ct).ConfigureAwait(false);
        if (await _ui.OpenAsync(OwnedWindowIds.Config, ct).ConfigureAwait(false) is { } reopenError) { problems.Add($"reopen: {reopenError}"); return; }
        if (await _ui.StepAsync(OwnedWindowIds.Config, NativeConfigWindow.HomeTabStep, ct).ConfigureAwait(false) is { } homeError) { problems.Add($"reopen: {homeError}"); return; }
        if (await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false) is { } after && ShowsWithin(after, status))
            problems.Add($"Home still shows '{status}' in {original} mode");
    }

    // Home shows the status inside its title line ("EchokrauTTS - Local - <status>"), never as a text of its own.
    private static bool ShowsWithin(OwnedWindowState state, string status) =>
        state.Texts.Any(t => t.Text.Contains(status, StringComparison.Ordinal));

    private async Task<IEnumerable<string>> HomeWithStoredLocalProblemsAsync(string status, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.StepAsync(config, NativeConfigWindow.HomeTabStep, ct).ConfigureAwait(false) is { } homeError) return [$"Home: {homeError}"];
        var problems = new List<string>();
        var home = await _ui.StateAsync(config).ConfigureAwait(false);
        if (home is not { IsOpen: true }) return ["config window closed on Home"];
        Seen(home);
        if (!ShowsWithin(home, status)) problems.Add($"Home with a stored Local does not show '{status}'");
        var startStop = (await _ui.ControlsAsync(config).ConfigureAwait(false)).FirstOrDefault(c => c.Name == NativeConfigWindow.HomeStartStopControl);
        if (startStop == null) problems.Add($"Home offers no {NativeConfigWindow.HomeStartStopControl} control");
        else if (startStop.Value != 0) problems.Add("Home's start/stop button enabled with a stored Local");
        if (await _ui.StepAsync(config, NativeConfigWindow.HomeStartStopControl, ct).ConfigureAwait(false) == null)
            problems.Add("Home's start/stop button took a click");
        return problems;
    }

    /// <summary>Deadline watch with a positive outcome: the first engine port that answers within <see cref="HostPortWatch"/>, else null.</summary>
    private async Task<int?> EnginePortAnswersAsync(CancellationToken ct)
    {
        if (_reload == null) return null;
        var deadline = _time.GetUtcNow() + HostPortWatch;
        while (true)
        {
            foreach (var port in _reload.Ports())
                if (await _reload.PortOpenAsync(port, ct).ConfigureAwait(false)) return port;
            if (_time.GetUtcNow() >= deadline) return null;
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
    }

    private void WriteInstanceType(AlltalkInstanceType type)
    {
        if (_config.EchokrauTts.InstanceType == type) return;
        _config.EchokrauTts.InstanceType = type;
        _config.Save();
    }
}
