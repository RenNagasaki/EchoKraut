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
    /// Part <c>panel-ends</c>: every Settings page (the pronunciation drill-down included), Home, Developer, the Characters
    /// list and page, both Voices-tab panels and the Engine tab's local block (Advanced fold collapsed and open), each scrolled to its end where it scrolls:
    /// its last control (<see cref="SettingsPageLastControl"/>, <see cref="MainTabEnds"/>, <see cref="CharactersEndsAsync"/>)
    /// is shown inside the panel. Runs before the package parts, which change the last texts (status lines).
    /// </summary>
    private async Task<SelfTestResult> PanelEndsAsync(E2eContext ctx, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        var problems = new List<string>();
        var checkedPanels = new List<string>();
        var notes = new List<string>();

        var liveGen = _config.HasLiveGeneration;
        var pages = SettingsPageView.OverviewSections(liveGen).Select(s => s.Id).ToList();
        if (liveGen) pages.Add(SettingsPageView.Pronunciation);
        foreach (var id in pages)
        {
            var (panel, lastText) = (Loc.S(SettingsPageView.TitleKeyOf(id)), Loc.S(SettingsPageLastControl(id, liveGen)));
            if (await _ui.StepAsync(config, NativeConfigWindow.SettingsPageStep(id), ct).ConfigureAwait(false) is { } pageError)
            {
                problems.Add($"{panel}: {pageError}");
                continue;
            }
            await JudgePanelEndAsync(panel, NativeConfigWindow.ScrollSettingsEndStep, NativeConfigWindow.ScrollSettingsStartStep,
                [lastText], problems, ct).ConfigureAwait(false);
            checkedPanels.Add(panel);
        }
        // From the pronunciation page Back leads to Text first.
        for (var i = 0; i < (liveGen ? 2 : 1); i++)
            await _ui.StepAsync(config, NativeConfigWindow.SettingsBackStep, ct).ConfigureAwait(false);

        foreach (var (tabStep, labelKey, endStep, startStep, lastKeys) in MainTabEnds)
        {
            var panel = Loc.S(labelKey);
            if (await _ui.StepAsync(config, tabStep, ct).ConfigureAwait(false) is { } tabError)
            {
                problems.Add($"{panel}: {tabError}");
                continue;
            }
            await JudgePanelEndAsync(panel, endStep, startStep, lastKeys.Select(Loc.S).ToArray(), problems, ct).ConfigureAwait(false);
            checkedPanels.Add(panel);
        }
        await CharactersEndsAsync(problems, checkedPanels, notes, ct).ConfigureAwait(false);

        var steps = await _ui.StepsAsync(config).ConfigureAwait(false);
        if (steps.Contains(VoicesTab))
        {
            await JudgePanelEndAsync(Loc.S("Voice sources"), NativeConfigWindow.VoiceSourcesScrollEndStep,
                NativeConfigWindow.VoiceSourcesScrollStartStep, [], problems, ct,
                (state, _) => VoiceSourcesEndProblems(state) is { Count: > 0 } bands ? string.Join("; ", bands) : null).ConfigureAwait(false);
            checkedPanels.Add(Loc.S(VoicePackTitle));
            checkedPanels.Add(Loc.S(GameVoiceTitle));
            await _ui.StepAsync(config, NativeConfigWindow.VoiceSourcesBackStep, ct).ConfigureAwait(false);
        }
        else if (_config.HasLiveGeneration) problems.Add("the config window offers no Voices tab");

        if (_config.EchokrauTts.InstanceType == AlltalkInstanceType.Local && _config.BackendSelection == TTSBackends.EchokrauTTS)
            await EngineEndsAsync(problems, checkedPanels, notes, ct).ConfigureAwait(false);
        await _ui.CloseAsync(config, ct).ConfigureAwait(false);

        var note = notes.Count == 0 ? "" : $" ({string.Join("; ", notes)})";
        return problems.Count == 0
            ? SelfTestResult.Pass($"Scrolled to the end, the last control is visible in: {string.Join(", ", checkedPanels)}{note}.")
            : SelfTestResult.Fail(string.Join("; ", problems) + note + ".");
    }

    /// <summary>
    /// The Characters list scrolled to its end shows the footer's button and counter ("saved / total clips") inside the
    /// panel; the first character's page shows "Delete saved" and its clip list reaches its last row. Without a mapped
    /// character the page is noted as not checked.
    /// </summary>
    private async Task CharactersEndsAsync(List<string> problems, List<string> checkedPanels, List<string> notes, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var panel = Loc.S("Characters");
        if (await _ui.StepAsync(config, CharactersTab, ct).ConfigureAwait(false) is { } tabError)
        {
            problems.Add($"{panel}: {tabError}");
            return;
        }
        await ListAsync(config, CharactersList).ConfigureAwait(false);
        await JudgePanelEndAsync(panel, E2eSweepSteps.ListEndStep(CharactersList), E2eSweepSteps.ListStartStep(CharactersList),
            [Loc.S("Generate all missing")], problems, ct, CounterProblem).ConfigureAwait(false);
        checkedPanels.Add(panel);

        var page = $"{panel} page";
        var (pageProblem, noRow) = await FirstCharacterPageAsync(ct).ConfigureAwait(false);
        if (pageProblem != null) { problems.Add($"{page}: {pageProblem}"); return; }
        if (noRow) { notes.Add($"{page} not checked: no character mapped"); return; }
        await JudgePanelEndAsync(page, E2eSweepSteps.ListEndStep(ClipsList), null, [Loc.S("Delete saved")], problems, ct).ConfigureAwait(false);
        static bool AtEnd(OwnedWindowControl c) => c.Min == Math.Max(0, c.Max - c.Value);
        var clips = await ListAsync(config, ClipsList, AtEnd).ConfigureAwait(false);
        if (clips == null || !AtEnd(clips))
            problems.Add($"{page} scrolled to its end shows clip rows from {clips?.Min.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"}, " +
                         $"not its last row ({clips?.Max.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"} rows)");
        await _ui.StepAsync(config, E2eSweepSteps.ListStartStep(ClipsList), ct).ConfigureAwait(false);
        await _ui.StepAsync(config, NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false);
        checkedPanels.Add(page);
    }

    /// <summary>The list footer's counter: a text in the form of <see cref="CharacterListView.TotalsFormat"/>, inside the panel.</summary>
    internal static string? CounterProblem(OwnedWindowState state, string panel)
    {
        var parts = Loc.S(CharacterListView.TotalsFormat).Split(["{0}", "{1}"], StringSplitOptions.None);
        var pattern = new System.Text.RegularExpressions.Regex(
            "^" + string.Join(@"\d+", parts.Select(System.Text.RegularExpressions.Regex.Escape)) + "$");
        var counters = state.Texts.Where(t => pattern.IsMatch(t.Text)).ToList();
        if (counters.Count == 0) return $"{panel} does not show its clip counter ('{Loc.S(CharacterListView.TotalsFormat)}')";
        return counters.Any(t => t.InClip) ? null : $"{panel} scrolled to its end cuts its clip counter '{counters[0].Text}' off";
    }

    /// <summary>
    /// The main window's tabs with one panel: the tab step, the label key (panel name), the scroll steps (null: the
    /// panel does not scroll) and the controls that must be visible: Home's footer hint, the Developer tool row and the
    /// last control of its log options. The Characters tab has two levels (<see cref="CharactersEndsAsync"/>).
    /// </summary>
    internal static readonly (string TabStep, string LabelKey, string? EndStep, string? StartStep, string[] LastKeys)[] MainTabEnds =
    [
        (NativeConfigWindow.HomeTabStep, "Home", NativeConfigWindow.HomeScrollEndStep, NativeConfigWindow.HomeScrollStartStep,
            [HomeView.CommandHint]),
        (NativeConfigWindow.DeveloperTabStep, "Developer", null, null, ["Game Data Tools", "Clear logs", "Always jump to bottom"]),
    ];

    private async Task JudgePanelEndAsync(string panel, string? endStep, string? startStep, IReadOnlyList<string> lastTexts,
        List<string> problems, CancellationToken ct, Func<OwnedWindowState, string, string?>? extra = null)
    {
        const string config = OwnedWindowIds.Config;
        if (endStep != null && await _ui.StepAsync(config, endStep, ct).ConfigureAwait(false) is { } scrollError)
        {
            problems.Add($"{panel}: {scrollError}");
            return;
        }
        var state = await _ui.StateAsync(config).ConfigureAwait(false);
        if (state is { IsOpen: true })
        {
            Seen(state);
            foreach (var lastText in lastTexts)
                if (PanelEndProblem(state, panel, lastText) is { } problem) problems.Add(problem);
            if (extra?.Invoke(state, panel) is { } extraProblem) problems.Add(extraProblem);
        }
        else problems.Add($"the config window closed after {(endStep == null ? "showing" : "scrolling")} {panel}");
        if (startStep != null) await _ui.StepAsync(config, startStep, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The last control of each Settings page (Loc key): chat ends with its last channel checkbox, 3D audio with the
    /// range row (its label is the row's text), Text with the pronunciation list button (live generation only),
    /// Storage and sharing with the audio package's status line, which reads "No package operation run yet." until a
    /// package job ran (so <c>panel-ends</c> runs before the package parts), the pronunciation page with its add row.
    /// </summary>
    internal static string SettingsPageLastControl(string id, bool liveGen) => id switch
    {
        SettingsPageView.Dialogue => "Streaming generation (play audio before full text is generated)",
        SettingsPageView.Bubbles => "Use camera as 3D sound source",
        SettingsPageView.Chat => "Voice cross-world linkshells",
        SettingsPageView.ThreeD => "Audible range",
        SettingsPageView.Text => liveGen
            ? SettingsPageView.TitleKeyOf(SettingsPageView.Pronunciation)
            : "Remove punctuation (may reduce speech hallucinations)",
        SettingsPageView.Storage => "No package operation run yet.",
        SettingsPageView.Reset => "Wipe database & local audio",
        SettingsPageView.Developer => DeveloperModeView.CheckboxHint,
        SettingsPageView.Pronunciation => "Add",
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "no Settings page"),
    };

    /// <summary>
    /// The voice sources page scrolled to its end: each panel's last control ("Idle") judged on its own, inside the band
    /// between its fixed title and the next title (voice pack) or the window bottom (game voice), drawn in its clip.
    /// The other panel's "Idle" does not count, so a cut-off panel cannot pass on its neighbour's line.
    /// </summary>
    internal static IReadOnlyList<string> VoiceSourcesEndProblems(OwnedWindowState state)
    {
        var idle = Loc.S("Idle");
        var vpTitle = state.Texts.FirstOrDefault(t => t.Text == Loc.S(VoicePackTitle));
        var gvTitle = state.Texts.FirstOrDefault(t => t.Text == Loc.S(GameVoiceTitle));
        if (vpTitle == null || gvTitle == null)
            return [$"the voice sources page does not show its titles '{Loc.S(VoicePackTitle)}' and '{Loc.S(GameVoiceTitle)}'"];

        var problems = new List<string>();
        foreach (var (title, top, bottom) in new[]
                 {
                     (vpTitle.Text, vpTitle.Rect.Bottom, gvTitle.ScreenY),
                     (gvTitle.Text, gvTitle.Rect.Bottom, state.Position.Y + state.Size.Y),
                 })
        {
            var inBand = state.Texts.Where(t => t.Text == idle && t.ScreenY >= top && t.ScreenY < bottom).ToList();
            if (inBand.Count == 0) problems.Add($"{title} does not show its last control '{idle}'");
            else if (!inBand.Any(t => t.InClip)) problems.Add($"{title} scrolled to its end cuts its last control '{idle}' off");
        }
        return problems;
    }

    /// <summary>
    /// The Engine tab's local block scrolled to its end, with the Advanced fold collapsed (last control the toggle
    /// "[+] Advanced") and open (<see cref="FoldLastControl"/>); the fold is closed again as it was.
    /// </summary>
    private async Task EngineEndsAsync(List<string> problems, List<string> checkedPanels, List<string> notes, CancellationToken ct)
    {
        var panel = Loc.S(LocalHeaderKey);
        var tab = await _backendTab.OpenAsync(expand: false, ct).ConfigureAwait(false);
        if (tab.Error != null)
        {
            problems.Add("Engine tab: " + tab.Error);
            return;
        }
        await JudgePanelEndAsync(panel, NativeConfigWindow.EngineScrollEndStep, NativeConfigWindow.EngineScrollStartStep,
            [E2eBackendTab.AdvancedText(CollapsedMark)], problems, ct).ConfigureAwait(false);
        checkedPanels.Add(panel);

        var unfolded = await _backendTab.OpenAsync(expand: true, ct).ConfigureAwait(false);
        if (unfolded.Error != null)
        {
            problems.Add("Engine tab, Advanced fold: " + unfolded.Error);
            return;
        }
        var openPanel = $"{panel} ({E2eBackendTab.AdvancedText(ExpandedMark)})";
        if (FoldLastControl() is { } last)
        {
            await JudgePanelEndAsync(openPanel, NativeConfigWindow.EngineScrollEndStep, NativeConfigWindow.EngineScrollStartStep,
                [last], problems, ct).ConfigureAwait(false);
            checkedPanels.Add(openPanel);
        }
        else notes.Add($"{openPanel} not checked: no named last control for engine {_config.EchokrauTts.TtsBackendArg} without developer mode");
        await FoldBackAsync(unfolded.Expanded, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The last control of the open Advanced fold: the developer custom-data row in developer mode, else the OmniVoice status
    /// (or its steps dropdown's label while the status is hidden) for omnivoice; null otherwise (XTTS and Qwen end with a
    /// CUDA-only option, Pocket with a dropdown whose label this check does not compute).
    /// </summary>
    internal string? FoldLastControl()
    {
        if (DeveloperModeView.ShowsDevControls(_config)) return Loc.S("Install only custom data");
        if (!EngineOptionScope.AppliesTo(EngineOptionGroup.OmniVoice, _config.EchokrauTts.TtsBackendArg)) return null;
        var status = ExpectedStatus();
        return status.Length > 0 ? status : PocketOptionLabels.LabelOf(StepOptions(), _config.EchokrauTts.OmniVoiceStepsEffective);
    }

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
    /// replaces it, the panel says Done, the folder holds the pack and the voice list lists exactly its samples. While
    /// the download runs every mode button of the Engine tab is greyed and none gold, afterwards the selected one is gold again;
    /// a download that ends before this is seen is a problem, never a silent pass.
    /// </summary>
    private async Task<SelfTestResult> VoicePackAsync(E2eContext ctx, CancellationToken ct)
    {
        if (E2eHost.LocalHostingBlocker(_platform) is { } noLocal) return SelfTestResult.Skip(noLocal);
        var folder = VoicePackTarget.For(_config).EngineFolder;
        if (folder == null) return SelfTestResult.Skip("no local engine: the voice pack does not replace an engine voice folder");
        if (!VoicePackTarget.FolderHasFiles(folder)) return SelfTestResult.Skip($"engine voice folder {folder} is empty: nothing to ask about");

        const string config = OwnedWindowIds.Config;
        const string confirm = NativeConfigWindow.VoicePackConfirmId;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        if (await _ui.StepAsync(config, NativeConfigWindow.VoiceSourcesStep, ct).ConfigureAwait(false) is { } tabError) return SelfTestResult.Fail(tabError);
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
            var lockedProblem = await ModeButtonsProblemAsync(locked: true, ct).ConfigureAwait(false);
            if (await _ui.StepAsync(config, NativeConfigWindow.VoiceSourcesStep, ct).ConfigureAwait(false) is { } backError)
                return SelfTestResult.Fail($"back to the voice sources during the download: {backError}");
            var done = Loc.S("Done");
            var failed = Loc.S(NativeConfigWindow.PlayerStatusFailed);
            if (lockedProblem != null)
            {
                var ended = await _ui.StateAsync(config).ConfigureAwait(false) is { } now && (now.Shows(done) || now.Shows(failed));
                problems.Add($"locked mode buttons not seen during the download: {lockedProblem}" + (ended ? " (the download was over right after the read)" : ""));
            }
            var end = await _ui.WaitForAsync(config, w => w.Shows(done) || w.Shows(failed), _voicePackWait, ct).ConfigureAwait(false);
            if (end == null) return SelfTestResult.Fail($"voice pack not done {_voicePackWait.TotalMinutes:0} min after confirming");
            if (end.Shows(failed)) return SelfTestResult.Fail("the voice pack download failed: " + failed);

            var (fileProblems, fileDetail) = E2eVoicePackFiles.Check(folder);
            problems.AddRange(fileProblems);
            var wavs = Directory.EnumerateFiles(folder, "*.wav", SearchOption.AllDirectories).Count();
            var listed = await WaitForVoiceCountAsync(wavs, ct).ConfigureAwait(false);
            if (listed != wavs) problems.Add($"the voice list lists {listed} voice(s), the folder holds {wavs} sample(s)");

            if (await ModeButtonsProblemAsync(locked: false, ct).ConfigureAwait(false) is { } idleProblem)
                problems.Add($"mode buttons after the download: {idleProblem}");

            return problems.Count == 0
                ? SelfTestResult.Pass($"Download asked first ('{replaces}'); Cancel started nothing and left the folder as it was; " +
                                      $"confirmed: Done, {fileDetail}, the voice list lists all {listed}; during the download every mode button was " +
                                      $"greyed and none gold, afterwards only '{ModeButtonLabel(_config.ActiveInstanceType)}' is gold.")
                : SelfTestResult.Fail(string.Join("; ", problems) + ".");
        }
        finally
        {
            if (await _ui.StateAsync(confirm).ConfigureAwait(false) is { IsOpen: true })
                await _ui.CloseAsync(confirm, CancellationToken.None).ConfigureAwait(false);
            await _ui.StepAsync(config, NativeConfigWindow.VoiceSourcesBackStep, CancellationToken.None).ConfigureAwait(false);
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
