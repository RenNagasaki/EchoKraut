using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.Localization;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>lang</c> (plan docs/plans/ingame-e2e.md › C2): the plugin's texts in every plugin language, the ones that are not
/// the client's through <see cref="Loc.Override"/>, the game client stays as it is (user rule: never switch the client language). Per
/// language every window is reopened, so its nodes are built in that language: Engine tab sections, the engine
/// dropdown (entries, order, none cut off — the JA/FR labels are longer), Home, the Characters list and page, Developer and
/// Game Data Tools. In every language no label may be cut (<see cref="E2eLayoutChecks.Cut"/>), no texts may be drawn over each
/// other on the Characters list and page (Advanced closed and open), and the "Local instance" header shows its status. In the
/// other languages a text still in the client language or an English fallback fails, except window titles: those are set once when the window object is
/// built at plugin load, and a real client never changes its language while the plugin runs. A reload during the part
/// resets the language by itself.
/// </summary>
public sealed partial class UiStage
{
    /// <summary>The main window's own tabs read after the Engine tab (the config window stays open from there).</summary>
    internal static readonly (string Step, string Name)[] LanguageRoundTabs =
    [
        (Windows.Native.NativeConfigWindow.HomeTabStep, "Home"),
        (Windows.Native.NativeConfigWindow.CharactersTabStep, "Characters list"),
        (Windows.Native.NativeConfigWindow.DeveloperTabStep, "Developer"),
    ];

    private static readonly ClientLanguage[] PluginLanguages =
        [ClientLanguage.English, ClientLanguage.French, ClientLanguage.Japanese, ClientLanguage.German];

    /// <summary>What one language showed; <c>Unjudged</c> = shortened texts that are no known label.</summary>
    private sealed record LanguageRound(int Texts, string? HeaderStatus, List<string> Problems, List<string> Unjudged);

    private const int UnjudgedShown = 12;

    private async Task<SelfTestResult> LangAsync(E2eContext ctx, CancellationToken ct)
    {
        if (_seed == null) return SelfTestResult.Skip("No list seed wired.");
        if (_voiceKey() is not { Length: > 0 } voice) return SelfTestResult.Fail("no enabled voice for the seeded characters.");
        await EnsureSeededAsync(ctx, voice).ConfigureAwait(false);
        var client = _language();
        var problems = new List<string>();
        var done = new List<string>();
        var unjudged = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var lang in PluginLanguages)
        {
            ct.ThrowIfCancellationRequested();
            await CloseAllAsync(ct).ConfigureAwait(false);
            using var foreign = lang == client ? null : ForeignLanguage(lang);
            var round = await LanguageRoundAsync(lang, client, ct).ConfigureAwait(false);
            problems.AddRange(round.Problems.Select(p => $"{lang}: {p}"));
            unjudged.UnionWith(round.Unjudged);
            done.Add($"{lang} {round.Texts} texts, nothing cut or overlapping, " + (round.HeaderStatus == null
                ? "no local block shown"
                : $"'{Loc.S(LocalHeaderKey)}' next to '{round.HeaderStatus}'"));
            await CloseAllAsync(ct).ConfigureAwait(false);
        }
        if (Loc.Language != client) problems.Add($"language left at {Loc.Language} instead of {client}");
        var more = unjudged.Count > UnjudgedShown ? $" and {unjudged.Count - UnjudgedShown} more" : "";
        var note = unjudged.Count == 0 ? "" : $" Shortened, not judged: {string.Join(", ", unjudged.Take(UnjudgedShown))}{more}.";
        return problems.Count == 0
            ? SelfTestResult.Pass($"{string.Join("; ", done)}. Sections, engine dropdown, Home, Characters list and page, Developer, Game Data Tools all in that language.{note}")
            : SelfTestResult.Fail(string.Join("; ", problems) + "." + note);
    }

    private async Task<LanguageRound> LanguageRoundAsync(ClientLanguage lang, ClientLanguage client, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var problems = new List<string>();
        var unjudged = new List<string>();
        var texts = new List<string>();
        var titles = new HashSet<string>(StringComparer.Ordinal);
        var shown = E2eShownTexts.ForCurrentLanguage();
        string? headerStatus = null;
        void Add(string where, OwnedWindowState state)
        {
            titles.Add(state.Title);
            // Log rows on the Developer tab are data in English by rule, never labels.
            texts.AddRange(state.Texts.Where(t => !t.Verbatim).Select(t => t.Text));
            var cut = E2eLayoutChecks.Cut(state, shown, WindowSubtitle);
            problems.AddRange(cut.Findings.Select(f => $"{where}: {f}"));
            unjudged.AddRange(cut.Unjudged);
        }
        void AddCharacters(string where, OwnedWindowState state)
        {
            Add(where, state);
            if (E2eLayoutChecks.Overlaps(state.Texts) is { } overlap) problems.Add($"{where}: {overlap}");
        }

        const string engineTab = "Engine tab";
        var tab = await _backendTab.OpenAsync(expand: true, ct).ConfigureAwait(false);
        if (tab.Error != null) problems.Add($"{engineTab}: {tab.Error}");
        else
        {
            Add(engineTab, tab.State!);
            problems.AddRange(SectionProblems(tab.State!, foldOpen: true));
            if (_config.ActiveInstanceType == Enums.AlltalkInstanceType.Local)
            {
                // The status is written on the tab's next refresh, so an empty one gets a moment.
                var header = await SettledStateAsync(config, s => E2eLayoutChecks.HeaderProblem(s.Texts).Problem == null).ConfigureAwait(false);
                var (headerProblem, status) = E2eLayoutChecks.HeaderProblem(header?.Texts ?? []);
                if (headerProblem != null) problems.Add($"{engineTab}: {headerProblem}");
                headerStatus = status;
            }
        }
        await _backendTab.FoldBackAsync(tab.Expanded, ct).ConfigureAwait(false);

        if (_config.EchokrauTts.LocalInstall)
        {
            var read = await _backendTab.ReadEngineDropdownAsync(ct).ConfigureAwait(false);
            if (read.Error != null) problems.Add("engine dropdown: " + read.Error);
            else
            {
                Add("engine dropdown", read.Open!);
                if (EngineDropdownJudgement(read).Problem is { } dropdown) problems.Add("engine dropdown: " + dropdown);
            }
        }

        var rows = false;
        foreach (var (tabStep, where) in LanguageRoundTabs)
        {
            if (await _ui.StepAsync(config, tabStep, ct).ConfigureAwait(false) is { } tabError) { problems.Add($"{tabStep}: {tabError}"); continue; }
            var isList = tabStep == Windows.Native.NativeConfigWindow.CharactersTabStep;
            if (isList)
            {
                rows = await ListAsync(config, CharactersList).ConfigureAwait(false) is { Max: > 0 };
                if (!rows) problems.Add("the Characters list shows no row");
            }
            if (await _ui.StateAsync(config).ConfigureAwait(false) is not { IsOpen: true } state) problems.Add($"config window closed after {tabStep}");
            else if (isList) AddCharacters(where, state);
            else Add(where, state);
        }
        if (rows) await LanguageRoundPageAsync(AddCharacters, problems, ct).ConfigureAwait(false);

        const string tools = OwnedWindowIds.GameDataTools;
        if (await _ui.OpenAsync(tools, ct).ConfigureAwait(false) is { } openError) problems.Add($"{tools}: {openError}");
        else
        {
            await _ui.SettleAsync(ct).ConfigureAwait(false);
            if (await _ui.StateAsync(tools).ConfigureAwait(false) is { IsOpen: true } state) Add("Game Data Tools", state);
            else problems.Add($"{tools} not open");
            await _ui.CloseAsync(tools, ct).ConfigureAwait(false);
        }

        var distinct = texts.Where(t => !titles.Contains(t)).Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0) { problems.Add("no text seen"); return new(0, headerStatus, problems, unjudged); }
        // The client's own language would only be compared with itself.
        if (lang == client) return new(distinct.Count, headerStatus, OnlyOnce(problems), unjudged);
        var keys = Loc.Keys.ToHashSet(StringComparer.Ordinal);
        if (lang != ClientLanguage.English)
        {
            var untranslated = E2eUiChecks.Untranslated(distinct, keys, k => Loc.Translation(k, lang));
            if (untranslated.Count > 0) problems.Add($"{untranslated.Count} English text(s): {string.Join(", ", untranslated)}");
        }
        var stale = E2eUiChecks.StaleLanguage(distinct, keys, k => Loc.Translation(k, client),
            k => lang == ClientLanguage.English ? k : Loc.Translation(k, lang));
        if (stale.Count > 0) problems.Add($"{stale.Count} text(s) still in {client}: {string.Join(", ", stale)}");
        return new(distinct.Count, headerStatus, OnlyOnce(problems), unjudged);
    }

    private static List<string> OnlyOnce(List<string> problems) => problems.Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The seeded NPC's page (its clip texts are known, so none reads like a shortened label), with the Advanced section
    /// closed and open; Race and Gender exist only in the open one. Closed again afterwards.
    /// </summary>
    private async Task LanguageRoundPageAsync(Action<string, OwnedWindowState> judge, List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        const string where = "Characters page";
        var name = E2eListSeed.CharacterName(1);
        if (await RetriedStepAsync(config, OwnedWindowActions.EditCharacter(name), ct).ConfigureAwait(false) is { } openError)
        {
            problems.Add($"{OwnedWindowActions.EditCharacter(name)}: {openError}");
            return;
        }
        await ListAsync(config, ClipsList).ConfigureAwait(false);
        var page = await PageOfAsync(name).ConfigureAwait(false);
        if (!ShowsPageOf(page, name)) { problems.Add($"{where}: {name}'s page did not open"); return; }
        judge(where, page!);

        if (await _ui.StepAsync(config, Windows.Native.NativeConfigWindow.CharacterAdvancedStep, ct).ConfigureAwait(false) is { } advancedError)
            problems.Add($"{where}: {advancedError}");
        else
        {
            var toggle = E2eBackendTab.AdvancedText(ExpandedMark);
            var open = await SettledStateAsync(config, s => s.Shows(toggle)).ConfigureAwait(false);
            if (open?.Shows(toggle) == true) judge($"{where}, Advanced open", open);
            else problems.Add($"{where}: Advanced did not open ('{toggle}' not shown)");
            await _ui.StepAsync(config, Windows.Native.NativeConfigWindow.CharacterAdvancedStep, ct).ConfigureAwait(false);
        }
        await _ui.StepAsync(config, Windows.Native.NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false);
    }
}
