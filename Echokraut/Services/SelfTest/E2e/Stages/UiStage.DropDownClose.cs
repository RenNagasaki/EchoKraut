using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Helper.Functional;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>dropdown-close</c> (plan 2026-12-13-dropdown-collapse-on-hide, T2b): every declared dropdown case of the main
/// window, the First-Time wizard, Game Data Tools and the game-voice character detail, in 3 rounds of each declared switch,
/// the SafeClose path and the game close callback, each close followed by another own window. The state after each
/// switch or close (nothing open, focus slots back to the baseline, no focus collision node catching clicks) is the evidence;
/// every failure is collected. The Talk toolbar only while a Talk addon is shown.
/// </summary>
public sealed partial class UiStage
{
    internal const int DropDownCloseRounds = 3;

    /// <summary>How long the Talk sub-check waits for the game's Talk addon to hide (it never advances it).</summary>
    internal static readonly TimeSpan TalkHideWait = TimeSpan.FromSeconds(60);

    /// <summary>Planned cases (main window 12, wizard 4, Game Data Tools 1, detail 1), at most 4 switches each.</summary>
    internal const int DropDownCloseCases = 18;
    internal const int DropDownCloseMaxSwitches = 4;
    /// <summary>Switches applied in the window's next update (<c>open-other-character</c>): 5 cases, each may wait a <see cref="ListWait"/>.</summary>
    internal const int DropDownCloseDeferredSwitches = 5;
    internal static readonly TimeSpan DropDownStepBudget = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan DropDownCloseWaitBudget = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Per case 3 rounds x (open + each switch + 2 closes with absent wait + other window open/close), plus the waits of the
    /// deferred switches and the Talk hide wait.
    /// </summary>
    internal static TimeSpan DropDownCloseBudget =>
        DropDownCloseCases * DropDownCloseRounds
        * ((1 + DropDownCloseMaxSwitches) * DropDownStepBudget + 2 * (DropDownCloseWaitBudget + 2 * DropDownStepBudget))
        + DropDownCloseRounds * DropDownCloseDeferredSwitches * ListWait
        + TalkHideWait;

    internal const string TalkNoAddon = "talk: not checkable (no Talk addon)";

    private static readonly OwnedWindowProbeKind[] ClosePaths = [OwnedWindowProbeKind.Close, OwnedWindowProbeKind.CloseCallback];

    /// <summary>One window of the part: how it opens, the other own window opened after each close, its minimum cases.</summary>
    private sealed record DropDownWindow(string Id, string Other, Func<CancellationToken, Task<string?>> Open,
        IReadOnlyList<string> Minimum, Func<Task>? BeforeOpenStep = null);

    private IReadOnlyList<DropDownWindow> DropDownWindows()
    {
        // The engine dropdowns sit in the EchokrauTTS local section, which a host without local hosting never shows.
        IReadOnlyList<string> local = _platform.LocalHostingSupported ? [DropDownNames.Engine, .. EngineOptionDropDowns()] : [];
        return
        [
            new(OwnedWindowIds.Config, OwnedWindowIds.GameVoiceCharacters, ct => _ui.OpenAsync(OwnedWindowIds.Config, ct),
                [.. EngineChoiceView.SelectorShown(_config.BackendSelection) ? [DropDownNames.Backend] : Array.Empty<string>(),
                 .. local, DropDownNames.ResetTarget, DropDownNames.PackageLanguage,
                 DropDownNames.CharactersShow, DropDownNames.CharactersQuests, DropDownNames.PageVoice, DropDownNames.PageRace,
                 DropDownNames.PageGender]),
            new(OwnedWindowIds.FirstTime, OwnedWindowIds.GameVoiceCharacters, ct => _ui.OpenAsync(OwnedWindowIds.FirstTime, ct),
                local, WizardOnEngineSettingsAsync),
            new(OwnedWindowIds.GameDataTools, OwnedWindowIds.GameVoiceCharacters, ct => _ui.OpenAsync(OwnedWindowIds.GameDataTools, ct),
                [DropDownNames.QuestType]),
            // The changelog opens only in its update mode through the probe ("I've read it" moves the marker): the main window instead.
            new(OwnedWindowIds.GameVoiceCharacterDetail, OwnedWindowIds.Config, OpenGameVoiceDetailAsync, [DropDownNames.ContextLanguage]),
        ];
    }

    /// <summary>
    /// The option dropdowns the configured EchokrauTTS engine shows (<see cref="EngineOptionScope"/>, as the builder decides); they
    /// sit in the Advanced fold, whose case navigate opens it and whose switch <c>ek-advanced-collapse</c> closes it.
    /// </summary>
    private IReadOnlyList<string> EngineOptionDropDowns()
    {
        var engine = _config.EchokrauTts.TtsBackendArg;
        var names = new List<string>();
        if (EngineOptionScope.AppliesTo(EngineOptionGroup.Pocket, engine)) names.AddRange([DropDownNames.PocketLayers, DropDownNames.PocketSteps]);
        if (EngineOptionScope.AppliesTo(EngineOptionGroup.OmniVoice, engine)) names.Add(DropDownNames.OmniVoiceSteps);
        return names;
    }

    /// <summary>
    /// The wizard's engine settings are step 1; after its Back switch it stands on step 0, which only <c>ChooseMode</c>
    /// leaves. Chosen with the mode the config already has (what part <c>wizard</c> puts back), so nothing changes.
    /// </summary>
    private Task WizardOnEngineSettingsAsync() => _onFramework(() =>
    {
        if (_wizard.Step == 0) _wizard.ChooseMode(_config.ActiveInstanceType);
    });

    /// <summary>The detail window through its list window's first row (the list stays open; it is no other window here).</summary>
    private async Task<string?> OpenGameVoiceDetailAsync(CancellationToken ct)
    {
        const string list = OwnedWindowIds.GameVoiceCharacters;
        const string detail = OwnedWindowIds.GameVoiceCharacterDetail;
        if (await _ui.StateAsync(list).ConfigureAwait(false) is not { IsOpen: true }
            && await _ui.OpenAsync(list, ct).ConfigureAwait(false) is { } listError)
            return listError;
        if (await _ui.StepAsync(list, OpenFirstGameVoiceDetailStep, ct).ConfigureAwait(false) is { } stepError)
            return $"{OpenFirstGameVoiceDetailStep}: {stepError}";
        return await SettledStateAsync(detail, s => s.IsOpen).ConfigureAwait(false) is { IsOpen: true }
            ? null
            : $"{OpenFirstGameVoiceDetailStep} did not open {detail}";
    }

    private async Task<SelfTestResult> DropDownCloseAsync(E2eContext ctx, CancellationToken ct)
    {
        var failures = new List<string>();
        var details = new List<string>();
        foreach (var window in DropDownWindows())
        {
            details.Add(await DropDownWindowAsync(window, failures, ct).ConfigureAwait(false));
            await CloseAllAsync(ct).ConfigureAwait(false);
        }
        details.Add(await TalkDropDownAsync(failures, ct).ConfigureAwait(false));
        var detail = string.Join("; ", details);
        return failures.Count == 0
            ? SelfTestResult.Pass(detail + ".")
            : SelfTestResult.Fail($"{string.Join("; ", failures)} ({detail}).");
    }

    /// <summary>Completeness, minimum, then every case in 3 rounds; returns the window's detail line.</summary>
    private async Task<string> DropDownWindowAsync(DropDownWindow window, List<string> failures, CancellationToken ct)
    {
        var id = window.Id;
        if (await window.Open(ct).ConfigureAwait(false) is { } openError)
        {
            failures.Add($"{id}: could not open ({openError})");
            return $"{id}: not checked";
        }
        var declared = await _ui.DropDownCasesAsync(id).ConfigureAwait(false);
        var read = await _ui.DropDownsAsync(id).ConfigureAwait(false);
        if (declared.Error != null || read.State == null)
        {
            failures.Add($"{id}: {declared.Error ?? read.Error}");
            return $"{id}: not checked";
        }
        failures.AddRange(DeclarationProblems(id, read.State.Registered, declared.Cases, declared.Skips, window.Minimum));

        var switches = 0;
        foreach (var dropDown in declared.Cases)
            for (var round = 1; round <= DropDownCloseRounds; round++)
                switches += await DropDownRoundAsync(window, dropDown, round, failures, ct).ConfigureAwait(false);

        var skips = declared.Skips.Count == 0 ? "" : $", skipped {string.Join(", ", declared.Skips.Select(s => $"{s.Name} ({s.Reason})"))}";
        return $"{id}: {declared.Cases.Count} cases checked ({string.Join(", ", declared.Cases.Select(c => c.Name))}), "
               + $"{switches} switches run, {DropDownCloseRounds} rounds{skips}";
    }

    /// <summary>A registered dropdown without case or skip, and a minimum dropdown that is not a checked case.</summary>
    internal static IEnumerable<string> DeclarationProblems(string window, IReadOnlyList<string> registered,
        IReadOnlyList<OwnedWindowDropDownCase> cases, IReadOnlyList<OwnedWindowDropDownSkip> skips, IReadOnlyList<string> minimum)
    {
        var declared = cases.Select(c => c.Name).Concat(skips.Select(s => s.Name)).ToHashSet(StringComparer.Ordinal);
        var undeclared = registered.Where(r => !declared.Contains(r)).ToList();
        if (undeclared.Count > 0) yield return $"{window}: registered without case or skip: {string.Join(", ", undeclared)}";
        var checkedNames = cases.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var missing = minimum.Where(m => !checkedNames.Contains(m)).ToList();
        if (missing.Count == 0) yield break;
        string Why(string name) => skips.FirstOrDefault(s => s.Name == name) is { } skip ? $"{name} (skipped: {skip.Reason})" : name;
        yield return $"{window}: checks {checkedNames.Count(minimum.Contains)} of its {minimum.Count} minimum dropdowns, not {string.Join(", ", missing.Select(Why))}";
    }

    /// <summary>One round of one case: each switch, then the SafeClose path and the game close callback; the switches run.</summary>
    private async Task<int> DropDownRoundAsync(DropDownWindow window, OwnedWindowDropDownCase dropDown, int round, List<string> failures,
        CancellationToken ct)
    {
        var id = window.Id;
        var name = dropDown.Name;
        var switchesRun = 0;
        foreach (var switchId in dropDown.Switches)
        {
            var where = $"{id} round {round} switch {switchId}";
            if (await OpenedCaseAsync(window, name, where, failures, ct).ConfigureAwait(false) is not { } baseline) continue;
            if (await _ui.StepAsync(id, DropDownSteps.Switch(name, switchId), ct).ConfigureAwait(false) is { } switchError)
            {
                failures.Add($"{where}: switch refused ({switchError})");
                await _ui.StepAsync(id, DropDownSteps.Close(name), ct).ConfigureAwait(false);
                continue;
            }
            switchesRun++;
            // Applied in the window's next update, after the list loads: wait for the dropdown to be gone, bounded.
            var after = switchId == DropDownSwitchIds.OpenOtherCharacter
                ? await SettledAsync<E2eDropDownRead>(async () => await _ui.DropDownsAsync(id).ConfigureAwait(false),
                    r => r.State is { Open.Count: 0 }).ConfigureAwait(false)
                : await _ui.DropDownsAsync(id).ConfigureAwait(false);
            if (after?.State is not { } state)
            {
                failures.Add($"{where}: {after?.Error}");
                continue;
            }
            failures.AddRange(DropDownStateProblems(name, state, baseline, closed: false).Select(p => $"{where}: {p}"));
            if (state.Open.Count > 0) await _ui.StepAsync(id, DropDownSteps.Close(name), ct).ConfigureAwait(false);
        }

        foreach (var kind in ClosePaths)
        {
            var where = $"{id} round {round} {(kind == OwnedWindowProbeKind.Close ? "SafeClose" : "close callback")}";
            if (await OpenedCaseAsync(window, name, where, failures, ct).ConfigureAwait(false) is not { } baseline) continue;
            var closed = await _ui.CloseReadingDropDownsAsync(id, kind).ConfigureAwait(false);
            if (closed.State is not { } state) failures.Add($"{where}: {closed.Error}");
            else
            {
                if (state.AddonVisible) failures.Add($"{where}: window not closed");
                failures.AddRange(DropDownStateProblems(name, state, baseline, closed: true).Select(p => $"{where}: {p}"));
            }
            if (await _ui.WaitForAsync(id, w => !w.Alive, _absentWait, ct).ConfigureAwait(false) == null)
            {
                failures.Add($"{where}: {id} still alive {_absentWait.TotalSeconds:0} s after the close");
                await _ui.CloseAsync(id, ct).ConfigureAwait(false);
            }
            if (await OtherWindowAsync(window.Other, ct).ConfigureAwait(false) is { } otherError) failures.Add($"{where}: {otherError}");
        }
        return switchesRun;
    }

    /// <summary>
    /// The window open (reopened when a close or a switch left it closed), its focus slot baseline, then the case opened
    /// and shown. The baseline, or null after a failure (already collected).
    /// </summary>
    private async Task<int?> OpenedCaseAsync(DropDownWindow window, string name, string where, List<string> failures, CancellationToken ct)
    {
        var id = window.Id;
        if (await _ui.StateAsync(id).ConfigureAwait(false) is not { IsOpen: true }
            && await window.Open(ct).ConfigureAwait(false) is { } openError)
        {
            failures.Add($"{where}: could not open {id} ({openError})");
            return null;
        }
        var before = await _ui.DropDownsAsync(id).ConfigureAwait(false);
        if (before.State is not { } baseline)
        {
            failures.Add($"{where}: {before.Error}");
            return null;
        }
        if (window.BeforeOpenStep != null) await window.BeforeOpenStep().ConfigureAwait(false);
        if (await _ui.StepAsync(id, DropDownSteps.Open(name), ct).ConfigureAwait(false) is { } stepError)
        {
            failures.Add($"{where}: could not open {name} ({stepError})");
            return null;
        }
        var opened = await _ui.DropDownsAsync(id).ConfigureAwait(false);
        if (opened.State is not { } state)
        {
            failures.Add($"{where}: {opened.Error}");
            return null;
        }
        if (!state.Open.Contains(name))
        {
            failures.Add($"{where}: could not open {name}");
            return null;
        }
        if (!state.OpenHidden.Contains(name)) return baseline.FocusSlotsUsed;
        failures.Add($"{where}: {name} opened hidden");
        await _ui.StepAsync(id, DropDownSteps.Close(name), ct).ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// What is left of an open dropdown after a switch or a close: open entries, focus slots above or below the baseline
    /// (after a close no addon = -1 is fine: nothing is left), focus collision nodes that still catch clicks.
    /// </summary>
    internal static IEnumerable<string> DropDownStateProblems(string name, OwnedWindowDropDowns state, int baseline, bool closed)
    {
        if (state.Open.Count > 0) yield return $"{string.Join(", ", state.Open)} still open";
        if (state.FocusSlotsUsed != baseline && !(closed && state.FocusSlotsUsed < 0))
            yield return $"{state.FocusSlotsUsed} focus slots used, {baseline} before opening {name}";
        if (state.CollisionShown > 0) yield return $"{state.CollisionShown} focus collision node(s) still catching clicks";
    }

    /// <summary>The other own window opened, read and closed again; null when that worked.</summary>
    private async Task<string?> OtherWindowAsync(string other, CancellationToken ct)
    {
        if (await _ui.OpenAsync(other, ct).ConfigureAwait(false) is { } openError) return $"other window: {openError}";
        var state = await _ui.StateAsync(other).ConfigureAwait(false);
        if (state is not { IsOpen: true }) return $"other window {other} not open after opening it";
        Seen(state);
        return await _ui.CloseAsync(other, ct).ConfigureAwait(false) is { } closeError ? $"other window: {closeError}" : null;
    }

    /// <summary>
    /// The Talk toolbar's <c>talk-voice</c>, only while the game shows a Talk addon: opened, then the stage waits (never
    /// advancing it) for Talk to hide; nothing may stay open and the focus slots must be back at the baseline.
    /// </summary>
    private async Task<string> TalkDropDownAsync(List<string> failures, CancellationToken ct)
    {
        const string talk = OwnedWindowIds.Talk;
        const string name = DropDownNames.TalkVoice;
        var before = await _ui.DropDownsAsync(talk).ConfigureAwait(false);
        if (before.State is not { AddonVisible: true } baseline) return TalkNoAddon;
        var declared = await _ui.DropDownCasesAsync(talk).ConfigureAwait(false);
        if (declared.Error != null)
        {
            failures.Add($"talk: {declared.Error}");
            return "talk: not checked";
        }
        failures.AddRange(DeclarationProblems(talk, baseline.Registered, declared.Cases, declared.Skips, []));
        if (declared.Cases.All(c => c.Name != name))
        {
            var reason = declared.Skips.FirstOrDefault(s => s.Name == name)?.Reason ?? "no case declared";
            return $"talk: not checkable ({name}: {reason})";
        }
        if (await _ui.StepAsync(talk, DropDownSteps.Open(name), ct).ConfigureAwait(false) is { } stepError)
        {
            failures.Add($"talk: could not open {name} ({stepError})");
            return "talk: not checked";
        }
        var opened = await _ui.DropDownsAsync(talk).ConfigureAwait(false);
        if (opened.State is not { } openState || !openState.Open.Contains(name) || openState.OpenHidden.Contains(name))
        {
            failures.Add(opened.State is { } s && s.OpenHidden.Contains(name) ? $"talk: {name} opened hidden" : $"talk: could not open {name}");
            await _ui.StepAsync(talk, DropDownSteps.Close(name), ct).ConfigureAwait(false);
            return "talk: not checked";
        }

        var deadline = _time.GetUtcNow() + TalkHideWait;
        OwnedWindowDropDowns hidden;
        while (true)
        {
            var read = await _ui.DropDownsAsync(talk).ConfigureAwait(false);
            if (read.State is { AddonVisible: false } state) { hidden = state; break; }
            if (_time.GetUtcNow() >= deadline)
            {
                await _ui.StepAsync(talk, DropDownSteps.Close(name), ct).ConfigureAwait(false);
                return $"talk: not checkable: Talk did not hide within {TalkHideWait.TotalSeconds:0} s";
            }
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
        var problems = DropDownStateProblems(name, hidden, baseline.FocusSlotsUsed, closed: true).ToList();
        failures.AddRange(problems.Select(p => $"talk: after Talk hid: {p}"));
        return problems.Count == 0
            ? $"talk: {name} open while Talk hid, nothing left open, focus slots back to {baseline.FocusSlotsUsed}"
            : "talk: checked";
    }
}
