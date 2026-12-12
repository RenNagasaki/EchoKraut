using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Helper.Functional.GameVoice;
using Echokraut.Localization;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Developer mode in the E2E (plan 2026-12-11-ui-developer-mode › T5). Parts that need a dev-only window or the Developer tab
/// switch the mode on through <see cref="SetDeveloperModeAsync"/> (recorded in <c>touchedOptions</c>, so cleanup puts it
/// back after a crash) and the stage restores it after the part. Part <c>dev-off</c> checks what the mode hides and that
/// switching it back and forth needs no reload.
/// </summary>
public sealed partial class UiStage
{
    internal const string DeveloperModeOption = nameof(Configuration.DeveloperMode);

    /// <summary>Sets developer mode on the framework thread, recorded in <c>touchedOptions</c> first.</summary>
    internal static async Task SetDeveloperModeAsync(E2eContext ctx, Configuration config, Func<Action, Task> onFramework, bool on)
    {
        await onFramework(() =>
        {
            E2eOptions.Set(ctx.State, config, DeveloperModeOption, on);
            config.Save();
        }).ConfigureAwait(false);
        ctx.Save();
    }

    /// <summary>Puts developer mode back when a part touched it.</summary>
    internal static async Task RestoreDeveloperModeAsync(E2eContext ctx, Configuration config, Func<Action, Task> onFramework)
    {
        var restored = false;
        await onFramework(() =>
        {
            restored = E2eOptions.Restore(ctx.State, config, [DeveloperModeOption]).Count > 0;
            if (restored) config.Save();
        }).ConfigureAwait(false);
        if (restored) ctx.Save();
    }

    private async Task DeveloperModeAsync(E2eContext ctx, bool on, CancellationToken ct)
    {
        await SetDeveloperModeAsync(ctx, _config, _onFramework, on).ConfigureAwait(false);
        await _ui.SettleAsync(ct).ConfigureAwait(false);
    }

    /// <summary>What the probe answers when it opens a dev-only window without the mode (NativeWindowManager.OnProbe).</summary>
    internal static string NeedsDeveloperMode(string windowId) => $"{windowId} needs developer mode";

    /// <summary>The config window's controls that exist only with developer mode, per step that shows them (Settings page or tab).</summary>
    internal static readonly (string Tab, string Label)[] ConfigDevControls =
    [
        (NativeConfigWindow.SettingsPageStep(SettingsPageView.Reset), "Reload remote mappings"),
        (NativeConfigWindow.SettingsPageStep(SettingsPageView.Storage), "Auto-generate shareable alias variants for player-name dialog"),
        (VoicesTab, "Check the best clips with Whisper (slower, better)"),
        (VoicesTab, "Also detect voice-actor changes (suggestions for the maintainers, best with XTTS)"),
        (VoicesTab, "Game voice characters..."),
    ];

    /// <summary>The EchokrauTTS local section's developer controls (custom data and the test install).</summary>
    internal static readonly string[] BuilderDevLabels =
    [
        "Custom model URL (zip with one root folder)", "Custom voices URL (zip of sample files)", "Install only custom data",
        "Install Test", "Test-installing...",
    ];

    /// <summary>The VCM's backend status label, which sits one icon slot further right while the Game Data Tools gear shows.</summary>
    internal static readonly string[] VcmStatusLabels = ["Audio Files Only", "Backend: online", "Backend: offline", "Backend: checking..."];

    /// <summary>Least shift of the VCM status label between the two modes that counts as the gear's slot (32 px unscaled).</summary>
    internal const float MinGearShift = 12f;

    internal const string DeveloperTabStep = NativeConfigWindow.DeveloperTabStep;
    internal const string GameDataToolsControl = NativeConfigWindow.DeveloperGameDataToolsControl;

    /// <summary>The Settings page with the developer-mode checkbox (shown in both modes).</summary>
    internal static readonly string DeveloperPageStep = NativeConfigWindow.SettingsPageStep(SettingsPageView.Developer);

    /// <summary>
    /// Part <c>dev-off</c>: with the mode off nothing dev-only can be reached (Developer tab, dev-only windows through the probe
    /// and <c>/ekdata</c>, config and builder dev controls, the VCM gear, the NPC Edit game-voice action) while the normal
    /// windows still work; an open game-voice list closes when the mode goes off; switched on again everything is back
    /// without a reload. Then the Settings layout (<see cref="SettingsLayoutAsync"/>).
    /// </summary>
    private async Task<SelfTestResult> DevOffAsync(E2eContext ctx, CancellationToken ct)
    {
        var problems = new List<string>();
        var notes = new List<string>();
        await CloseAllAsync(ct).ConfigureAwait(false);

        await DeveloperModeAsync(ctx, false, ct).ConfigureAwait(false);
        var offX = await DevSurfaceAsync(false, problems, ct).ConfigureAwait(false);
        await DevOnlyWindowsRefusedAsync(problems, ct).ConfigureAwait(false);
        await EkDataOpensNothingAsync(problems, ct).ConfigureAwait(false);
        if (await NpcEditWithoutGameVoiceAsync(problems, ct).ConfigureAwait(false) is { } skipped) notes.Add(skipped);
        if (await _ui.OpenAsync(OwnedWindowIds.EngineStorage, ct).ConfigureAwait(false) is { } storageError)
            problems.Add($"without developer mode {OwnedWindowIds.EngineStorage}: {storageError}");
        await CloseAllAsync(ct).ConfigureAwait(false);

        await DeveloperModeAsync(ctx, true, ct).ConfigureAwait(false);
        await ClosesWhenSwitchedOffAsync(ctx, problems, ct).ConfigureAwait(false);
        await DeveloperModeAsync(ctx, true, ct).ConfigureAwait(false);
        var onX = await DevSurfaceAsync(true, problems, ct).ConfigureAwait(false);
        if (GearShiftProblem(offX, onX) is { } gear) problems.Add(gear);
        await SwitchWithConfigOpenAsync(ctx, problems, ct).ConfigureAwait(false);
        await SettingsLayoutAsync(ctx, problems, notes, ct).ConfigureAwait(false);

        var note = notes.Count == 0 ? "" : $" ({string.Join("; ", notes)})";
        return problems.Count == 0
            ? SelfTestResult.Pass("Without developer mode: no Developer tab, dev-only windows refused, /ekdata opens nothing, no dev control, " +
                                  $"no Game Data Tools gear in the VCM, no Game Data Tools button, engine storage opens; an open game-voice list closes on switching off; everything back on switching on; " +
                                  "switching with the main window open leaves the other windows usable and the Developer tab falls back to Home; Settings opens on the overview with every " +
                                  $"section and its summary, previous/next wrap, Back returns, a changed setting shows after Back{note}.")
            : SelfTestResult.Fail(string.Join("; ", problems) + note + ".");
    }

    /// <summary>
    /// The checkbox path: the mode flips while the config window is open, which rebuilds its tab bar; another window then
    /// takes the focus. A stale collision list in the config window crashed the game here (2026-12-11). Switched off on
    /// the Developer tab, the vanished tab falls back to Home.
    /// </summary>
    private async Task SwitchWithConfigOpenAsync(E2eContext ctx, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        const string other = OwnedWindowIds.VoiceClipManager;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError)
        {
            problems.Add($"config window for the switch while open: {openError}");
            return;
        }
        foreach (var on in new[] { false, true })
        {
            var mode = on ? "on" : "off";
            var fromDeveloperTab = !on && await _ui.StepAsync(config, DeveloperTabStep, ct).ConfigureAwait(false) == null;
            if (!on && !fromDeveloperTab) problems.Add($"{DeveloperTabStep} not offered before switching developer mode off");
            await DeveloperModeAsync(ctx, on, ct).ConfigureAwait(false);
            if (await _ui.StateAsync(config).ConfigureAwait(false) is not { IsOpen: true } state)
                problems.Add($"switching developer mode {mode} closed the config window");
            else if (fromDeveloperTab && HomeProblem(state) is { } home)
                problems.Add($"switching developer mode off on the Developer tab: {home}");
            if (await _ui.OpenAsync(other, ct).ConfigureAwait(false) is { } otherError)
                problems.Add($"after switching developer mode {mode} with the config window open, {other}: {otherError}");
            await _ui.CloseAsync(other, ct).ConfigureAwait(false);
        }
        await _ui.CloseAsync(config, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Main window (Developer tab and its Game Data Tools button, dev controls, the developer-mode checkbox), Backend tab (EchokrauTTS local section) and the
    /// VCM in the mode <paramref name="dev"/>; returns where the VCM status label sits relative to its window (null: not seen).
    /// </summary>
    private async Task<float?> DevSurfaceAsync(bool dev, List<string> problems, CancellationToken ct)
    {
        var mode = dev ? "with developer mode" : "without developer mode";
        const string config = OwnedWindowIds.Config;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) { problems.Add($"{mode}: {openError}"); return null; }
        var steps = await _ui.StepsAsync(config).ConfigureAwait(false);
        if (steps.Contains(DeveloperTabStep) != dev) problems.Add($"{mode} the Developer tab is {(dev ? "missing" : "offered")}");
        await GameDataToolsButtonAsync(dev, mode, problems, ct).ConfigureAwait(false);

        foreach (var tab in ConfigDevControls.Select(c => c.Tab).Append(DeveloperPageStep).Distinct())
        {
            if (!steps.Contains(tab))
            {
                if (tab != VoicesTab) problems.Add($"{mode} the config window offers no {tab}");
                continue;
            }
            if (await _ui.StepAsync(config, tab, ct).ConfigureAwait(false) is { } tabError) { problems.Add($"{mode} {tab}: {tabError}"); continue; }
            var page = IsSettingsPageStep(tab);
            var scrolled = tab == DeveloperPageStep
                && await _ui.StepAsync(config, NativeConfigWindow.ScrollSettingsEndStep, ct).ConfigureAwait(false) == null;
            var expanded = tab == VoicesTab
                && await ExpandSectionAsync(GameVoiceTitle, NativeConfigWindow.GameVoiceToggleStep, ct).ConfigureAwait(false);
            var state = await _ui.StateAsync(config).ConfigureAwait(false);
            if (state is not { IsOpen: true }) { problems.Add($"{mode} the config window closed after {tab}"); break; }
            Seen(state);
            problems.AddRange(DevControlProblems(state, tab, dev));
            if (expanded) await _ui.StepAsync(config, NativeConfigWindow.GameVoiceToggleStep, ct).ConfigureAwait(false);
            if (scrolled) await _ui.StepAsync(config, NativeConfigWindow.ScrollSettingsStartStep, ct).ConfigureAwait(false);
            if (page) await _ui.StepAsync(config, NativeConfigWindow.SettingsBackStep, ct).ConfigureAwait(false);
        }

        if (_config.BackendSelection == TTSBackends.EchokrauTTS)
        {
            var tab = await BackendTabAsync(expand: true, ct).ConfigureAwait(false);
            if (tab.Error != null) problems.Add($"{mode} Backend tab: {tab.Error}");
            else
            {
                problems.AddRange(SectionProblems(tab.State!).Select(p => $"{mode}: {p}"));
                problems.AddRange(BuilderProblems(tab.State!, dev));
            }
            await FoldBackAsync(tab.Expanded, ct).ConfigureAwait(false);
        }
        await _ui.CloseAsync(config, ct).ConfigureAwait(false);
        return await VcmStatusOffsetAsync(mode, problems, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The Developer tab's Game Data Tools button: a control only with developer mode; clicked (Developer tab shown) it
    /// opens the window with live generation and is refused while it is dimmed without (the window stays closed).
    /// </summary>
    private async Task GameDataToolsButtonAsync(bool dev, string mode, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var button = (await _ui.ControlsAsync(config).ConfigureAwait(false))
            .FirstOrDefault(c => c.Kind == OwnedWindowControlKind.Button && c.Name == GameDataToolsControl);
        if ((button != null) != dev)
        {
            problems.Add($"{mode} the Developer tab's Game Data Tools button is {(dev ? "missing" : "offered")}");
            return;
        }
        if (!dev) return;
        var liveGen = _config.HasLiveGeneration;
        if (await _ui.StepAsync(config, DeveloperTabStep, ct).ConfigureAwait(false) is { } tabError)
        {
            problems.Add($"{mode} {DeveloperTabStep}: {tabError}");
            return;
        }
        var clicked = await _ui.StepAsync(config, GameDataToolsControl, ct).ConfigureAwait(false) == null;
        var opened = await _ui.StateAsync(OwnedWindowIds.GameDataTools).ConfigureAwait(false) is { IsOpen: true };
        if (GameDataToolsClickProblem(liveGen, clicked, opened) is { } problem) problems.Add($"{mode} {problem}");
        if (opened) await _ui.CloseAsync(OwnedWindowIds.GameDataTools, ct).ConfigureAwait(false);
    }

    /// <summary>With live generation the click opens Game Data Tools; without it the dimmed button refuses and nothing opens.</summary>
    internal static string? GameDataToolsClickProblem(bool liveGen, bool clicked, bool opened)
    {
        if (liveGen)
            return clicked && opened ? null : $"the Game Data Tools button {(clicked ? "did not open the window" : "refused the click")}";
        if (clicked) return "the Game Data Tools button took a click without live generation";
        return opened ? "Game Data Tools opened without live generation" : null;
    }

    /// <summary>Expands the config window's section <paramref name="title"/> when it is collapsed; true when this call expanded it.</summary>
    private async Task<bool> ExpandSectionAsync(string title, string toggleStep, CancellationToken ct)
    {
        var state = await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false);
        return state != null && Header(state, CollapsedMark, title) != null
            && await _ui.StepAsync(OwnedWindowIds.Config, toggleStep, ct).ConfigureAwait(false) == null;
    }

    /// <summary>The dev controls of <paramref name="tab"/> shown exactly in developer mode; the Developer mode page always shows the checkbox.</summary>
    internal static IEnumerable<string> DevControlProblems(OwnedWindowState state, string tab, bool dev)
    {
        var mode = dev ? "with developer mode" : "without developer mode";
        foreach (var label in ConfigDevControls.Where(c => c.Tab == tab).Select(c => Loc.S(c.Label)))
            if (state.Shows(label) != dev) yield return $"{mode} {tab} {(dev ? "does not show" : "shows")} '{label}'";
        var checkbox = Loc.S(DeveloperModeView.CheckboxLabel);
        if (tab != DeveloperPageStep) yield break;
        // The page title reads the same as the checkbox, so the checkbox is the second such text.
        var shown = state.Texts.Where(t => t.Text == checkbox).ToList();
        if (shown.Count < 2) yield return $"{mode} {tab} does not show '{checkbox}'";
        else if (shown.Count(t => t.InClip) < 2)
            yield return $"{mode} {tab} scrolled to its end cuts '{checkbox}' off";
    }

    /// <summary>
    /// The EchokrauTTS local section: custom data and the test install only with developer mode (the test install also
    /// needs its zip, so only "shown without the mode" is judged for it); the custom-data hint exactly when the builder shows it.
    /// </summary>
    internal IEnumerable<string> BuilderProblems(OwnedWindowState state, bool dev)
    {
        if (_config.EchokrauTts.InstanceType != AlltalkInstanceType.Local) yield break;
        var mode = dev ? "with developer mode" : "without developer mode";
        if (!dev)
            foreach (var label in BuilderDevLabels.Select(Loc.S).Where(state.Shows))
                yield return $"{mode} the EchokrauTTS local section shows '{label}'";
        var customData = Loc.S("Install only custom data");
        if (dev && !state.Shows(customData)) yield return $"{mode} the EchokrauTTS local section does not show '{customData}'";
        var hint = Loc.S(DeveloperModeView.CustomDataHint);
        var hintExpected = NativeEchokrauTtsBuilder.LocalInstanceNodes.CustomDataHintShown(_config);
        if (state.Shows(hint) != hintExpected)
            yield return $"{mode} the custom-data hint is {(hintExpected ? "missing" : "shown")}";
    }

    /// <summary>VCM opened: the status label's X relative to the window (it moves one slot right while the gear shows).</summary>
    private async Task<float?> VcmStatusOffsetAsync(string mode, List<string> problems, CancellationToken ct)
    {
        const string vcm = OwnedWindowIds.VoiceClipManager;
        if (await _ui.OpenAsync(vcm, ct).ConfigureAwait(false) is { } openError) { problems.Add($"{mode}: {openError}"); return null; }
        try
        {
            var state = await _ui.StateAsync(vcm).ConfigureAwait(false);
            if (state is not { IsOpen: true }) { problems.Add($"{mode} {vcm} not open"); return null; }
            Seen(state);
            var labels = VcmStatusLabels.Select(Loc.S).ToHashSet(StringComparer.Ordinal);
            var label = state.Texts.FirstOrDefault(t => labels.Contains(t.Text));
            return label == null ? null : label.ScreenX - state.Position.X;
        }
        finally
        {
            await _ui.CloseAsync(vcm, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The VCM gear is an icon without text: its slot is judged by the status label next to it, which must sit at least
    /// <see cref="MinGearShift"/> further right with developer mode than without.
    /// </summary>
    internal static string? GearShiftProblem(float? offX, float? onX)
    {
        if (offX == null || onX == null) return "VCM status label not seen, the Game Data Tools gear cannot be judged";
        var shift = onX.Value - offX.Value;
        return shift >= MinGearShift
            ? null
            : $"VCM status label at {offX.Value.ToString("0", CultureInfo.InvariantCulture)} px without and " +
              $"{onX.Value.ToString("0", CultureInfo.InvariantCulture)} px with developer mode: the Game Data Tools gear does not follow the mode";
    }

    /// <summary>Each dev-only window: the probe's Open answers "needs developer mode" and the window stays closed.</summary>
    private async Task DevOnlyWindowsRefusedAsync(List<string> problems, CancellationToken ct)
    {
        foreach (var id in new[] { OwnedWindowIds.GameDataTools, OwnedWindowIds.GameVoiceCharacters, OwnedWindowIds.GameVoiceCharacterDetail })
        {
            var error = await _ui.OpenAsync(id, ct).ConfigureAwait(false);
            if (error != NeedsDeveloperMode(id)) problems.Add($"without developer mode opening {id} answered '{error ?? "opened"}' instead of '{NeedsDeveloperMode(id)}'");
            if (await _ui.StateAsync(id).ConfigureAwait(false) is { IsOpen: true })
            {
                problems.Add($"without developer mode {id} is open");
                await _ui.CloseAsync(id, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task EkDataOpensNothingAsync(List<string> problems, CancellationToken ct)
    {
        if (!await _processCommand("/ekdata").ConfigureAwait(false)) { problems.Add("/ekdata not handled without developer mode"); return; }
        await _ui.SettleAsync(ct).ConfigureAwait(false);
        foreach (var w in await _ui.SnapshotAsync().ConfigureAwait(false))
            if (w.IsOpen) problems.Add($"/ekdata without developer mode opened {w.Id}");
        await CloseAllAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// "Edit Character" of a mapped NPC: no game-voice button and no game-voice action. The action is only pressed when the
    /// button is not shown, so a broken gate fails before it can create a character. Returns why it was skipped, if so.
    /// </summary>
    private async Task<string?> NpcEditWithoutGameVoiceAsync(List<string> problems, CancellationToken ct)
    {
        var headers = await OnFrameworkAsync(_npcHeaders).ConfigureAwait(false);
        if (headers.Count == 0) return "NPC Edit not checked: no mapped NPC in the client language";
        var name = headers[0].Split("  |  ")[0];
        const string vcm = OwnedWindowIds.VoiceClipManager;
        const string edit = OwnedWindowIds.NpcEdit;
        try
        {
            if (await _ui.OpenAsync(vcm, ct).ConfigureAwait(false) is { } openError) { problems.Add(openError); return null; }
            if (await _ui.StepAsync(vcm, OwnedWindowActions.EditCharacter(name), ct).ConfigureAwait(false) is { } stepError)
            {
                problems.Add($"Edit Character for {name}: {stepError}");
                return null;
            }
            var state = await _ui.WaitForAsync(edit, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false);
            if (state == null) { problems.Add($"Edit Character for {name} did not open"); return null; }
            await _ui.SettleAsync(ct).ConfigureAwait(false);
            state = await _ui.StateAsync(edit).ConfigureAwait(false) ?? state;
            Seen(state);
            var buttons = GameVoiceButtonTexts().Where(state.Shows).ToList();
            if (buttons.Count > 0)
            {
                problems.Add($"without developer mode Edit Character shows the game-voice button '{buttons[0]}'");
                return null;
            }
            if (await _ui.StepAsync(edit, OwnedWindowActions.NpcEditGameVoice, ct).ConfigureAwait(false) == null)
                problems.Add($"without developer mode Edit Character runs {OwnedWindowActions.NpcEditGameVoice}");
            return null;
        }
        finally
        {
            await _ui.CloseAsync(edit, ct).ConfigureAwait(false);
            await _ui.CloseAsync(vcm, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Every text the NPC Edit game-voice button can carry.</summary>
    internal static IEnumerable<string> GameVoiceButtonTexts() =>
        Enum.GetValues<GameVoiceNpcEditAction>()
            .Select(a => GameVoiceCharacterListView.NpcEditButtonText(new GameVoiceNpcEditPlan(a, null, "", null, [], null)))
            .Append(GameVoiceCharacterListView.NpcEditButtonText(null))
            .Distinct(StringComparer.Ordinal);

    /// <summary>The game-voice list opened with the mode on must close by itself once the mode goes off.</summary>
    private async Task ClosesWhenSwitchedOffAsync(E2eContext ctx, List<string> problems, CancellationToken ct)
    {
        const string list = OwnedWindowIds.GameVoiceCharacters;
        if (await _ui.OpenAsync(list, ct).ConfigureAwait(false) is { } openError)
        {
            problems.Add($"with developer mode {list}: {openError}");
            return;
        }
        await DeveloperModeAsync(ctx, false, ct).ConfigureAwait(false);
        if (await _ui.WaitForAsync(list, w => !w.IsOpen, _ui.Wait, ct).ConfigureAwait(false) == null)
        {
            problems.Add($"{list} stayed open after switching developer mode off");
            await _ui.CloseAsync(list, ct).ConfigureAwait(false);
        }
    }
}
