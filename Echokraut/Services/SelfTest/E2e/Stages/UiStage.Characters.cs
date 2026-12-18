using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Helper.Functional;
using Echokraut.Windows.E2eUi;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// The main window's Characters tab (plan 2026-12-12-ui-characters-page, scope 7): the ids the parts drive and part
/// <c>characters</c> on the list seed: Back keeps the list's first visible row, previous on the first row wraps to the
/// last and next on the last to the first (header and position), collapsing the first clip group changes the page's
/// rows, and the Talk toolbar route opens a mapped speaker's page or, for an unknown speaker, the list searching for it.
/// </summary>
public sealed partial class UiStage
{
    internal const string CharactersTab = NativeConfigWindow.CharactersTabStep;
    internal const string CharactersList = NativeConfigWindow.CharactersListName;
    internal const string ClipsList = NativeConfigWindow.CharacterClipsListName;
    internal const string CharactersSearch = NativeConfigWindow.CharactersSearchControl;
    internal const string CharactersShow = NativeConfigWindow.CharactersShowControl;
    internal const string CharactersQuests = NativeConfigWindow.CharactersQuestsControl;
    internal const string CharacterPageStep = NativeConfigWindow.CharacterPageStep;

    /// <summary>A speaker no character carries: the toolbar route must open the list searching for it.</summary>
    internal const string UnknownSpeaker = "zzEkE2E unknown speaker";

    /// <summary>The page's dropdowns: their open steps show the page first and refuse without a listed character.</summary>
    internal static readonly string[] CharacterPageDropDowns = [DropDownNames.PageVoice, DropDownNames.PageRace, DropDownNames.PageGender];

    /// <summary>The page's steps: skipped by the sweep while the list has no row.</summary>
    internal static readonly string[] CharacterPageSteps =
    [
        CharacterPageStep, NativeConfigWindow.CharacterBackStep, NativeConfigWindow.CharacterPreviousStep,
        NativeConfigWindow.CharacterNextStep, NativeConfigWindow.CharacterToggleFirstGroupStep, NativeConfigWindow.CharacterAdvancedStep,
        E2eSweepSteps.ListEndStep(ClipsList), E2eSweepSteps.ListStartStep(ClipsList), NativeConfigWindow.CharacterClipsOpenFirstStep,
        .. CharacterPageDropDowns.SelectMany(d => new[] { DropDownSteps.Open(d), DropDownSteps.Close(d) }),
    ];

    /// <summary>The page steps that need a clip row: skipped by the sweep when the first character has no clip.</summary>
    internal static readonly string[] CharacterClipSteps =
        [NativeConfigWindow.CharacterToggleFirstGroupStep, NativeConfigWindow.CharacterClipsOpenFirstStep];

    /// <summary>
    /// Page steps that refuse until the page's clip groups are loaded (off the frame thread, after the page opens): the
    /// sweep repeats them while they refuse.
    /// </summary>
    internal static readonly string[] CharacterRetriedSteps =
    [
        CharacterPageStep, NativeConfigWindow.CharacterToggleFirstGroupStep, NativeConfigWindow.CharacterClipsOpenFirstStep,
        .. CharacterPageDropDowns.Select(DropDownSteps.Open),
    ];

    /// <summary>View toggles the sweep runs twice, so the view is back for the next step (a collapsed group has no clip row).</summary>
    internal static readonly string[] CharacterToggleSteps =
        [NativeConfigWindow.CharacterToggleFirstGroupStep, NativeConfigWindow.CharacterAdvancedStep];

    /// <summary>Rows of the seeded NPC's page: its clips plus the one quest-type header (the seed gives it one type).</summary>
    internal static int SeededPageRows => E2eListSeed.DetailClips + 1;

    /// <summary>The page header of <paramref name="name"/> ("Name - race - gender - NPC").</summary>
    internal static bool ShowsPageOf(OwnedWindowState? state, string name) =>
        state != null && state.Texts.Any(t => t.Text.StartsWith(name + " - ", StringComparison.Ordinal));

    /// <summary>The page's position text for the one-based <paramref name="position"/>, e.g. "1 / 121".</summary>
    internal static string PositionText(int position, int count) => WrapNavigation.PositionText(position - 1, count);

    /// <summary>Runs <paramref name="step"/> again while the window refuses it (it waits for data loaded off the frame thread).</summary>
    private async Task<string?> RetriedStepAsync(string window, string step, CancellationToken ct)
    {
        var result = await SettledAsync(async () => await _ui.StepAsync(window, step, ct).ConfigureAwait(false) ?? "",
            error => error.Length == 0).ConfigureAwait(false);
        return string.IsNullOrEmpty(result) ? null : result;
    }

    /// <summary>The main window's state once it shows the page of <paramref name="name"/>; the last read otherwise.</summary>
    private Task<OwnedWindowState?> PageOfAsync(string name) => SettledStateAsync(OwnedWindowIds.Config, s => ShowsPageOf(s, name));

    /// <summary>
    /// Characters tab, wait for the list's rows, then the first row's page. No problem and no <c>NoRow</c> = shown;
    /// <c>NoRow</c> = the list stayed empty (the caller notes a skip).
    /// </summary>
    private async Task<(string? Problem, bool NoRow)> FirstCharacterPageAsync(CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.StepAsync(config, CharactersTab, ct).ConfigureAwait(false) is { } tabError) return ($"{CharactersTab}: {tabError}", false);
        if (await ListAsync(config, CharactersList).ConfigureAwait(false) is not { Max: > 0 }) return (null, true);
        return await _ui.StepAsync(config, CharacterPageStep, ct).ConfigureAwait(false) is { } pageError
            ? ($"{CharacterPageStep}: {pageError}", false)
            : (null, false);
    }

    /// <summary>
    /// Before the main window's sweep: which page steps cannot run. All of them while the list has no row, the clip
    /// steps when the first character has no clip; the page is left with Back.
    /// </summary>
    private async Task<IReadOnlySet<string>> CharacterSweepSkipsAsync(List<string> notes, List<string> problems, CancellationToken ct)
    {
        var (problem, noRow) = await FirstCharacterPageAsync(ct).ConfigureAwait(false);
        if (problem != null)
        {
            problems.Add(problem);
            return CharacterPageSteps.ToHashSet(StringComparer.Ordinal);
        }
        if (noRow)
        {
            notes.Add("Characters page steps skipped: no character mapped");
            return CharacterPageSteps.ToHashSet(StringComparer.Ordinal);
        }
        var clips = await ListAsync(OwnedWindowIds.Config, ClipsList).ConfigureAwait(false);
        await _ui.StepAsync(OwnedWindowIds.Config, NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false);
        if (clips is { Max: > 0 }) return new HashSet<string>(StringComparer.Ordinal);
        notes.Add("Characters clip steps skipped: the first character has no clip");
        return CharacterClipSteps.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Part <c>characters</c> (on the list seed, which stays for <c>search</c>): Back keeps the first visible row, previous
    /// on the first row lands on the last and next on the last on the first, the first group's toggle collapses the
    /// seeded NPC's clips to its header and back, the toolbar route opens a seeded NPC's page and, for an unknown
    /// speaker, the list searching for its name.
    /// </summary>
    private async Task<SelfTestResult> CharactersAsync(E2eContext ctx, CancellationToken ct)
    {
        if (_seed == null) return SelfTestResult.Skip("No list seed wired.");
        if (_voiceKey() is not { Length: > 0 } voice) return SelfTestResult.Fail("no enabled voice for the seeded characters.");
        await EnsureSeededAsync(ctx, voice).ConfigureAwait(false);
        const string config = OwnedWindowIds.Config;
        var problems = new List<string>();
        var done = new List<string>();
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        try
        {
            if (await _ui.StepAsync(config, CharactersTab, ct).ConfigureAwait(false) is { } tabError) return SelfTestResult.Fail($"{CharactersTab}: {tabError}");
            var list = await ListAsync(config, CharactersList, c => c.Max >= E2eListSeed.Characters).ConfigureAwait(false);
            if (list == null || list.Max < E2eListSeed.Characters)
                return SelfTestResult.Fail($"the Characters list counts {list?.Max.ToString(CultureInfo.InvariantCulture) ?? "no"} rows, the seed alone has {E2eListSeed.Characters}.");
            if (Ends(await OnFrameworkAsync(_npcNames).ConfigureAwait(false)) is not { } ends)
                return SelfTestResult.Fail("no mapped NPC name to expect.");
            var (first, last) = ends;

            if (await BackKeepsRowAsync(problems, ct).ConfigureAwait(false) is { } back) done.Add(back);
            if (await WrapAsync(list.Max, first, last, problems, ct).ConfigureAwait(false) is { } wrap) done.Add(wrap);
            if (await GroupToggleAsync(problems, ct).ConfigureAwait(false) is { } toggle) done.Add(toggle);
            if (await ToolbarRouteAsync(problems, ct).ConfigureAwait(false) is { } toolbar) done.Add(toolbar);
        }
        finally
        {
            await _ui.CloseAsync(config, ct).ConfigureAwait(false);
        }
        return problems.Count == 0
            ? SelfTestResult.Pass($"{string.Join("; ", done)}.")
            : SelfTestResult.Fail($"{string.Join("; ", problems)} ({string.Join("; ", done)}).");
    }

    /// <summary>List at its end, the first row's page, Back: the list shows the same first visible row again.</summary>
    private async Task<string?> BackKeepsRowAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        static bool AtEnd(OwnedWindowControl c) => c.Max > 0 && c.Min == Math.Max(0, c.Max - c.Value);
        if (await _ui.StepAsync(config, E2eSweepSteps.ListEndStep(CharactersList), ct).ConfigureAwait(false) is { } endError)
        {
            problems.Add($"{CharactersList} end: {endError}");
            return null;
        }
        var end = await ListAsync(config, CharactersList, AtEnd).ConfigureAwait(false);
        if (end == null || !AtEnd(end)) { problems.Add("the Characters list does not scroll to its end"); return null; }
        foreach (var step in new[] { CharacterPageStep, NativeConfigWindow.CharacterBackStep })
            if (await _ui.StepAsync(config, step, ct).ConfigureAwait(false) is { } error) { problems.Add($"{step}: {error}"); return null; }
        var back = await ListAsync(config, CharactersList, c => c.Min == end.Min).ConfigureAwait(false);
        if (back?.Min != end.Min)
        {
            problems.Add($"Back shows the list from row {back?.Min.ToString(CultureInfo.InvariantCulture) ?? "?"} instead of row {end.Min.ToString(CultureInfo.InvariantCulture)}");
            return null;
        }
        await _ui.StepAsync(config, E2eSweepSteps.ListStartStep(CharactersList), ct).ConfigureAwait(false);
        return $"Back keeps row {end.Min.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>The first row's page; previous = the last row (header + "n / n"), next = the first again ("1 / n").</summary>
    private async Task<string?> WrapAsync(int count, string first, string last, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (await _ui.StepAsync(config, CharacterPageStep, ct).ConfigureAwait(false) is { } pageError)
        {
            problems.Add($"{CharacterPageStep}: {pageError}");
            return null;
        }
        if (!ShowsPageOf(await PageOfAsync(first).ConfigureAwait(false), first)) { problems.Add($"the first row's page is not {first}'s"); return null; }
        (string Step, string Name, int Position)[] moves =
        [
            (NativeConfigWindow.CharacterPreviousStep, last, count),
            (NativeConfigWindow.CharacterNextStep, first, 1),
        ];
        foreach (var (step, name, position) in moves)
        {
            if (await _ui.StepAsync(config, step, ct).ConfigureAwait(false) is { } error) { problems.Add($"{step}: {error}"); return null; }
            var state = await PageOfAsync(name).ConfigureAwait(false);
            var where = step == NativeConfigWindow.CharacterPreviousStep ? "previous on the first row" : "next on the last row";
            if (!ShowsPageOf(state, name)) { problems.Add($"{where} does not show {name}'s page"); return null; }
            var text = PositionText(position, count);
            if (state?.Shows(text) != true) { problems.Add($"{where} shows {name}'s page without the position '{text}'"); return null; }
        }
        await _ui.StepAsync(config, NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false);
        return $"previous on the first row -> {last}, next -> {first}";
    }

    /// <summary>The seeded NPC's page: its one group collapses to the header row and expands to every clip again.</summary>
    private async Task<string?> GroupToggleAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var name = E2eListSeed.CharacterName(1);
        if (await _ui.StepAsync(config, OwnedWindowActions.EditCharacter(name), ct).ConfigureAwait(false) is { } openError)
        {
            problems.Add($"{OwnedWindowActions.EditCharacter(name)}: {openError}");
            return null;
        }
        if (!ShowsPageOf(await PageOfAsync(name).ConfigureAwait(false), name)) { problems.Add($"{name}'s page did not open"); return null; }
        var expanded = SeededPageRows;
        var counts = new List<int>();
        foreach (var expected in new[] { expanded, 1, expanded })
        {
            if (counts.Count > 0
                && await RetriedStepAsync(config, NativeConfigWindow.CharacterToggleFirstGroupStep, ct).ConfigureAwait(false) is { } error)
            {
                problems.Add($"{NativeConfigWindow.CharacterToggleFirstGroupStep}: {error}");
                return null;
            }
            var rows = (await ListAsync(config, ClipsList, c => c.Max == expected).ConfigureAwait(false))?.Max ?? 0;
            counts.Add(rows);
            if (rows == expected) continue;
            problems.Add($"{name}'s page shows {string.Join(" -> ", counts)} clip rows, expected {expanded} -> 1 -> {expanded} around the first group's toggle");
            return null;
        }
        await _ui.StepAsync(config, NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false);
        return $"first group {string.Join(" -> ", counts)} clip rows";
    }

    /// <summary>
    /// The Talk toolbar's route for a line of a seeded NPC (its page) and of an unknown speaker (the list, searching
    /// for the name, no row).
    /// </summary>
    private async Task<string?> ToolbarRouteAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var name = E2eListSeed.CharacterName(2);
        if (await _ui.StepAsync(config, OwnedWindowActions.ToolbarCharacter(name), ct).ConfigureAwait(false) is { } error)
        {
            problems.Add($"{OwnedWindowActions.ToolbarCharacter(name)}: {error}");
            return null;
        }
        if (!ShowsPageOf(await PageOfAsync(name).ConfigureAwait(false), name)) { problems.Add($"the toolbar route for {name} does not show its page"); return null; }

        if (await _ui.StepAsync(config, OwnedWindowActions.ToolbarCharacter(UnknownSpeaker), ct).ConfigureAwait(false) is { } unknownError)
        {
            problems.Add($"{OwnedWindowActions.ToolbarCharacter(UnknownSpeaker)}: {unknownError}");
            return null;
        }
        var search = await SettledAsync(async () => (await _ui.ControlsAsync(config).ConfigureAwait(false))
            .FirstOrDefault(c => c.Name == CharactersSearch), c => c.Selected == UnknownSpeaker).ConfigureAwait(false);
        var rows = (await ListAsync(config, CharactersList, c => c.Max == 0).ConfigureAwait(false))?.Max;
        var state = await _ui.StateAsync(config).ConfigureAwait(false);
        if (search?.Selected != UnknownSpeaker)
            problems.Add($"the toolbar route for an unknown speaker leaves the search at '{search?.Selected}' instead of '{UnknownSpeaker}'");
        else if (rows != 0) problems.Add($"the toolbar route for an unknown speaker lists {rows?.ToString(CultureInfo.InvariantCulture) ?? "?"} rows");
        else if (state == null || ShowsPageOf(state, name)) problems.Add("the toolbar route for an unknown speaker keeps the last page");
        else return $"toolbar -> {name}'s page, an unknown speaker -> the list searching '{UnknownSpeaker}'";
        return null;
    }
}
