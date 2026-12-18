using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// The config window's Settings tab as the E2E reads it (plan 2026-12-11-ui-settings-merge, Scope 8): the overview with a
/// title and a summary per section and no page header, the section pages with Back and wrapping previous/next, a changed
/// setting in the summary after Back, and the chat section gone in Audio Files Only mode. A part that opens a page goes
/// back to the overview with <see cref="NativeConfigWindow.SettingsBackStep"/> at its end.
/// </summary>
public sealed partial class UiStage
{
    private const string SettingsPagePrefix = "page:settings/";

    internal static bool IsSettingsPageStep(string step) => step.StartsWith(SettingsPagePrefix, StringComparison.Ordinal);

    /// <summary>
    /// The overview of the Settings tab: every present section's title and its summary (exact, from
    /// <see cref="SettingsPageView.Summary"/>), no chat title without live generation and no page header.
    /// </summary>
    internal static IEnumerable<string> OverviewProblems(OwnedWindowState state, Configuration config, bool liveGen)
    {
        foreach (var (id, labelKey) in SettingsPageView.OverviewSections(liveGen))
        {
            var title = Loc.S(labelKey);
            if (!state.Shows(title)) yield return $"the Settings overview does not show the section '{title}'";
            var summary = SettingsPageView.Summary(id, config, liveGen);
            if (!ShowsSummary(state, summary)) yield return $"the Settings overview does not show the summary '{summary}' of '{title}'";
        }
        var chat = Loc.S(SettingsPageView.TitleKeyOf(SettingsPageView.Chat));
        if (!liveGen && state.Shows(chat)) yield return $"the Settings overview shows '{chat}' without live generation";
        foreach (var header in PageHeaderLabels().Where(state.Shows))
            yield return $"the Settings overview shows the page header's '{header}'";
    }

    /// <summary>
    /// A summary label holds the whole summary and the node cuts it at its width when drawing (ellipsis flag); a label
    /// that holds a cut text ("...", "…") counts when the summary starts with what is left of it.
    /// </summary>
    internal static bool ShowsSummary(OwnedWindowState state, string summary) =>
        state.Texts.Any(t => t.Text == summary || CutPrefix(t.Text) is { Length: > 0 } stem && summary.StartsWith(stem, StringComparison.Ordinal));

    private static string? CutPrefix(string text)
    {
        if (text.EndsWith("...", StringComparison.Ordinal)) return text[..^3];
        return text.EndsWith('…') ? text[..^1] : null;
    }

    private static IEnumerable<string> PageHeaderLabels() => [Loc.S("Back"), Loc.S("Previous"), Loc.S("Next")];

    /// <summary>The page <paramref name="id"/> is shown: its header (Back, title, previous/next) and no other section's title.</summary>
    internal static IEnumerable<string> PageProblems(OwnedWindowState state, string id, bool liveGen)
    {
        var title = Loc.S(SettingsPageView.TitleKeyOf(id));
        foreach (var header in PageHeaderLabels().Where(h => !state.Shows(h)))
            yield return $"the page '{title}' shows no '{header}'";
        if (!state.Shows(title)) yield return $"the page '{title}' is not shown";
        foreach (var (other, labelKey) in SettingsPageView.OverviewSections(liveGen))
            if (other != id && state.Shows(Loc.S(labelKey)))
                yield return $"instead of the page '{title}' the window shows '{Loc.S(labelKey)}'";
    }

    /// <summary>
    /// Part <c>dev-off</c>, main window: the Settings tab opens on the overview; the last section + next = the first, the
    /// first + previous = the last, Back = overview; developer mode switched on its page shows in its summary after Back;
    /// then the Audio Files Only round. Developer mode is put back as it was.
    /// </summary>
    private async Task SettingsLayoutAsync(E2eContext ctx, List<string> problems, List<string> notes, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        await _ui.CloseAsync(config, ct).ConfigureAwait(false);
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) { problems.Add($"Settings layout: {openError}"); return; }
        var liveGen = _config.HasLiveGeneration;
        // The window opens on Home; the Settings tab of a freshly built window starts on its overview.
        if (await SettingsStepAsync(SettingsTabStep, problems, ct).ConfigureAwait(false)
            && await SettingsStateAsync("after opening", problems) is { } opened)
            problems.AddRange(OverviewProblems(opened, _config, liveGen).Select(p => $"after opening {p}"));

        var sections = SettingsPageView.OverviewSections(liveGen);
        (string Page, string Step, string Expected)[] wraps =
        [
            (sections[^1].Id, NativeConfigWindow.SettingsNextStep, sections[0].Id),
            (sections[0].Id, NativeConfigWindow.SettingsPrevStep, sections[^1].Id),
        ];
        foreach (var (page, step, expected) in wraps)
            await PageStepAsync(page, step, expected, liveGen, problems, ct).ConfigureAwait(false);
        if (await SettingsStepAsync(NativeConfigWindow.SettingsBackStep, problems, ct).ConfigureAwait(false)
            && await SettingsStateAsync("after Back", problems) is { } back)
            problems.AddRange(OverviewProblems(back, _config, liveGen).Select(p => $"after Back {p}"));

        await SummaryAfterBackAsync(ctx, problems, ct).ConfigureAwait(false);
        await AudioFilesOnlyRoundAsync(problems, notes, ct).ConfigureAwait(false);
        await _ui.CloseAsync(config, ct).ConfigureAwait(false);
    }

    /// <summary>Opens <paramref name="page"/>, runs <paramref name="step"/> (next/previous) and judges the page it lands on.</summary>
    private async Task PageStepAsync(string page, string step, string expected, bool liveGen, List<string> problems, CancellationToken ct)
    {
        if (!await SettingsStepAsync(NativeConfigWindow.SettingsPageStep(page), problems, ct).ConfigureAwait(false)) return;
        if (!await SettingsStepAsync(step, problems, ct).ConfigureAwait(false)) return;
        var where = $"{page} + {step}";
        if (await SettingsStateAsync(where, problems) is { } state)
            problems.AddRange(PageProblems(state, expected, liveGen).Select(p => $"{where}: {p}"));
    }

    /// <summary>Developer mode flipped while its page is shown: after Back the Developer summary names the new value.</summary>
    private async Task SummaryAfterBackAsync(E2eContext ctx, List<string> problems, CancellationToken ct)
    {
        var original = _config.DeveloperMode;
        if (!await SettingsStepAsync(DeveloperPageStep, problems, ct).ConfigureAwait(false)) return;
        var before = SettingsPageView.Summary(SettingsPageView.Developer, _config, _config.HasLiveGeneration);
        try
        {
            await DeveloperModeAsync(ctx, !original, ct).ConfigureAwait(false);
            if (!await SettingsStepAsync(NativeConfigWindow.SettingsBackStep, problems, ct).ConfigureAwait(false)) return;
            var after = SettingsPageView.Summary(SettingsPageView.Developer, _config, _config.HasLiveGeneration);
            if (await SettingsStateAsync("after switching developer mode", problems) is not { } state) return;
            if (after == before) problems.Add($"the Developer summary '{before}' does not depend on developer mode");
            else if (!ShowsSummary(state, after))
                problems.Add($"after switching developer mode and Back the overview does not show '{after}'"
                             + (ShowsSummary(state, before) ? $" (still '{before}')" : ""));
        }
        finally
        {
            await DeveloperModeAsync(ctx, original, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Audio Files Only switched with the Voices tab active: the tab bar rebuilds without Voices and the window falls back
    /// to Home; then the focus change of <see cref="SwitchWithConfigOpenAsync"/>: the window stays open and answers; the
    /// Engine tab shows the None-mode line, the overview has no chat row and next from NPC Bubbles opens 3D audio. The
    /// mode goes back with the Engine tab active and the chat row is there again. Skipped (noted) when the run has no
    /// live generation to switch away from.
    /// </summary>
    private async Task AudioFilesOnlyRoundAsync(List<string> problems, List<string> notes, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (!_config.HasLiveGeneration)
        {
            notes.Add("Audio Files Only round not run: the run has no live generation to switch away from");
            return;
        }
        var engine = _config.BackendSelection;
        var mode = _config.ActiveInstanceType;
        try
        {
            if (!await SettingsStepAsync(VoicesTab, problems, ct).ConfigureAwait(false)) return;
            await SwitchModeAsync(engine, AlltalkInstanceType.None, ct).ConfigureAwait(false);
            if (_config.HasLiveGeneration)
            {
                notes.Add("Audio Files Only round not run: the mode switch did not take effect");
                return;
            }
            await VoicesTabGoneAsync(problems, ct).ConfigureAwait(false);
            if (!await StillUsableAfterFocusChangeAsync("switching to Audio Files Only", "Voices", problems, ct).ConfigureAwait(false)) return;
            if (await SettingsStepAsync(NativeConfigWindow.EngineTabStep, problems, ct).ConfigureAwait(false)
                && await SettingsStateAsync("Engine tab in Audio Files Only", problems) is { } backend)
            {
                var line = Loc.S(NoneModeLine);
                if (!backend.Shows(line)) problems.Add($"the Engine tab in Audio Files Only mode does not show '{line}'");
            }
            if (await SettingsStepAsync(SettingsTabStep, problems, ct).ConfigureAwait(false)
                && await SettingsStateAsync("Settings in Audio Files Only", problems) is { } overview)
                problems.AddRange(OverviewProblems(overview, _config, liveGen: false).Select(p => $"in Audio Files Only mode {p}"));
            await PageStepAsync(SettingsPageView.Bubbles, NativeConfigWindow.SettingsNextStep, SettingsPageView.ThreeD, false, problems, ct)
                .ConfigureAwait(false);
            await SettingsStepAsync(NativeConfigWindow.SettingsBackStep, problems, ct).ConfigureAwait(false);
        }
        finally
        {
            await _ui.StepAsync(config, NativeConfigWindow.EngineTabStep, ct).ConfigureAwait(false);
            await SwitchModeAsync(engine, mode, ct).ConfigureAwait(false);
        }
        if (_config.ActiveInstanceType != mode) { problems.Add($"mode not put back ({_config.ActiveInstanceType} instead of {mode})"); return; }
        if (!await StillUsableAfterFocusChangeAsync($"switching back to {mode}", "Engine", problems, ct).ConfigureAwait(false)) return;
        if (await SettingsStepAsync(SettingsTabStep, problems, ct).ConfigureAwait(false)
            && await SettingsStateAsync($"Settings back in {mode}", problems) is { } again)
            problems.AddRange(OverviewProblems(again, _config, _config.HasLiveGeneration).Select(p => $"back in {mode} mode {p}"));
    }

    internal const string SettingsTabStep = NativeConfigWindow.SettingsTabStep;
    internal const string NoneModeLine = Windows.Native.NativeConfigWindow.NoneModeHint;

    /// <summary>Without live generation the Voices tab is gone and the window shows Home instead of the vanished tab.</summary>
    private async Task VoicesTabGoneAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if ((await _ui.StepsAsync(config).ConfigureAwait(false)).Contains(VoicesTab))
            problems.Add($"in Audio Files Only mode the config window still offers {VoicesTab}");
        var home = await _ui.WaitForAsync(config, w => !w.IsOpen || HomeProblem(w) == null, _ui.Wait, ct).ConfigureAwait(false);
        if (home is { IsOpen: true }) Seen(home);
        else if (await _ui.StateAsync(config).ConfigureAwait(false) is { IsOpen: true } state)
            problems.Add($"switching to Audio Files Only on the Voices tab: {HomeProblem(state)}");
    }

    /// <summary>Another window takes the focus; the config window (switched on <paramref name="tab"/>) must still be open and run a step.</summary>
    private async Task<bool> StillUsableAfterFocusChangeAsync(string after, string tab, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        const string other = FocusOtherWindow;
        if (await _ui.OpenAsync(other, ct).ConfigureAwait(false) is { } otherError)
            problems.Add($"after {after} with the {tab} tab active, {other}: {otherError}");
        await _ui.CloseAsync(other, ct).ConfigureAwait(false);
        if (await _ui.StateAsync(config).ConfigureAwait(false) is not { IsOpen: true })
        {
            problems.Add($"{after} with the {tab} tab active closed the config window");
            return false;
        }
        if (await _ui.StepAsync(config, SettingsTabStep, ct).ConfigureAwait(false) is { } stepError)
        {
            problems.Add($"after {after} the config window does not answer ({SettingsTabStep}: {stepError})");
            return false;
        }
        return true;
    }

    /// <summary>Engine (restored, never chosen: AllTalk is not offered on an EchokrauTTS config) and instance type through the wizard controller.</summary>
    private async Task SwitchModeAsync(TTSBackends engine, AlltalkInstanceType mode, CancellationToken ct)
    {
        await _onFramework(() =>
        {
            _wizard.RestoreEngine(engine);
            _wizard.ChooseMode(mode);
        }).ConfigureAwait(false);
        await _ui.SettleAsync(ct).ConfigureAwait(false);
    }

    private async Task<bool> SettingsStepAsync(string step, List<string> problems, CancellationToken ct)
    {
        if (await _ui.StepAsync(OwnedWindowIds.Config, step, ct).ConfigureAwait(false) is not { } error) return true;
        problems.Add($"{step}: {error}");
        return false;
    }

    private async Task<OwnedWindowState?> SettingsStateAsync(string when, List<string> problems)
    {
        var state = await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false);
        if (state is not { IsOpen: true })
        {
            problems.Add($"the config window closed ({when})");
            return null;
        }
        Seen(state);
        return state;
    }
}
