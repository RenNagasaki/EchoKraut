using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services.SelfTest.E2e.Scenarios;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>What the ui part <c>update-config</c> needs from the plugin.</summary>
/// <param name="ConfigFile"><c>pluginConfigs\Echokraut.json</c>.</param>
/// <param name="E2eDirectory">The E2E folder (<see cref="E2eStateStore.Directory"/>).</param>
/// <param name="SpeakUnsaved">Plays one line that is never saved; null = played, else why not.</param>
/// <param name="SaveLine">Plays one line that is saved: the WAV path, or why there is none.</param>
/// <param name="ChatDuring">Runs the action and returns the chat texts that arrived up to the wanted one or the wait.</param>
/// <param name="ApplyRange">Hands the 3D range to the running audio engine.</param>
public sealed record E2eUpdateConfigSeams(string ConfigFile, string E2eDirectory,
    Func<E2eContext, CancellationToken, Task<string?>> SpeakUnsaved,
    Func<E2eContext, CancellationToken, Task<(string? Wav, string? Error)>> SaveLine,
    Func<Func<Task>, string, CancellationToken, Task<IReadOnlyList<string>>> ChatDuring,
    Action<float> ApplyRange);

/// <summary>
/// Part <c>update-config</c> (plan 2026-12-28-e2e-update-config): the plugin reloads on the E2E config as 0.20.0.0 would have
/// stored it (<see cref="E2eOldConfig"/>, applied by <see cref="E2eStartupReset"/> before the config is read). Developer mode
/// must start off, the 3D range must keep its value and the audio folder must appear with the first saved clip only.
/// </summary>
public sealed partial class UiStage
{
    internal const string UpdateConfigPartId = "update-config";
    internal const string UpdateConfigMark = "ui-update-config";
    internal const string UpdateArmed = "armed";
    internal const string UpdateChecking = "checking";
    internal const int UpdateRangePercent = 47;

    private static readonly string[] UpdateOptions =
    [
        nameof(Configuration.DeveloperMode), nameof(Configuration.Voice3DAudibleRange), nameof(Configuration.LocalSaveLocation),
        nameof(Configuration.SaveToLocal), nameof(Configuration.CreateMissingLocalSaveLocation), .. ChatFcScenario.Options,
    ];

    private readonly E2eUpdateConfigSeams? _updateConfig;

    private static TimeSpan UpdateConfigBudget => 2 * EngineReadyWait + TimeSpan.FromMinutes(6);

    internal static string UpdateSaveFolder(E2eState state) =>
        Path.Combine(state.Request.InstallRoot, $"update-config-{state.Id}");

    private async Task<SelfTestResult> UpdateConfigAsync(E2eContext ctx, CancellationToken ct)
    {
        if (_updateConfig is not { } seams || _reload == null) return SelfTestResult.Skip("No update-config seams wired.");
        if (string.IsNullOrWhiteSpace(ctx.Request.InstallRoot)) return SelfTestResult.Skip("No install root: no folder of its own for the clips.");
        if (!_config.HasLiveGeneration) return SelfTestResult.Skip("No live generation: no clip can be saved.");

        var marks = ctx.State.Marks;
        marks.TryGetValue(UpdateConfigMark, out var phase);
        try
        {
            switch (phase)
            {
                case null:
                    if (Directory.Exists(UpdateSaveFolder(ctx.State)))
                        return SelfTestResult.Fail($"{UpdateSaveFolder(ctx.State)} is already there.");
                    if (await EngineMissingAsync(ctx, ct).ConfigureAwait(false) is { } noEngine) return SelfTestResult.Skip(noEngine);
                    return await ArmUpdateConfigAsync(ctx, seams, ct).ConfigureAwait(false);
                case UpdateArmed when marks.TryGetValue(E2eStartupReset.ConfigErrorMark, out var error):
                    return SelfTestResult.Fail($"Not judged, the 0.20.0.0 config was not applied: {error}");
                case UpdateArmed when !marks.ContainsKey(E2eStartupReset.ConfigAppliedMark):
                    return SelfTestResult.Fail("Not judged, the plugin reloaded without the 0.20.0.0 config.");
                case UpdateArmed:
                    marks[UpdateConfigMark] = UpdateChecking;
                    ctx.Save();
                    return await CheckUpdatedAsync(ctx, seams, ct).ConfigureAwait(false);
                default:
                    return SelfTestResult.Fail("Not judged, the plugin reloaded again during the checks.");
            }
        }
        finally
        {
            // The wanted reload cancels the part: the next ctor still needs the prepared file and the marks.
            if (!ctx.Unloading.IsCancellationRequested) await CleanUpUpdateConfigAsync(ctx, seams).ConfigureAwait(false);
        }
    }

    /// <summary>Writes the prepared config and reloads the plugin on it; returns only when no reload came.</summary>
    private async Task<SelfTestResult> ArmUpdateConfigAsync(E2eContext ctx, E2eUpdateConfigSeams seams, CancellationToken ct)
    {
        var s = ctx.State;
        s.Marks[UpdateConfigMark] = UpdateArmed;
        await _onFramework(() =>
        {
            // On, so a config that was not applied shows up as developer mode still on.
            E2eOptions.Set(s, _config, nameof(Configuration.DeveloperMode), true);
            E2eOptions.Set(s, _config, nameof(Configuration.Voice3DAudibleRange), UpdateRangePercent / 100f);
            E2eOptions.Set(s, _config, nameof(Configuration.LocalSaveLocation), UpdateSaveFolder(s));
            E2eOptions.Set(s, _config, nameof(Configuration.SaveToLocal), true);
            E2eOptions.Set(s, _config, nameof(Configuration.CreateMissingLocalSaveLocation), true);
            _config.Save();
        }).ConfigureAwait(false);

        var prepared = Path.Combine(seams.E2eDirectory, E2eStartupReset.PreparedConfigFileName);
        await File.WriteAllTextAsync(prepared, E2eOldConfig.Reduce(await File.ReadAllTextAsync(seams.ConfigFile, ct).ConfigureAwait(false)), ct)
            .ConfigureAwait(false);
        s.Marks[E2eStartupReset.ConfigHashMark] = E2eStartupReset.Sha256(prepared);
        ctx.Save();

        if (await _reload!.StopEnginesAsync(ctx, ct).ConfigureAwait(false) is { } busy) return SelfTestResult.Fail(busy);
        if (await _reload.CloseWindowsAsync(ctx, ct).ConfigureAwait(false) is { } open) return SelfTestResult.Fail(open);
        var phase = s.Phase;
        await _reload.RequestReloadAsync(ctx, phase, E2eStartupReset.ConfigRequestedMark, ct).ConfigureAwait(false);
        E2eSelfReload.Revert(ctx, phase, E2eStartupReset.ConfigRequestedMark);
        return SelfTestResult.Fail($"{E2eSelfReload.NoReloadWithin(ctx.Request)} after touching the DLL.");
    }

    private async Task<SelfTestResult> CheckUpdatedAsync(E2eContext ctx, E2eUpdateConfigSeams seams, CancellationToken ct)
    {
        var problems = new List<string>();
        var folder = UpdateSaveFolder(ctx.State);

        if (_config.DeveloperMode) problems.Add("developer mode is on after the update");
        if (_config.LocalSaveLocation != folder) problems.Add($"the audio folder setting is '{_config.LocalSaveLocation}' instead of '{folder}'");
        if (Directory.Exists(folder)) problems.Add("the audio folder exists right after the update");
        await RangeKeptAfterUpdateAsync(problems, ct).ConfigureAwait(false);

        var hint = Loc.S(DeveloperModeView.GameDataToolsChatLine);
        var chat = await seams.ChatDuring(() => EkDataOpensNothingAsync(problems, ct), hint, ct).ConfigureAwait(false);
        if (!chat.Any(line => line.Contains(hint, StringComparison.Ordinal))) problems.Add("/ekdata did not print the developer mode hint");

        if (await WaitForEngineAsync(ctx, ct).ConfigureAwait(false) is { } engine) problems.Add(engine);
        else await FolderWithTheFirstClipAsync(ctx, seams, folder, problems, ct).ConfigureAwait(false);

        return problems.Count == 0
            ? SelfTestResult.Pass($"On a config rebuilt from the 0.20.0.0 fields: developer mode off, /ekdata prints the hint, 3D range still {UpdateRangePercent} %, " +
                                  "no audio folder after the reload and after an unsaved line, there with the first saved clip.")
            : SelfTestResult.Fail(string.Join("; ", problems) + ".");
    }

    private async Task RangeKeptAfterUpdateAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        const string name = NativeConfigWindow.ThreeDRangeControl;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) { problems.Add(openError); return; }
        if (await ShowSliderAsync(name, ThreeDPageStep, problems, ct).ConfigureAwait(false))
        {
            var slider = (await _ui.ControlsAsync(config).ConfigureAwait(false)).FirstOrDefault(c => c.Name == name);
            if (slider == null) problems.Add($"{name} not offered");
            else if (E2eUiChecks.SliderProblem(UpdateRangePercent, slider.Value, _config.Voice3DAudibleRange) is { } problem)
                problems.Add($"{name} after the update: {problem}");
        }
        await CloseAllAsync(ct).ConfigureAwait(false);
    }

    private async Task FolderWithTheFirstClipAsync(E2eContext ctx, E2eUpdateConfigSeams seams, string folder, List<string> problems,
        CancellationToken ct)
    {
        if (await seams.SpeakUnsaved(ctx, ct).ConfigureAwait(false) is { } notPlayed)
        {
            problems.Add($"unsaved line: {notPlayed}");
            return;
        }
        // The queue calls the line played before the playback end handler, which made the folder in 0.20.0.0, has run.
        var deadline = DateTime.UtcNow + _absentWait;
        while (!Directory.Exists(folder) && DateTime.UtcNow < deadline) await Task.Delay(_poll, ct).ConfigureAwait(false);
        if (Directory.Exists(folder)) problems.Add("the audio folder appeared without a saved clip");

        await _onFramework(() =>
        {
            foreach (var option in ChatFcScenario.Options) E2eOptions.Set(ctx.State, _config, option, true);
        }).ConfigureAwait(false);
        ctx.Save();
        var (wav, error) = await seams.SaveLine(ctx, ct).ConfigureAwait(false);
        if (error != null) problems.Add($"saved line: {error}");
        // Full paths: the plugin joins its WAV path with '/', also on Windows.
        else if (wav == null || !Path.GetFullPath(wav).StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            problems.Add($"the clip was saved to '{wav}', not into the audio folder");
        if (!Directory.Exists(folder)) problems.Add("no audio folder after the first saved clip");
    }

    private async Task CleanUpUpdateConfigAsync(E2eContext ctx, E2eUpdateConfigSeams seams)
    {
        var s = ctx.State;
        if (!s.Marks.ContainsKey(UpdateConfigMark)) return;
        await _onFramework(() =>
        {
            E2eOptions.Restore(s, _config, UpdateOptions);
            _config.Save();
            seams.ApplyRange(_config.Voice3DAudibleRange);
        }).ConfigureAwait(false);
        try
        {
            if (Directory.Exists(UpdateSaveFolder(s))) Directory.Delete(UpdateSaveFolder(s), recursive: true);
            File.Delete(Path.Combine(seams.E2eDirectory, E2eStartupReset.PreparedConfigFileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ctx.Progress($"update-config left a file behind: {ex.Message}");
        }
        foreach (var mark in new[] { UpdateConfigMark, E2eStartupReset.ConfigRequestedMark, E2eStartupReset.ConfigHashMark,
                     E2eStartupReset.ConfigAppliedMark, E2eStartupReset.ConfigErrorMark, E2eSelfReload.ReloadRequestedMark })
            s.Marks.Remove(mark);
        ctx.Save();
    }
}
