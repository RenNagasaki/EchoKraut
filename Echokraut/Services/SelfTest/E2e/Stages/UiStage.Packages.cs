using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Windows.E2eUi;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// The player-facing parts that moved out of Game Data Tools (plan 2026-12-11-ui-developer-mode): the voice pack in the
/// Voices tab with its "Replace the voices?" question, the audio package on the Settings page Storage and sharing in Audio Files Only mode,
/// and the panels whose last control KamiToolKit can drop (each scrolled to its end, the last control must be inside
/// the visible area).
/// </summary>
public sealed partial class UiStage
{
    private const string VoicePackTitle = "Voice pack";

    /// <summary>
    /// Part <c>panel-ends</c>: every Settings page, both Voices-tab panels and the EchokrauTTS local section, each scrolled
    /// to its end: its last control (<see cref="SettingsPageLastControl"/>) is shown inside the panel. Runs before the
    /// package parts, which change the last texts (status lines).
    /// </summary>
    private async Task<SelfTestResult> PanelEndsAsync(E2eContext ctx, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        var problems = new List<string>();
        var checkedPanels = new List<string>();

        foreach (var (id, _) in SettingsPageView.Sections(_config.HasLiveGeneration))
        {
            var (panel, lastText) = (Loc.S(SettingsPageView.LabelKeyOf(id)), Loc.S(SettingsPageLastControl(id)));
            if (await _ui.StepAsync(config, NativeConfigWindow.SettingsPageStep(id), ct).ConfigureAwait(false) is { } pageError)
            {
                problems.Add($"{panel}: {pageError}");
                continue;
            }
            await JudgePanelEndAsync(panel, NativeConfigWindow.ScrollSettingsEndStep, NativeConfigWindow.ScrollSettingsStartStep,
                lastText, problems, ct).ConfigureAwait(false);
            checkedPanels.Add(panel);
        }
        await _ui.StepAsync(config, NativeConfigWindow.SettingsBackStep, ct).ConfigureAwait(false);

        var steps = await _ui.StepsAsync(config).ConfigureAwait(false);
        if (steps.Contains(VoicesTab))
        {
            await _ui.StepAsync(config, VoicesTab, ct).ConfigureAwait(false);
            foreach (var (title, toggle) in new[]
                     {
                         (GameVoiceTitle, NativeConfigWindow.GameVoiceToggleStep),
                         (VoicePackTitle, NativeConfigWindow.VoicePackToggleStep),
                     })
            {
                var expanded = await ExpandSectionAsync(title, toggle, ct).ConfigureAwait(false);
                await JudgePanelEndAsync(title, NativeConfigWindow.ScrollVoicesPanelEndStep, NativeConfigWindow.ScrollVoicesPanelStartStep,
                    Loc.S("Idle"), problems, ct).ConfigureAwait(false);
                checkedPanels.Add(title);
                if (expanded) await _ui.StepAsync(config, toggle, ct).ConfigureAwait(false);
            }
        }
        else problems.Add("the config window offers no Voices tab");

        if (_config.EchokrauTts.InstanceType == AlltalkInstanceType.Local && _config.BackendSelection == TTSBackends.EchokrauTTS)
        {
            var tab = await _backendTab.OpenAsync(expand: true, ct).ConfigureAwait(false);
            if (tab.Error != null) problems.Add("Backend tab: " + tab.Error);
            else
            {
                await JudgePanelEndAsync("EchokrauTTS local instance", NativeConfigWindow.ScrollEndStep, NativeConfigWindow.ScrollStartStep,
                    Loc.S("Engines and disk space..."), problems, ct).ConfigureAwait(false);
                checkedPanels.Add("EchokrauTTS local instance");
            }
            await FoldBackAsync(tab.Expanded, ct).ConfigureAwait(false);
        }
        await _ui.CloseAsync(config, ct).ConfigureAwait(false);

        return problems.Count == 0
            ? SelfTestResult.Pass($"Scrolled to the end, the last control is visible in: {string.Join(", ", checkedPanels)}.")
            : SelfTestResult.Fail(string.Join("; ", problems) + ".");
    }

    private async Task JudgePanelEndAsync(string panel, string endStep, string startStep, string lastText, List<string> problems,
        CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.StepAsync(config, endStep, ct).ConfigureAwait(false) is { } scrollError)
        {
            problems.Add($"{panel}: {scrollError}");
            return;
        }
        var state = await _ui.StateAsync(config).ConfigureAwait(false);
        if (state is { IsOpen: true })
        {
            Seen(state);
            if (PanelEndProblem(state, panel, lastText) is { } problem) problems.Add(problem);
        }
        else problems.Add($"the config window closed after scrolling {panel}");
        await _ui.StepAsync(config, startStep, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The last control of each Settings page (Loc key): chat ends with its last channel checkbox, 3D audio with the
    /// range row (its label is the row's text), Storage and sharing with the audio package's status line, which reads
    /// "No package operation run yet." until a package job ran (so <c>panel-ends</c> runs before the package parts).
    /// </summary>
    internal static string SettingsPageLastControl(string id) => id switch
    {
        SettingsPageView.Dialogue => "Streaming generation (play audio before full text is generated)",
        SettingsPageView.Bubbles => "Use camera as 3D sound source",
        SettingsPageView.Chat => "Voice cross-world linkshells",
        SettingsPageView.ThreeD => "Audible range",
        SettingsPageView.Text => "Remove punctuation (may reduce speech hallucinations)",
        SettingsPageView.Storage => "No package operation run yet.",
        SettingsPageView.Reset => "Wipe database & local audio",
        SettingsPageView.Developer => DeveloperModeView.CheckboxHint,
        SettingsPageView.Help => "Join discord server",
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "no Settings page"),
    };

    internal static string? PanelEndProblem(OwnedWindowState state, string panel, string lastText)
    {
        if (!state.Shows(lastText)) return $"{panel} does not show its last control '{lastText}'";
        return state.Texts.Any(t => t.Text == lastText && t.InClip)
            ? null
            : $"{panel} scrolled to its end cuts its last control '{lastText}' off";
    }

    /// <summary>
    /// Part <c>voice-pack</c> (local engine only): Download asks "Replace the voices?" because the engine voice folder
    /// has files; closing the question (Cancel) starts nothing and leaves the folder as it was; Download + confirm
    /// replaces it, the panel says Done, the folder holds the pack and the voice list lists exactly its samples.
    /// </summary>
    private async Task<SelfTestResult> VoicePackAsync(E2eContext ctx, CancellationToken ct)
    {
        var folder = VoicePackTarget.For(_config).EngineFolder;
        if (folder == null) return SelfTestResult.Skip("no local engine: the voice pack does not replace an engine voice folder");
        if (!VoicePackTarget.FolderHasFiles(folder)) return SelfTestResult.Skip($"engine voice folder {folder} is empty: nothing to ask about");

        const string config = OwnedWindowIds.Config;
        const string confirm = NativeConfigWindow.VoicePackConfirmId;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        if (await _ui.StepAsync(config, VoicesTab, ct).ConfigureAwait(false) is { } tabError) return SelfTestResult.Fail(tabError);
        var expanded = await ExpandSectionAsync(VoicePackTitle, NativeConfigWindow.VoicePackToggleStep, ct).ConfigureAwait(false);
        var problems = new List<string>();
        try
        {
            var before = FolderSnapshot(folder);
            if (await AskAsync() is { } askError) return SelfTestResult.Fail(askError);
            var question = await _ui.StateAsync(confirm).ConfigureAwait(false);
            var replaces = string.Format(Loc.S("Replaces the voices in {0}."), folder);
            foreach (var text in new[] { Loc.S("Replace the voices?"), replaces })
                if (question == null || !question.Shows(text)) problems.Add($"the question does not show '{text}'");

            await _ui.CloseAsync(confirm, ct).ConfigureAwait(false);
            await Task.Delay(_absentWait, ct).ConfigureAwait(false);
            var afterCancel = await _ui.StateAsync(config).ConfigureAwait(false);
            if (afterCancel != null && afterCancel.Shows(Loc.S("Stop"))) problems.Add("Cancel started the download (the button says Stop)");
            if (!FolderSnapshot(folder).SequenceEqual(before)) problems.Add($"Cancel changed {folder}");

            if (await AskAsync() is { } askAgain) return SelfTestResult.Fail(problems.Append(askAgain).Aggregate((a, b) => $"{a}; {b}") + ".");
            if (await _ui.StepAsync(config, NativeConfigWindow.VoicePackConfirmStep, ct).ConfigureAwait(false) is { } confirmError)
                return SelfTestResult.Fail($"{NativeConfigWindow.VoicePackConfirmStep}: {confirmError}");
            var done = Loc.S("Done");
            var failed = Loc.S(NativeConfigWindow.PlayerStatusFailed);
            var end = await _ui.WaitForAsync(config, w => w.Shows(done) || w.Shows(failed), _voicePackWait, ct).ConfigureAwait(false);
            if (end == null) return SelfTestResult.Fail($"voice pack not done {_voicePackWait.TotalMinutes:0} min after confirming");
            if (end.Shows(failed)) return SelfTestResult.Fail("the voice pack download failed: " + failed);

            var (fileProblems, fileDetail) = E2eVoicePackFiles.Check(folder);
            problems.AddRange(fileProblems);
            var wavs = Directory.EnumerateFiles(folder, "*.wav", SearchOption.AllDirectories).Count();
            var listed = await WaitForVoiceCountAsync(wavs, ct).ConfigureAwait(false);
            if (listed != wavs) problems.Add($"the voice list lists {listed} voice(s), the folder holds {wavs} sample(s)");

            return problems.Count == 0
                ? SelfTestResult.Pass($"Download asked first ('{replaces}'); Cancel started nothing and left the folder as it was; " +
                                      $"confirmed: Done, {fileDetail}, the voice list lists all {listed}.")
                : SelfTestResult.Fail(string.Join("; ", problems) + ".");
        }
        finally
        {
            if (await _ui.StateAsync(confirm).ConfigureAwait(false) is { IsOpen: true })
                await _ui.CloseAsync(confirm, CancellationToken.None).ConfigureAwait(false);
            if (expanded) await _ui.StepAsync(config, NativeConfigWindow.VoicePackToggleStep, CancellationToken.None).ConfigureAwait(false);
        }

        async Task<string?> AskAsync()
        {
            if (await _ui.StepAsync(config, NativeConfigWindow.VoicePackDownloadStep, ct).ConfigureAwait(false) is { } clickError)
                return $"{NativeConfigWindow.VoicePackDownloadStep}: {clickError}";
            return await _ui.WaitForAsync(confirm, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false) == null
                ? "Download into a non-empty engine voice folder did not ask 'Replace the voices?'"
                : null;
        }
    }

    /// <summary>Name, size and write time of every file under <paramref name="folder"/>, sorted.</summary>
    internal static IReadOnlyList<string> FolderSnapshot(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .Select(f => $"{Path.GetRelativePath(folder, f.FullName)}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>The voice list's count once it equals <paramref name="expected"/>, else after <c>_statusWait</c> of polling.</summary>
    private async Task<int> WaitForVoiceCountAsync(int expected, CancellationToken ct)
    {
        var polls = Math.Max(1, (int)Math.Ceiling(_statusWait / _poll));
        var count = _voices().Count;
        for (var i = 0; i < polls && count != expected; i++)
        {
            await Task.Delay(_poll, ct).ConfigureAwait(false);
            count = _voices().Count;
        }
        return count;
    }

    /// <summary>
    /// Part <c>audio-package</c>: in Audio Files Only mode the page Storage and sharing › Audio package offers Export and Import;
    /// Export writes a package of the stored clips, Import reads it back without a failure. The mode is put back.
    /// </summary>
    private async Task<SelfTestResult> AudioPackageAsync(E2eContext ctx, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var engine = _config.BackendSelection;
        var mode = _config.ActiveInstanceType;
        var package = Path.Combine(Path.GetTempPath(), $"ek-e2e-{ctx.State.Id}.ekpack");
        var problems = new List<string>();
        try
        {
            await SwitchModeAsync(engine, AlltalkInstanceType.None, ct).ConfigureAwait(false);
            if (_config.HasLiveGeneration) return SelfTestResult.Fail("Audio Files Only mode did not take effect");

            if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
            if (await _ui.StepAsync(config, StoragePageStep, ct).ConfigureAwait(false) is { } pageError) return SelfTestResult.Fail(pageError);
            var controls = await _ui.ControlsAsync(config).ConfigureAwait(false);
            foreach (var name in new[] { NativeConfigWindow.PackageExportControl, NativeConfigWindow.PackageImportControl })
                if (controls.FirstOrDefault(c => c.Name == name) is not { Value: 1 })
                    problems.Add($"'{name}' is not usable in Audio Files Only mode");
            if (File.Exists(package)) File.Delete(package);
            if (await _ui.StepAsync(config, E2eSweepSteps.TypeStep(NativeConfigWindow.PackagePathField, package), ct).ConfigureAwait(false) is { } typeError)
                return SelfTestResult.Fail("package path: " + typeError);

            var exported = await RunPackageAsync(NativeConfigWindow.PackageExportStep, Loc.S("Package written"), "Export failed", ct).ConfigureAwait(false);
            if (exported.Error != null) return SelfTestResult.Fail(string.Join("; ", problems.Append(exported.Error)) + ".");
            var size = File.Exists(package) ? new FileInfo(package).Length : 0;
            if (size == 0) problems.Add($"Export wrote no package at {package}");

            var imported = await RunPackageAsync(NativeConfigWindow.PackageImportStep, Loc.S("Package imported"), "Import failed", ct).ConfigureAwait(false);
            if (imported.Error != null) problems.Add(imported.Error);
            else if (!ShowsPart(imported.State!, $"{Loc.S("Failed")}: 0")) problems.Add("Import reports failed clips");

            return problems.Count == 0
                ? SelfTestResult.Pass($"Audio Files Only: Export wrote {size / 1024} KB, Import read it back with no failure; mode put back.")
                : SelfTestResult.Fail(string.Join("; ", problems) + ".");
        }
        finally
        {
            await _ui.StepAsync(config, NativeConfigWindow.SettingsBackStep, CancellationToken.None).ConfigureAwait(false);
            await SwitchModeAsync(engine, mode, CancellationToken.None).ConfigureAwait(false);
            await _ui.CloseAsync(config, CancellationToken.None).ConfigureAwait(false);
            if (File.Exists(package)) File.Delete(package);
        }
    }

    private static bool ShowsPart(OwnedWindowState state, string part)
        => state.Texts.Any(t => t.Text.Contains(part, StringComparison.Ordinal));

    private sealed record PackageRun(OwnedWindowState? State, string? Error);

    private async Task<PackageRun> RunPackageAsync(string step, string success, string failedKey, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.StepAsync(config, step, ct).ConfigureAwait(false) is { } error) return new(null, $"{step}: {error}");
        var failed = Loc.S(failedKey);
        var end = await _ui.WaitForAsync(config, w => ShowsPart(w, success) || ShowsPart(w, failed),
            _packageWait, ct).ConfigureAwait(false);
        if (end == null) return new(null, $"'{success}' not shown {_packageWait.TotalMinutes:0} min after {step}");
        return ShowsPart(end, failed) ? new(end, $"{step}: {failed}") : new(end, null);
    }
}
