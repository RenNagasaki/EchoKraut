using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Windows.Native;
using Echotools.Logging.DataClasses;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>engine-choice</c> (plan 2026-12-13-ui-engine-page): the Engine tab's engine selector as
/// <see cref="EngineChoiceView"/> decides it (dropdown while AllTalk is the engine, else the plain line), only the
/// selected mode button has the gold text and a click on it dispatches nothing, and the AllTalk switch confirm of the Engine tab (only on a run whose own
/// engine is AllTalk; the confirming answer is covered by part <c>wizard</c>).
/// </summary>
public sealed partial class UiStage
{
    internal const string EnginePageConfirmSkipped =
        "Engine tab switch confirm not run: AllTalk is not the run's own engine (an engine switch there reconnects the backend)";

    private async Task<SelfTestResult> EngineChoiceAsync(E2eContext ctx, CancellationToken ct)
    {
        var engine = _config.BackendSelection;
        var tab = await BackendTabAsync(expand: false, ct).ConfigureAwait(false);
        if (tab.Error != null) return SelfTestResult.Fail(tab.Error);
        var problems = new List<string>();
        var declared = await _ui.DropDownCasesAsync(OwnedWindowIds.Config).ConfigureAwait(false);
        problems.AddRange(EngineSelectorProblems(tab.State!, engine, declared));
        var mode = _config.ActiveInstanceType;
        if (await ModeButtonsProblemAsync(locked: false, ct).ConfigureAwait(false) is { } colours) problems.Add($"mode buttons: {colours}");
        problems.AddRange(await SelectedModeClickAsync(engine, ct).ConfigureAwait(false));
        var confirmRun = engine == TTSBackends.Alltalk;
        if (confirmRun) problems.AddRange(await EnginePageConfirmAsync(ct).ConfigureAwait(false));
        var selector = EngineChoiceView.SelectorShown(engine) ? "engine selector dropdown (AllTalk is the engine)" : $"plain line '{PlainEngineLine()}'";
        var confirm = confirmRun ? "the EchokrauTTS pick asks first and Cancel keeps AllTalk" : EnginePageConfirmSkipped;
        return problems.Count == 0
            ? SelfTestResult.Pass($"{selector}; only the selected mode '{ModeButtonLabel(mode)}' is gold; a click on the selected mode button ({mode}) dispatched nothing; {confirm}.")
            : SelfTestResult.Fail(string.Join("; ", problems) + ".");
    }

    private static readonly AlltalkInstanceType[] ButtonModes = [AlltalkInstanceType.Local, AlltalkInstanceType.Remote, AlltalkInstanceType.None];

    private static string ModeButtonLabel(AlltalkInstanceType mode) => Loc.S(mode switch
    {
        AlltalkInstanceType.Local => "Local TTS",
        AlltalkInstanceType.Remote => "Remote Server",
        _ => "Audio Files Only",
    });

    /// <summary>
    /// Engine tab: the mode buttons' colours (<see cref="E2eLayoutChecks.ModeColours"/>), read until they are right or the UI wait
    /// ends, because the button's timeline needs some frames after a change; then the last problem.
    /// </summary>
    private async Task<string?> ModeButtonsProblemAsync(bool locked, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.StepAsync(config, NativeConfigWindow.EngineTabStep, ct).ConfigureAwait(false) is { } tabError) return tabError;
        var dimmable = ButtonModes.Where(m => m != AlltalkInstanceType.Local || _platform.LocalHostingSupported).Select(ModeButtonLabel).ToList();
        var labels = ButtonModes.Select(ModeButtonLabel).ToList();
        var problem = "the config window is not open";
        var right = await _ui.WaitForAsync(config, w =>
        {
            if (!w.IsOpen) return false;
            var found = E2eLayoutChecks.ModeColours(w.Texts, labels, ModeButtonLabel(_config.ActiveInstanceType), locked, dimmable);
            problem = found ?? problem;
            return found == null;
        }, _ui.Wait, ct).ConfigureAwait(false);
        return right == null ? problem : null;
    }

    internal static string PlainEngineLine() => $"{Loc.S("Engine")}: {EngineChoiceView.Label(TTSBackends.EchokrauTTS)}";

    /// <summary>
    /// The selector while AllTalk is the engine (a dropdown case showing the current engine, no plain line), else the plain
    /// line and neither a dropdown case nor a selector label.
    /// </summary>
    internal static IEnumerable<string> EngineSelectorProblems(OwnedWindowState state, TTSBackends engine, E2eDropDownCases declared)
    {
        if (declared.Error != null)
        {
            yield return $"engine selector cases not readable ({declared.Error})";
            yield break;
        }
        var line = PlainEngineLine();
        var isCase = declared.Cases.Any(c => c.Name == DropDownNames.Backend);
        if (EngineChoiceView.SelectorShown(engine))
        {
            if (!isCase) yield return $"engine selector is no dropdown case although {engine} is the engine";
            var label = EngineChoiceView.Label(engine);
            if (!state.Shows(label)) yield return $"engine selector does not show '{label}'";
            if (state.Shows(line)) yield return $"plain engine line '{line}' shown next to the selector";
            yield break;
        }
        if (isCase) yield return "engine selector offered as a dropdown although only EchokrauTTS is offered";
        if (!state.Shows(line)) yield return $"plain engine line '{line}' not shown";
        foreach (var label in new[] { EngineChoiceView.Label(TTSBackends.Alltalk), EngineChoiceView.Label(TTSBackends.EchokrauTTS) })
            if (state.Shows(label)) yield return $"selector label '{label}' shown although only EchokrauTTS is offered";
    }

    /// <summary>
    /// <c>action:mode-click-selected</c> runs the selected mode button's handler: no new "{engine} instance type:" Backend log
    /// line of <c>SwitchInstanceTypeAsync</c> within the absent wait, and the mode stays.
    /// </summary>
    private async Task<List<string>> SelectedModeClickAsync(TTSBackends engine, CancellationToken ct)
    {
        var mode = _config.ActiveInstanceType;
        var before = new HashSet<LogMessage>(await _backendLog().ConfigureAwait(false), ReferenceEqualityComparer.Instance);
        if (await _ui.StepAsync(OwnedWindowIds.Config, OwnedWindowActions.ModeClickSelected, ct).ConfigureAwait(false) is { } error)
            return [$"{OwnedWindowActions.ModeClickSelected}: {error}"];
        await Task.Delay(_absentWait, ct).ConfigureAwait(false);
        var added = (await _backendLog().ConfigureAwait(false)).Where(m => !before.Contains(m)).ToList();
        var problems = new List<string>();
        var lines = E2eUiChecks.InstanceTypeLines(added, engine);
        if (lines > 0)
            problems.Add($"a click on the selected mode button ({mode}) dispatched a switch ({lines} new '{E2eUiChecks.InstanceTypePrefix(engine)}' Backend log line(s))");
        if (_config.ActiveInstanceType != mode) problems.Add($"a click on the selected mode button changed the mode {mode} to {_config.ActiveInstanceType}");
        return problems;
    }

    /// <summary>
    /// AllTalk is the run's engine: the selector's EchokrauTTS pick opens the switch confirm with its question; closing it
    /// (Cancel) keeps AllTalk. The confirming answer would reconnect the run's backend, so it is left to part <c>wizard</c>.
    /// </summary>
    private async Task<List<string>> EnginePageConfirmAsync(CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        const string confirm = NativeConfigWindow.EngineSwitchConfirmId;
        var problems = new List<string>();
        try
        {
            if (await _ui.StepAsync(config, OwnedWindowActions.EngineRequestEchokrauTts, ct).ConfigureAwait(false) is { } clickError)
                return [$"{OwnedWindowActions.EngineRequestEchokrauTts}: {clickError}"];
            var question = await _ui.WaitForAsync(confirm, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false);
            if (question == null) return [$"{OwnedWindowActions.EngineRequestEchokrauTts} opened no engine switch confirm within {_ui.Wait.TotalSeconds:0} s"];
            var title = Loc.S("Switch from AllTalk to EchokrauTTS?");
            if (!question.Shows(title)) problems.Add($"the Engine tab's engine switch confirm does not show '{title}'");
            await _ui.CloseAsync(confirm, ct).ConfigureAwait(false);
            await _ui.SettleAsync(ct).ConfigureAwait(false);
            if (_config.BackendSelection != TTSBackends.Alltalk)
                problems.Add($"Cancel of the Engine tab's engine switch confirm left {_config.BackendSelection}, not AllTalk");
            return problems;
        }
        finally
        {
            if (await _ui.StateAsync(confirm).ConfigureAwait(false) is { IsOpen: true })
                await _ui.CloseAsync(confirm, CancellationToken.None).ConfigureAwait(false);
        }
    }
}
