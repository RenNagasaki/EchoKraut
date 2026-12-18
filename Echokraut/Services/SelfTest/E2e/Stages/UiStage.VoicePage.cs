using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Windows.E2eUi;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>voice-page</c> (plan 2026-12-13-ui-voices-page, T3): the Voices tab's voice page. Header and position of the
/// first enabled voice, previous/next wrapping from the list's first row, a "use as random" write read back from the
/// voice list (DB) and from the reopened page, the narrator mark in header and list row, the sample buttons' enabled
/// state (never clicked), Back keeping the list's first visible row and the voice sources page with its Back. Every
/// change is put back in <c>finally</c>; the originals sit in run marks first, so a restarted stage restores them.
/// </summary>
public sealed partial class UiStage
{
    public const string VoicePageKeyMark = "ui-voice-page-key";
    public const string VoicePageRandomMark = "ui-voice-page-random";
    public const string VoicePageNarratorMark = "ui-voice-page-narrator";

    internal const int VoicePageMinVoices = 2;

    private static string OnOff(bool on) => on ? "on" : "off";

    private static string BoolArg(bool on) => on ? "true" : "false";

    /// <summary>The list oracle in the list's order (name, default comparer: the window sorts the same way in this process).</summary>
    private async Task<List<EchokrautVoice>> SortedVoicesAsync() =>
        (await OnFrameworkAsync(_voices).ConfigureAwait(false)).OrderBy(v => v.VoiceName).ToList();

    private string VoiceLabel(EchokrautVoice voice, IReadOnlyList<EchokrautVoice> voices) =>
        VoiceListView.Label(voice, NarratorVoicePolicy.Resolve(voices.ToList(), _config.NarratorVoice)?.BackendVoice ?? "", Loc.S("Narrator"));

    /// <summary>The main window's control <paramref name="name"/> once <paramref name="done"/> holds; the last read otherwise.</summary>
    private Task<OwnedWindowControl?> ConfigControlAsync(string name, Func<OwnedWindowControl, bool> done) =>
        SettledAsync(async () => (await _ui.ControlsAsync(OwnedWindowIds.Config).ConfigureAwait(false)).FirstOrDefault(c => c.Name == name), done);

    private async Task<SelfTestResult> VoicePageAsync(E2eContext ctx, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var problems = new List<string>();
        var done = new List<string>();
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        try
        {
            if (ctx.State.Marks.ContainsKey(VoicePageKeyMark)
                && await RestoreVoicePageAsync(ctx).ConfigureAwait(false) is { } restartRestore)
                problems.Add("after the restart " + restartRestore);
            if (!_config.HasLiveGeneration) return SelfTestResult.Skip("No live generation: the main window has no Voices tab.");
            if (await _ui.StepAsync(config, VoicesTab, ct).ConfigureAwait(false) is { } tabError) return SelfTestResult.Fail($"{VoicesTab}: {tabError}");
            var list = await WithVoicesListAsync(config,
                () => ListAsync(config, VoicesList, c => c.Max >= VoicePageMinVoices), ct).ConfigureAwait(false);
            if (list is not { Max: >= VoicePageMinVoices })
                return SelfTestResult.Skip($"The Voices list shows {list?.Max.ToString(CultureInfo.InvariantCulture) ?? "no"} voices, the voice page needs at least {VoicePageMinVoices}.");
            var voices = await SortedVoicesAsync().ConfigureAwait(false);
            if (voices.FirstOrDefault(v => v.IsEnabled) is not { } voice) return SelfTestResult.Fail("no enabled voice in the voice list.");

            if (await VoicePageShowsAsync(voice, voices, problems, ct).ConfigureAwait(false) is { } shown) done.Add(shown);
            if (await VoiceWrapAsync(voices, problems, ct).ConfigureAwait(false) is { } wrap) done.Add(wrap);

            ctx.State.Marks[VoicePageKeyMark] = voice.BackendVoice;
            ctx.State.Marks[VoicePageRandomMark] = BoolArg(voice.UseAsRandom);
            ctx.State.Marks[VoicePageNarratorMark] = _config.NarratorVoice ?? "";
            ctx.Save();
            try
            {
                if (await RandomStoredAsync(voice, problems, ct).ConfigureAwait(false) is { } random) done.Add(random);
                if (await NarratorMarkAsync(voice, problems, ct).ConfigureAwait(false) is { } narrator) done.Add(narrator);
            }
            finally
            {
                if (await RestoreVoicePageAsync(ctx).ConfigureAwait(false) is { } restore) problems.Add(restore);
                else done.Add("put back");
            }

            if (await SampleButtonsAsync(ctx, voice, problems, ct).ConfigureAwait(false) is { } samples) done.Add(samples);
            if (await VoiceBackKeepsRowAsync(problems, ct).ConfigureAwait(false) is { } back) done.Add(back);
            if (await VoiceSourcesPageAsync(problems, ct).ConfigureAwait(false) is { } sources) done.Add(sources);
        }
        finally
        {
            await _ui.CloseAsync(config, CancellationToken.None).ConfigureAwait(false);
        }
        return problems.Count == 0
            ? SelfTestResult.Pass($"{string.Join("; ", done)}.")
            : SelfTestResult.Fail($"{string.Join("; ", problems)} ({string.Join("; ", done)}).");
    }

    /// <summary>Opens the voice's page through the stage action; the header and the position are waited for.</summary>
    private async Task<(OwnedWindowControl? Header, OwnedWindowControl? Position, string? Error)> OpenVoicePageAsync(
        EchokrautVoice voice, string header, string position, CancellationToken ct)
    {
        var open = OwnedWindowActions.VoicePageOpen(voice.BackendVoice);
        if (await _ui.StepAsync(OwnedWindowIds.Config, open, ct).ConfigureAwait(false) is { } error) return (null, null, $"{open}: {error}");
        var (h, p) = await PageHeaderAsync(header, position).ConfigureAwait(false);
        return (h, p, null);
    }

    private async Task<(OwnedWindowControl? Header, OwnedWindowControl? Position)> PageHeaderAsync(string header, string position)
    {
        var h = await ConfigControlAsync(NativeConfigWindow.VoicePageHeaderControl, c => c.Selected == header).ConfigureAwait(false);
        var p = await ConfigControlAsync(NativeConfigWindow.VoicePagePositionControl, c => c.Selected == position).ConfigureAwait(false);
        return (h, p);
    }

    /// <summary>Step 2: the first enabled voice's page shows its list label and its position "i / N".</summary>
    private async Task<string?> VoicePageShowsAsync(EchokrautVoice voice, List<EchokrautVoice> voices, List<string> problems, CancellationToken ct)
    {
        var label = VoiceLabel(voice, voices);
        var position = PositionText(voices.IndexOf(voice) + 1, voices.Count);
        var (header, shown, error) = await OpenVoicePageAsync(voice, label, position, ct).ConfigureAwait(false);
        if (error != null) { problems.Add(error); return null; }
        if (header?.Selected != label) { problems.Add($"{voice.BackendVoice}'s page header shows '{header?.Selected}' instead of '{label}'"); return null; }
        if (shown?.Selected != position) { problems.Add($"{label}'s page shows the position '{shown?.Selected}' instead of '{position}'"); return null; }
        return $"'{label}' at {position}";
    }

    /// <summary>Step 3: the list's first row; previous = the last row ("N / N"), next = the first again ("1 / N").</summary>
    private async Task<string?> VoiceWrapAsync(List<EchokrautVoice> voices, List<string> problems, CancellationToken ct)
    {
        var (first, last) = (voices[0], voices[^1]);
        var count = voices.Count;
        var (_, _, error) = await OpenVoicePageAsync(first, VoiceLabel(first, voices), PositionText(1, count), ct).ConfigureAwait(false);
        if (error != null) { problems.Add(error); return null; }
        (string Step, EchokrautVoice Voice, int Position, string Where)[] moves =
        [
            (NativeConfigWindow.VoicePreviousStep, last, count, "previous on the first voice"),
            (NativeConfigWindow.VoiceNextStep, first, 1, "next on the last voice"),
        ];
        foreach (var (step, voice, position, where) in moves)
        {
            if (await _ui.StepAsync(OwnedWindowIds.Config, step, ct).ConfigureAwait(false) is { } stepError) { problems.Add($"{step}: {stepError}"); return null; }
            var label = VoiceLabel(voice, voices);
            var text = PositionText(position, count);
            var (header, shown) = await PageHeaderAsync(label, text).ConfigureAwait(false);
            if (header?.Selected != label) { problems.Add($"{where} shows '{header?.Selected}' instead of '{label}'"); return null; }
            if (shown?.Selected != text) { problems.Add($"{where} shows '{label}' at '{shown?.Selected}' instead of '{text}'"); return null; }
        }
        return $"previous on the first voice -> {last.VoiceName} ({PositionText(count, count)}), next -> {first.VoiceName} ({PositionText(1, count)})";
    }

    /// <summary>Step 5: "use as random" flipped through the page's handler, stored in the voice list and shown by the reopened page.</summary>
    private async Task<string?> RandomStoredAsync(EchokrautVoice voice, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var key = voice.BackendVoice;
        var target = !voice.UseAsRandom;
        var set = OwnedWindowActions.VoicePageSet("random", BoolArg(target));
        if (await _ui.StepAsync(config, OwnedWindowActions.VoicePageOpen(key), ct).ConfigureAwait(false) is { } openError)
        {
            problems.Add($"{OwnedWindowActions.VoicePageOpen(key)}: {openError}");
            return null;
        }
        if (await _ui.StepAsync(config, set, ct).ConfigureAwait(false) is { } setError) { problems.Add($"{set}: {setError}"); return null; }
        var stored = (await OnFrameworkAsync(_voices).ConfigureAwait(false))
            .FirstOrDefault(v => string.Equals(v.BackendVoice, key, StringComparison.OrdinalIgnoreCase))?.UseAsRandom;
        if (stored != target)
        {
            problems.Add($"{set}: the voice list (DB) holds use as random {stored?.ToString() ?? "no voice"} instead of {target}");
            return null;
        }
        foreach (var step in new[] { NativeConfigWindow.VoiceBackStep, OwnedWindowActions.VoicePageOpen(key) })
            if (await _ui.StepAsync(config, step, ct).ConfigureAwait(false) is { } error) { problems.Add($"{step}: {error}"); return null; }
        var shown = await ConfigControlAsync(NativeConfigWindow.VoicePageRandomControl, c => c.Selected == OnOff(target)).ConfigureAwait(false);
        if (shown?.Selected != OnOff(target))
        {
            problems.Add($"the reopened page of {key} shows use as random '{shown?.Selected}' instead of '{OnOff(target)}'");
            return null;
        }
        return $"use as random {OnOff(target)} stored and shown after reopening";
    }

    /// <summary>Step 6: ticked as narrator, the page header and the voice's list row carry the narrator mark.</summary>
    private async Task<string?> NarratorMarkAsync(EchokrautVoice voice, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var key = voice.BackendVoice;
        var label = VoiceListView.Label(voice, key, Loc.S("Narrator"));
        var set = OwnedWindowActions.VoicePageSet("narrator", BoolArg(true));
        foreach (var step in new[] { OwnedWindowActions.VoicePageOpen(key), set })
            if (await _ui.StepAsync(config, step, ct).ConfigureAwait(false) is { } error) { problems.Add($"{step}: {error}"); return null; }
        var header = await ConfigControlAsync(NativeConfigWindow.VoicePageHeaderControl, c => c.Selected == label).ConfigureAwait(false);
        if (header?.Selected != label) { problems.Add($"{set}: the page header shows '{header?.Selected}' instead of '{label}'"); return null; }

        var search = E2eSweepSteps.TypeStep(NativeConfigWindow.VoiceSearchControl, voice.VoiceName);
        foreach (var step in new[] { NativeConfigWindow.VoiceBackStep, search })
            if (await _ui.StepAsync(config, step, ct).ConfigureAwait(false) is { } error) { problems.Add($"{step}: {error}"); return null; }
        var row = await SettledStateAsync(config, s => s.Texts.Any(t => t.Text == label)).ConfigureAwait(false);
        await _ui.StepAsync(config, E2eSweepSteps.TypeStep(NativeConfigWindow.VoiceSearchControl, ""), ct).ConfigureAwait(false);
        if (row?.Texts.Any(t => t.Text == label) != true) { problems.Add($"{set}: the voice list row does not show '{label}'"); return null; }
        return $"narrator mark in the header and the list row ('{label}')";
    }

    /// <summary>
    /// Puts "use as random" and the narrator pick back from the run marks, through the page's own handlers: original ""
    /// = narrator unticked on that voice, another key = that voice's page ticked. Null when both are back (marks removed).
    /// </summary>
    private async Task<string?> RestoreVoicePageAsync(E2eContext ctx)
    {
        const string config = OwnedWindowIds.Config;
        var marks = ctx.State.Marks;
        if (!marks.TryGetValue(VoicePageKeyMark, out var key)) return null;
        var random = marks.TryGetValue(VoicePageRandomMark, out var raw) && bool.TryParse(raw, out var r) ? r : (bool?)null;
        var narrator = marks.GetValueOrDefault(VoicePageNarratorMark) ?? "";
        var failed = new List<string>();
        async Task Run(string step)
        {
            if (await _ui.StepAsync(config, step, CancellationToken.None).ConfigureAwait(false) is { } error) failed.Add($"{step}: {error}");
        }

        await Run(OwnedWindowActions.VoicePageOpen(key));
        if (random is { } original) await Run(OwnedWindowActions.VoicePageSet("random", BoolArg(original)));
        if (narrator.Length == 0) await Run(OwnedWindowActions.VoicePageSet("narrator", BoolArg(false)));
        else
        {
            if (!string.Equals(narrator, key, StringComparison.OrdinalIgnoreCase)) await Run(OwnedWindowActions.VoicePageOpen(narrator));
            await Run(OwnedWindowActions.VoicePageSet("narrator", BoolArg(true)));
        }

        var stored = (await OnFrameworkAsync(_voices).ConfigureAwait(false))
            .FirstOrDefault(v => string.Equals(v.BackendVoice, key, StringComparison.OrdinalIgnoreCase));
        if (random != null && stored?.UseAsRandom != random)
            failed.Add($"{key} keeps use as random {stored?.UseAsRandom.ToString() ?? "(voice gone)"} instead of {random}");
        if (!string.Equals(_config.NarratorVoice ?? "", narrator, StringComparison.OrdinalIgnoreCase))
            failed.Add($"the narrator voice is '{_config.NarratorVoice}' instead of '{narrator}'");
        if (failed.Count > 0) return "not put back: " + string.Join("; ", failed);
        marks.Remove(VoicePageKeyMark);
        marks.Remove(VoicePageRandomMark);
        marks.Remove(VoicePageNarratorMark);
        ctx.Save();
        return null;
    }

    /// <summary>
    /// Step 7: the voice page's sample button is enabled exactly with live generation, the seeded character's one with
    /// live generation and a voice assigned. Both only read, never clicked.
    /// </summary>
    private async Task<string?> SampleButtonsAsync(E2eContext ctx, EchokrautVoice voice, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var liveGen = _config.HasLiveGeneration;
        if (await _ui.StepAsync(config, OwnedWindowActions.VoicePageOpen(voice.BackendVoice), ct).ConfigureAwait(false) is { } openError)
        {
            problems.Add($"{OwnedWindowActions.VoicePageOpen(voice.BackendVoice)}: {openError}");
            return null;
        }
        var expected = liveGen ? 1 : 0;
        var voiceSample = await ConfigControlAsync(NativeConfigWindow.VoiceSampleControl, c => c.Value == expected).ConfigureAwait(false);
        if (voiceSample == null) { problems.Add($"the voice page offers no {NativeConfigWindow.VoiceSampleControl}"); return null; }
        if (voiceSample.Value != expected)
        {
            problems.Add($"the voice page's sample button is {(voiceSample.Value == 1 ? "enabled" : "disabled")} with live generation {liveGen}");
            return null;
        }
        var result = $"voice sample {(liveGen ? "enabled" : "disabled")}";

        if (_seed == null || _voiceKey() is not { Length: > 0 } seedVoice) return result + ", character sample not checked (no list seed)";
        await EnsureSeededAsync(ctx, seedVoice).ConfigureAwait(false);
        var name = E2eListSeed.CharacterName(1);
        if (await _ui.StepAsync(config, OwnedWindowActions.EditCharacter(name), ct).ConfigureAwait(false) is { } editError)
        {
            problems.Add($"{OwnedWindowActions.EditCharacter(name)}: {editError}");
            return null;
        }
        var assigned = await ConfigControlAsync(NativeConfigWindow.CharacterVoiceControl, c => c.Selected != null).ConfigureAwait(false);
        if (assigned?.Selected == null) { problems.Add($"{name}'s page shows no voice field"); return null; }
        var hasVoice = assigned.Selected.Length > 0 && assigned.Selected != Loc.S(CharacterPageView.NoneVoiceLabel);
        var characterExpected = liveGen && hasVoice ? 1 : 0;
        var characterSample = await ConfigControlAsync(NativeConfigWindow.CharacterSampleControl, c => c.Value == characterExpected).ConfigureAwait(false);
        await _ui.StepAsync(config, NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false);
        if (characterSample == null) { problems.Add($"{name}'s page offers no {NativeConfigWindow.CharacterSampleControl}"); return null; }
        if (characterSample.Value != characterExpected)
        {
            problems.Add($"{name}'s sample button is {(characterSample.Value == 1 ? "enabled" : "disabled")} with live generation {liveGen} and voice '{assigned.Selected}'");
            return null;
        }
        return $"{result}, {name}'s sample {(characterExpected == 1 ? "enabled" : "disabled")} (voice '{assigned.Selected}')";
    }

    /// <summary>Step 8: list at its end, the first listed voice's page, Back: the list shows the same first visible row again.</summary>
    private async Task<string?> VoiceBackKeepsRowAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        static bool AtEnd(OwnedWindowControl c) => c.Max > 0 && c.Min == Math.Max(0, c.Max - c.Value);
        if (await _ui.StepAsync(config, E2eSweepSteps.ListEndStep(VoicesList), ct).ConfigureAwait(false) is { } endError)
        {
            problems.Add($"{VoicesList} end: {endError}");
            return null;
        }
        var end = await ListAsync(config, VoicesList, AtEnd).ConfigureAwait(false);
        if (end == null || !AtEnd(end)) { problems.Add("the Voices list does not scroll to its end"); return null; }
        foreach (var step in new[] { NativeConfigWindow.VoicePageStep, NativeConfigWindow.VoiceBackStep })
            if (await _ui.StepAsync(config, step, ct).ConfigureAwait(false) is { } error) { problems.Add($"{step}: {error}"); return null; }
        var back = await ListAsync(config, VoicesList, c => c.Min == end.Min).ConfigureAwait(false);
        await _ui.StepAsync(config, E2eSweepSteps.ListStartStep(VoicesList), ct).ConfigureAwait(false);
        if (back?.Min != end.Min)
        {
            problems.Add($"Back shows the voice list from row {back?.Min.ToString(CultureInfo.InvariantCulture) ?? "?"} instead of row {end.Min.ToString(CultureInfo.InvariantCulture)}");
            return null;
        }
        return $"Back keeps row {end.Min.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Step 9: the voice sources page shows both section titles; its Back shows the list again.</summary>
    private async Task<string?> VoiceSourcesPageAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        string[] titles = [Loc.S(VoicePackTitle), Loc.S(GameVoiceTitle)];
        var listHeader = Loc.S("Voice Name");
        if (await _ui.StepAsync(config, NativeConfigWindow.VoiceSourcesStep, ct).ConfigureAwait(false) is { } error)
        {
            problems.Add($"{NativeConfigWindow.VoiceSourcesStep}: {error}");
            return null;
        }
        var sources = await SettledStateAsync(config, s => titles.All(s.Shows)).ConfigureAwait(false);
        if (sources == null || !titles.All(sources.Shows))
        {
            problems.Add($"the voice sources page does not show '{string.Join("' and '", titles.Where(t => sources?.Shows(t) != true))}'");
            return null;
        }
        if (await _ui.StepAsync(config, NativeConfigWindow.VoiceSourcesBackStep, ct).ConfigureAwait(false) is { } backError)
        {
            problems.Add($"{NativeConfigWindow.VoiceSourcesBackStep}: {backError}");
            return null;
        }
        static bool ListShown(OwnedWindowState s, string header, string[] titles) => s.Shows(header) && !titles.Any(s.Shows);
        var list = await SettledStateAsync(config, s => ListShown(s, listHeader, titles)).ConfigureAwait(false);
        if (list == null || !ListShown(list, listHeader, titles))
        {
            problems.Add($"{NativeConfigWindow.VoiceSourcesBackStep} does not show the voice list ('{listHeader}' header)");
            return null;
        }
        return "voice sources shows both titles, Back shows the list";
    }
}
