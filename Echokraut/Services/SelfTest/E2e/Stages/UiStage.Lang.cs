using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.Localization;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>lang</c> (plan docs/plans/ingame-e2e.md › C2): the plugin's texts in every other plugin language through
/// <see cref="Loc.Override"/>, the game client stays as it is (user rule: never switch the client language). Per
/// language every window is reopened, so its nodes are built in that language: Engine tab sections, the engine
/// dropdown (entries, order, none cut off — the JA/FR labels are longer), Home, the Characters list and page, Developer and
/// Game Data Tools. A text still in
/// the client language or an English fallback fails, except window titles: those are set once when the window object is
/// built at plugin load, and a real client never changes its language while the plugin runs. A reload during the part
/// resets the language by itself.
/// </summary>
public sealed partial class UiStage
{
    /// <summary>The main window's own tabs read after the Engine tab (the config window stays open from there).</summary>
    internal static readonly string[] LanguageRoundTabs =
        [Windows.Native.NativeConfigWindow.HomeTabStep, Windows.Native.NativeConfigWindow.CharactersTabStep, Windows.Native.NativeConfigWindow.DeveloperTabStep];

    private static readonly ClientLanguage[] PluginLanguages =
        [ClientLanguage.English, ClientLanguage.French, ClientLanguage.Japanese, ClientLanguage.German];

    private async Task<SelfTestResult> LangAsync(E2eContext ctx, CancellationToken ct)
    {
        var client = _language();
        var problems = new List<string>();
        var done = new List<string>();
        foreach (var lang in PluginLanguages.Where(l => l != client))
        {
            ct.ThrowIfCancellationRequested();
            await CloseAllAsync(ct).ConfigureAwait(false);
            var round = ForeignLanguage(lang);
            try
            {
                var (texts, found) = await LanguageRoundAsync(lang, client, ct).ConfigureAwait(false);
                problems.AddRange(found.Select(p => $"{lang}: {p}"));
                done.Add($"{lang} {texts}");
                await CloseAllAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                round.Dispose();
            }
        }
        await CloseAllAsync(ct).ConfigureAwait(false);
        if (Loc.Language != client) problems.Add($"language left at {Loc.Language} instead of {client}");
        return problems.Count == 0
            ? SelfTestResult.Pass($"Texts per language ({string.Join(", ", done)} distinct): sections, engine dropdown, Home, Characters list and page, Developer, Game Data Tools all in that language.")
            : SelfTestResult.Fail(string.Join("; ", problems) + ".");
    }

    private async Task<(int Texts, List<string> Problems)> LanguageRoundAsync(ClientLanguage lang, ClientLanguage client, CancellationToken ct)
    {
        var problems = new List<string>();
        var texts = new List<string>();
        var titles = new HashSet<string>(StringComparer.Ordinal);
        void Add(OwnedWindowState state)
        {
            titles.Add(state.Title);
            // Log rows on the Developer tab are data in English by rule, never labels.
            texts.AddRange(state.Texts.Where(t => !t.Verbatim).Select(t => t.Text));
        }

        var tab = await _backendTab.OpenAsync(expand: true, ct).ConfigureAwait(false);
        if (tab.Error != null) problems.Add("Backend tab: " + tab.Error);
        else
        {
            Add(tab.State!);
            problems.AddRange(SectionProblems(tab.State, foldOpen: true));
        }
        await _backendTab.FoldBackAsync(tab.Expanded, ct).ConfigureAwait(false);

        if (_config.EchokrauTts.LocalInstall)
        {
            var read = await _backendTab.ReadEngineDropdownAsync(ct).ConfigureAwait(false);
            if (read.Error != null) problems.Add("engine dropdown: " + read.Error);
            else
            {
                Add(read.Open!);
                if (EngineDropdownJudgement(read).Problem is { } dropdown) problems.Add("engine dropdown: " + dropdown);
            }
        }

        foreach (var tabStep in LanguageRoundTabs)
        {
            if (await _ui.StepAsync(OwnedWindowIds.Config, tabStep, ct).ConfigureAwait(false) is { } tabError) { problems.Add($"{tabStep}: {tabError}"); continue; }
            if (await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false) is { IsOpen: true } state) Add(state);
            else problems.Add($"config window closed after {tabStep}");
        }

        // The page's labels exist only on the page; with no character mapped there is none to read.
        var (pageProblem, noRow) = await FirstCharacterPageAsync(ct).ConfigureAwait(false);
        if (pageProblem != null) problems.Add(pageProblem);
        else if (!noRow)
        {
            await ListAsync(OwnedWindowIds.Config, ClipsList).ConfigureAwait(false);
            if (await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false) is { IsOpen: true } page) Add(page);
            await _ui.StepAsync(OwnedWindowIds.Config, Windows.Native.NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false);
        }

        const string tools = OwnedWindowIds.GameDataTools;
        if (await _ui.OpenAsync(tools, ct).ConfigureAwait(false) is { } openError) problems.Add($"{tools}: {openError}");
        else
        {
            await _ui.SettleAsync(ct).ConfigureAwait(false);
            if (await _ui.StateAsync(tools).ConfigureAwait(false) is { IsOpen: true } state) Add(state);
            else problems.Add($"{tools} not open");
            await _ui.CloseAsync(tools, ct).ConfigureAwait(false);
        }

        var distinct = texts.Where(t => !titles.Contains(t)).Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0) { problems.Add("no text seen"); return (0, problems); }
        var keys = Loc.Keys.ToHashSet(StringComparer.Ordinal);
        if (lang != ClientLanguage.English)
        {
            var untranslated = E2eUiChecks.Untranslated(distinct, keys, k => Loc.Translation(k, lang));
            if (untranslated.Count > 0) problems.Add($"{untranslated.Count} English text(s): {string.Join(", ", untranslated)}");
        }
        var stale = E2eUiChecks.StaleLanguage(distinct, keys, k => Loc.Translation(k, client),
            k => lang == ClientLanguage.English ? k : Loc.Translation(k, lang));
        if (stale.Count > 0) problems.Add($"{stale.Count} text(s) still in {client}: {string.Join(", ", stale)}");
        return (distinct.Count, problems);
    }
}
