using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.Logging.DataClasses;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Stage <c>ui</c> (plan docs/plans/ingame-e2e.md › B5): the plugin's own windows as a user sees them, through
/// <see cref="E2eUiDriver"/> (probes on the framework thread, never game UI). Parts: developer mode off and back on, commands, the alias,
/// Backend tab close + reopen, engine dropdown texts, wizard sections + "Test connection", a sweep over every
/// window's side-effect-free steps under the frame watchdog, the screen clamp, untranslated texts in a
/// non-English client, the same windows in the other plugin languages (text override, never the client), and the changelog popup across two self-reloads (last, it restarts the stage).
/// Only on an E2E config; every setting a part touches is put back by that part.
/// </summary>
public sealed partial class UiStage : E2eStage
{
    public const string StageId = "ui";
    public const string ChangelogMark = "ui-changelog";
    public const string ChangelogLastSeenMark = "ui-changelog-last-seen";
    public const string ReloadMark = "ui-reload";
    /// <summary>The alias the tester checklist names (<c>inst-cmd</c>: "Both /echokraut and /ek open the window").</summary>
    public const string Alias = "/echokraut";

    private readonly E2eUiDriver _ui;
    private readonly E2eBackendTab _backendTab;
    private readonly Func<string, Task<bool>> _processCommand;
    private readonly Func<IReadOnlyCollection<string>> _registeredCommands;
    private readonly Configuration _config;
    private readonly IFirstTimeWizardController _wizard;
    private readonly IChangelogService _changelog;
    private readonly IEchokrauTtsInstanceService _engine;
    private readonly E2eSelfReload? _reload;
    private readonly E2eEngineWait? _engineWait;
    private readonly Func<Action, Task> _onFramework;
    private readonly Func<ClientLanguage> _language;
    private readonly string _pluginVersion;
    private readonly E2eFrameMonitor? _frames;
    private readonly TimeSpan _poll;
    private readonly TimeSpan _absentWait;
    private readonly E2eListSeed? _seed;
    private readonly Func<string?> _voiceKey;
    private readonly Func<IReadOnlyList<EchokrautVoice>> _voices;
    private readonly IRemoteUrlService? _remoteUrls;
    private readonly Func<string, IE2eWrapperLog> _wrapperLog;
    private readonly Func<Task<IReadOnlyList<LogMessage>>> _backendLog;
    private readonly TimeSpan _noRestartWindow;
    private readonly TimeSpan _statusWait;
    private readonly TimeProvider _time;
    private readonly Func<IReadOnlyList<string>> _phoneticOriginals;
    private readonly Func<IReadOnlyList<string>> _npcNames;
    private readonly Func<IReadOnlyList<string>> _playerNames;
    private readonly TimeSpan _voicePackWait;
    private readonly TimeSpan _packageWait;

    /// <summary>Every text the parts saw (for the untranslated-text part); lost on a reload, which comes last.</summary>
    private readonly List<string> _seenTexts = [];

    public UiStage(E2eUiDriver ui, Func<string, Task<bool>> processCommand, Func<IReadOnlyCollection<string>> registeredCommands,
        Configuration config, IFirstTimeWizardController wizard, IChangelogService changelog, IEchokrauTtsInstanceService engine,
        E2eSelfReload? reload, E2eEngineWait? engineWait, Func<Action, Task> onFramework, Func<ClientLanguage> language,
        string pluginVersion, E2eFrameMonitor? frames = null, TimeSpan? poll = null, TimeSpan? absentWait = null,
        E2eListSeed? seed = null, Func<string?>? voiceKey = null, Func<IReadOnlyList<EchokrautVoice>>? voices = null,
        IRemoteUrlService? remoteUrls = null, Func<string, IE2eWrapperLog>? wrapperLog = null,
        Func<Task<IReadOnlyList<LogMessage>>>? backendLog = null, TimeSpan? noRestartWindow = null, TimeSpan? statusWait = null,
        TimeProvider? time = null, Func<IReadOnlyList<string>>? phoneticOriginals = null,
        Func<IReadOnlyList<string>>? npcNames = null, TimeSpan? voicePackWait = null, TimeSpan? packageWait = null,
        Func<IReadOnlyList<string>>? playerNames = null)
    {
        _voicePackWait = voicePackWait ?? TimeSpan.FromMinutes(10);
        _packageWait = packageWait ?? TimeSpan.FromMinutes(5);
        _time = time ?? TimeProvider.System;
        _phoneticOriginals = phoneticOriginals ?? (() => []);
        _npcNames = npcNames ?? (() => []);
        _playerNames = playerNames ?? (() => []);
        _remoteUrls = remoteUrls;
        _wrapperLog = wrapperLog ?? (root => new E2eInstallerWrapperLog(root));
        _backendLog = backendLog ?? (() => Task.FromResult<IReadOnlyList<LogMessage>>([]));
        _noRestartWindow = noRestartWindow ?? TimeSpan.FromSeconds(10);
        _statusWait = statusWait ?? TimeSpan.FromSeconds(30);
        _voices = voices ?? (() => []);
        _seed = seed;
        _voiceKey = voiceKey ?? (() => null);
        _ui = ui;
        _backendTab = new E2eBackendTab(ui, config);
        _processCommand = processCommand;
        _registeredCommands = registeredCommands;
        _config = config;
        _wizard = wizard;
        _changelog = changelog;
        _engine = engine;
        _reload = reload;
        _engineWait = engineWait;
        _onFramework = onFramework;
        _language = language;
        _pluginVersion = pluginVersion;
        _frames = frames;
        _poll = poll ?? TimeSpan.FromMilliseconds(250);
        _absentWait = absentWait ?? TimeSpan.FromSeconds(10);
    }

    public override string Id => StageId;
    public override IReadOnlyList<string> Needs => [FirstTimeStage.StageId];
    // The two OmniVoice parts (three language rounds, status and no-restart waits), the voice pack and the audio package;
    // part dropdown-close: per case 3 rounds x (open + each switch + 2 closes with absent wait + other window open/close).
    public override TimeSpan Timeout => TimeSpan.FromMinutes(18) + 3 * _statusWait + _noRestartWindow + _voicePackWait + 2 * _packageWait
        + DropDownCloseBudget + (_reload?.StageTimeout ?? TimeSpan.Zero);

    public static string PartId(string part) => $"{StageId}:{part}";

    /// <summary>A part; <paramref name="Dev"/> = it needs a dev-only window or the Logs tab, so developer mode is on while it runs.</summary>
    private sealed record Part(string Id, Func<E2eContext, CancellationToken, Task<SelfTestResult>> Run, bool Dev = false);

    /// <summary>The part ids in run order.</summary>
    internal IReadOnlyList<string> PartIds => Parts().Select(p => p.Id).ToList();

    private IEnumerable<Part> Parts() =>
    [
        new("dev-off", DevOffAsync),
        new("commands", CommandsAsync, Dev: true),
        new("alias", (_, _) => Task.FromResult(AliasResult())),
        new("backend-reopen", BackendReopenAsync),
        new("engine-dropdown", EngineDropdownAsync),
        new("omnivoice-steps", OmniVoiceStepsAsync),
        new("omnivoice-old-installer", OmniVoiceOldInstallerAsync),
        new("wizard", WizardAsync),
        new("gv-detail-first-tab", GvDetailFirstTabAsync, Dev: true),
        new("controls", ControlsAsync, Dev: true),
        new("lists", ListsAsync, Dev: true),
        new("reopen-lists", ReopenListsAsync),
        new("characters", CharactersAsync),
        // On the list seed: the character sample button is judged on the seeded character.
        new("voice-page", VoicePageAsync),
        // After the parts that seed the lists: the Characters page steps need a mapped character.
        new("sweep", SweepAsync, Dev: true),
        // After sweep and characters: the character page cases need the seeded character.
        new("dropdown-close", DropDownCloseAsync, Dev: true),
        new("clamp", ClampAsync, Dev: true),
        new("loc", (_, _) => Task.FromResult(LocResult())),
        new("lang", LangAsync, Dev: true),
        new("panel-ends", PanelEndsAsync, Dev: true),
        // Last part on the list seed: it removes the seed (sweep, lists, characters, lang and panel-ends need the rows).
        new("search", SearchAsync),
        new("voice-pack", VoicePackAsync),
        new("audio-package", AudioPackageAsync),
        new("changelog", ChangelogAsync),
    ];

    public override async Task<SelfTestResult> RunAsync(E2eContext ctx, CancellationToken ct)
    {
        if (!ctx.State.ConfigIsE2e)
            return SelfTestResult.Skip("Only on an E2E config (after reset), never on the real one.");
        if (_config.FirstTime) return SelfTestResult.Fail("FirstTime is still true - the wizard was not finished.");

        var outcomes = new List<(string Id, SelfTestOutcome Outcome)>();
        foreach (var part in Parts())
        {
            var id = PartId(part.Id);
            // A stage restarted by its own reload keeps the parts it already reported.
            if (ctx.State.ResultOf(id) is { } done)
            {
                outcomes.Add((id, done.Outcome));
                continue;
            }
            var started = DateTime.UtcNow;
            SelfTestResult result;
            try
            {
                // Per part, not per stage: a part resumed after a self-reload must find the mode it needs.
                if (part.Dev) await DeveloperModeAsync(ctx, true, ct).ConfigureAwait(false);
                result = await part.Run(ctx, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = SelfTestResult.Fail($"{ex.GetType().Name}: {ex.Message}");
            }
            ct.ThrowIfCancellationRequested();
            // Whatever a part left open must not stand in the next part's way (or survive a reload).
            await CloseAllAsync(ct).ConfigureAwait(false);
            await RestoreDeveloperModeAsync(ctx, _config, _onFramework).ConfigureAwait(false);
            ctx.ReportPart(new E2eStageReport(id, result.Outcome, result.Detail, (long)(DateTime.UtcNow - started).TotalMilliseconds));
            outcomes.Add((id, result.Outcome));
        }

        var (summary, failed, passed) = SummarizeParts(outcomes);
        if (failed.Count > 0) return SelfTestResult.Fail($"{summary}: {string.Join(", ", failed)}.");
        return passed > 0 ? SelfTestResult.Pass(summary + ".") : SelfTestResult.Skip(summary + ".");
    }

    // ── commands ────────────────────────────────────────────────────────────

    /// <summary>
    /// The window commands: <c>/ek</c> opens the main window on Home, where <c>/ekttalk</c> flips the Home Dialogue
    /// checkbox and back; <c>/ekconfig</c> on the open window switches to the Settings overview and a second one closes it.
    /// <c>/ekfirst</c> and <c>/ekdata</c> (developer mode is on) each open, then close their window. Then the voicing
    /// toggles (flip, flip back).
    /// </summary>
    private async Task<SelfTestResult> CommandsAsync(E2eContext ctx, CancellationToken ct)
    {
        var problems = new List<string>();
        await CloseAllAsync(ct).ConfigureAwait(false);
        await MainWindowRouteAsync(problems, ct).ConfigureAwait(false);
        await CloseAllAsync(ct).ConfigureAwait(false);

        (string Command, string Window)[] windows =
        [
            ("/ekfirst", OwnedWindowIds.FirstTime),
            ("/ekdata", OwnedWindowIds.GameDataTools),
        ];
        foreach (var (command, window) in windows)
        {
            if (!await _processCommand(command).ConfigureAwait(false)) { problems.Add($"{command} not handled"); continue; }
            var open = await _ui.WaitForAsync(window, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false);
            if (open == null) { problems.Add($"{command} did not open {window}"); continue; }
            Seen(open);
            await _ui.SettleAsync(ct).ConfigureAwait(false);
            await _processCommand(command).ConfigureAwait(false);
            if (await _ui.WaitForAsync(window, w => !w.Alive, _ui.Wait, ct).ConfigureAwait(false) == null)
                problems.Add($"{command} a second time did not close {window}");
        }

        (string Command, Func<bool> Get)[] toggles =
        [
            ("/ekt", () => _config.Enabled),
            ("/ekttalk", () => _config.VoiceDialogue),
            ("/ektbtalk", () => _config.VoiceBattleDialogue),
            ("/ektbubble", () => _config.VoiceBubble),
            ("/ektchat", () => _config.VoiceChat),
            ("/ektcutschoice", () => _config.VoicePlayerChoicesCutscene),
            ("/ektchoice", () => _config.VoicePlayerChoices),
        ];
        foreach (var (command, get) in toggles)
        {
            var before = get();
            if (!await _processCommand(command).ConfigureAwait(false)) { problems.Add($"{command} not handled"); continue; }
            var flipped = get();
            await _processCommand(command).ConfigureAwait(false);
            var back = get();
            if (flipped == before) problems.Add($"{command} did not flip ({before})");
            if (back != before) problems.Add($"{command} twice left {back} instead of {before}");
        }
        return problems.Count == 0
            ? SelfTestResult.Pass($"/ek opens Home, /ekttalk flips its Dialogue box, /ekconfig switches to the Settings overview and closes; {windows.Length} more window commands open + close, {toggles.Length} toggles flip and flip back.")
            : SelfTestResult.Fail(string.Join("; ", problems) + ".");
    }

    /// <summary>The main window's command route (plan 2026-12-12-ui-main-shell, scope 3) and a toggle shown on Home.</summary>
    private async Task MainWindowRouteAsync(List<string> problems, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        if (!await _processCommand("/ek").ConfigureAwait(false)) { problems.Add("/ek not handled"); return; }
        var home = await _ui.WaitForAsync(config, w => w.IsOpen && HomeProblem(w) == null, _ui.Wait, ct).ConfigureAwait(false);
        if (home == null)
        {
            var state = await _ui.StateAsync(config).ConfigureAwait(false);
            problems.Add(state is { IsOpen: true } ? $"/ek: {HomeProblem(state)}" : $"/ek did not open {config}");
            return;
        }
        Seen(home);
        await ToggleShownOnHomeAsync(problems, ct).ConfigureAwait(false);

        if (!await _processCommand("/ekconfig").ConfigureAwait(false)) { problems.Add("/ekconfig not handled"); return; }
        var liveGen = _config.HasLiveGeneration;
        var overview = await _ui.WaitForAsync(config, w => !w.IsOpen || !OverviewProblems(w, _config, liveGen).Any(), _ui.Wait, ct)
            .ConfigureAwait(false);
        if (overview is not { IsOpen: true })
        {
            var state = await _ui.StateAsync(config).ConfigureAwait(false);
            problems.Add(state is not { IsOpen: true }
                ? "/ekconfig on the open main window closed it instead of showing the Settings overview"
                : $"/ekconfig on Home: {OverviewProblems(state, _config, liveGen).First()}");
            return;
        }
        Seen(overview);
        await _processCommand("/ekconfig").ConfigureAwait(false);
        if (await _ui.WaitForAsync(config, w => !w.Alive, _ui.Wait, ct).ConfigureAwait(false) == null)
            problems.Add($"/ekconfig on the Settings overview did not close {config}");
    }

    /// <summary><c>/ekttalk</c> while Home is shown: its Dialogue checkbox follows, and follows back on the second toggle.</summary>
    private async Task ToggleShownOnHomeAsync(List<string> problems, CancellationToken ct)
    {
        var original = _config.VoiceDialogue;
        string? problem = null;
        // Both toggles always run, so the setting is back even when the box does not follow.
        foreach (var expected in new[] { !original, original })
        {
            if (!await _processCommand("/ekttalk").ConfigureAwait(false)) { problems.Add("/ekttalk not handled"); return; }
            if (problem != null) continue;
            var step = Windows.Native.NativeConfigWindow.HomeDialogueExpectStep(expected);
            var result = await SettledAsync(async () => await _ui.StepAsync(OwnedWindowIds.Config, step, ct).ConfigureAwait(false) ?? "",
                error => error.Length == 0).ConfigureAwait(false);
            if (result is { Length: > 0 })
                problem = $"/ekttalk set dialogue {(_config.VoiceDialogue ? "on" : "off")} but Home's Dialogue box does not show {(expected ? "on" : "off")}";
        }
        if (problem != null) problems.Add(problem);
    }

    /// <summary>Null when the main window shows Home (its "What is voiced" and "Last spoken line" labels), else what it shows instead.</summary>
    internal static string? HomeProblem(OwnedWindowState state)
    {
        var labels = new[] { Loc.S(HomeView.WhatIsVoicedLabel), Loc.S(HomeView.LastLineLabel) };
        var missing = labels.Where(l => !state.Shows(l)).ToList();
        return missing.Count == 0 ? null : $"Home is not shown ('{string.Join("', '", missing)}' missing)";
    }

    private SelfTestResult AliasResult()
    {
        var registered = _registeredCommands();
        return registered.Contains(Alias)
            ? SelfTestResult.Pass($"{Alias} is registered.")
            : SelfTestResult.Fail($"{Alias} is not registered (tester checklist inst-cmd expects it next to /ek); /ek* registered: {string.Join(" ", registered.Where(c => c.StartsWith("/ek", StringComparison.Ordinal)).OrderBy(c => c, StringComparer.Ordinal))}.");
    }

    // ── Backend tab close + reopen ─────────────────────────────────────────

    /// <summary>
    /// Backend tab (EchokrauTTS local section expanded) → labels → close → reopen → same labels and the section
    /// still expanded; engine-only options only for the active engine. The section is folded back as it was.
    /// </summary>
    private async Task<SelfTestResult> BackendReopenAsync(E2eContext ctx, CancellationToken ct)
    {
        var labels = LocalizedLabels();
        var first = await BackendTabAsync(expand: true, ct).ConfigureAwait(false);
        if (first.Error != null) return SelfTestResult.Fail(first.Error);
        try
        {
            if (await _ui.CloseAsync(OwnedWindowIds.Config, ct).ConfigureAwait(false) is { } closeError) return SelfTestResult.Fail(closeError);
            var second = await BackendTabAsync(expand: false, ct).ConfigureAwait(false);
            if (second.Error != null) return SelfTestResult.Fail("after reopen: " + second.Error);

            var problems = new List<string>();
            // The tab label "Engine" is also the engine dropdown's caption: only the panel's texts count.
            var tabLabel = Loc.S(TabRowLabelKey);
            var before = E2eUiChecks.StaticLabels(E2eUiChecks.BelowTabRow(first.State!.Texts, tabLabel), labels);
            var after = E2eUiChecks.StaticLabels(E2eUiChecks.BelowTabRow(second.State!.Texts, tabLabel), labels);
            if (E2eUiChecks.LabelDiff(before, after) is { } diff) problems.Add("after close + reopen " + diff);
            problems.AddRange(SectionProblems(second.State));
            // How much the probe saw: zero labels means the reading went wrong, not the window.
            return problems.Count == 0
                ? SelfTestResult.Pass($"{after.Count} labels identical after close + reopen; {ModeLabel()} section and only {_config.EchokrauTts.TtsBackendArg}'s options shown.")
                : SelfTestResult.Fail($"{string.Join("; ", problems)} ({second.State.Texts.Count} texts, {after.Count} labels seen).");
        }
        finally
        {
            await FoldBackAsync(first.Expanded, ct).ConfigureAwait(false);
        }
    }

    /// <summary>A tab label that only the tab row shows while the Engine tab is active: it marks the row.</summary>
    internal const string TabRowLabelKey = "Home";

    /// <summary>Config window → Backend tab (see <see cref="E2eBackendTab.OpenAsync"/>); its texts count as seen.</summary>
    private async Task<(OwnedWindowState? State, string? Error, bool Expanded)> BackendTabAsync(bool expand, CancellationToken ct)
    {
        var opened = await _backendTab.OpenAsync(expand, ct).ConfigureAwait(false);
        if (opened.State != null) Seen(opened.State);
        return (opened.State, opened.Error, opened.Expanded);
    }

    private Task FoldBackAsync(bool expandedByStage, CancellationToken ct) => _backendTab.FoldBackAsync(expandedByStage, ct);

    private static OwnedWindowText? Header(OwnedWindowState state, string mark) => E2eBackendTab.Header(state, mark);

    private static OwnedWindowText? Header(OwnedWindowState state, string mark, string title) => E2eBackendTab.Header(state, mark, title);

    private const string CollapsedMark = E2eBackendTab.CollapsedMark;
    private const string ExpandedMark = E2eBackendTab.ExpandedMark;

    /// <summary>What the Backend tab must and must not show for EchokrauTTS in its current mode and engine (local section expanded).</summary>
    private IEnumerable<string> SectionProblems(OwnedWindowState state)
    {
        var engineId = _config.EchokrauTts.TtsBackendArg;
        var local = _config.EchokrauTts.InstanceType == AlltalkInstanceType.Local;
        if (!local) yield break;
        var remoteHeader = Loc.S("EchokrauTTS remote connection");
        if (state.Texts.Any(t => t.Text.EndsWith(remoteHeader, StringComparison.Ordinal))) yield return $"remote section '{remoteHeader}' shown in Local mode";
        if (Header(state, ExpandedMark) == null)
        {
            yield return Header(state, CollapsedMark) != null
                ? "local section collapsed again after close + reopen"
                : "local section header not shown";
            yield break;
        }
        var install = Loc.S(_config.EchokrauTts.LocalInstall ? "Reinstall" : "Install");
        if (!state.Shows(install)) yield return $"local section missing ('{install}' not shown)";
        // The start/stop row is the last node of the section, where KamiToolKit once hid the last controls.
        foreach (var problem in StartStopRowProblems(state)) yield return problem;
        (EngineOptionGroup Group, string Label)[] options =
        [
            (EngineOptionGroup.Pocket, Loc.S("Pocket TTS: model size")),
            (EngineOptionGroup.Qwen, Loc.S("Qwen: calmer delivery (temperature 0.7 instead of 0.9)")),
            (EngineOptionGroup.OmniVoice, Loc.S("OmniVoice: diffusion steps")),
        ];
        foreach (var (group, label) in options)
        {
            var shown = state.Shows(label);
            var applies = EngineOptionScope.AppliesTo(group, engineId);
            // Qwen's checkbox exists only with a GPU, so only "shown although not its engine" is judged for it.
            if (shown && !applies) yield return $"'{label}' shown for engine {engineId}";
            if (!shown && applies && group is EngineOptionGroup.Pocket or EngineOptionGroup.OmniVoice) yield return $"'{label}' missing for engine {engineId}";
        }
    }

    private IEnumerable<string> StartStopRowProblems(OwnedWindowState state)
    {
        string[] startLabels = [Loc.S("Start"), Loc.S("Starting..."), Loc.S("Running")];
        if (!startLabels.Any(state.Shows)) yield return $"start button not shown (none of '{string.Join("', '", startLabels)}')";
        var stop = Loc.S("Stop");
        if (!state.Shows(stop)) yield return $"stop button '{stop}' not shown";
        var storage = Loc.S("Engines and disk space...");
        var storageShown = state.Shows(storage);
        if (_config.EchokrauTts.LocalInstall && !storageShown) yield return $"engine storage button '{storage}' not shown";
        if (!_config.EchokrauTts.LocalInstall && storageShown) yield return $"engine storage button '{storage}' shown without a local install";
    }

    private string ModeLabel() => _config.EchokrauTts.InstanceType.ToString();

    // ── engine dropdown ─────────────────────────────────────────────────────

    private async Task<SelfTestResult> EngineDropdownAsync(E2eContext ctx, CancellationToken ct)
    {
        if (!_config.EchokrauTts.LocalInstall) return SelfTestResult.Skip("No local EchokrauTTS install - the engine dropdown lives in its section.");
        var read = await _backendTab.ReadEngineDropdownAsync(ct).ConfigureAwait(false);
        if (read.Closed != null) Seen(read.Closed);
        if (read.Error != null) return SelfTestResult.Fail(read.Error);
        Seen(read.Open!);
        var (problem, count, selected) = EngineDropdownJudgement(read);
        return problem == null
            ? SelfTestResult.Pass($"{count} engines as in the catalog, best first, none cut off; selected '{selected}'.")
            : SelfTestResult.Fail(problem);
    }

    /// <summary>The read dropdown against <see cref="TtsEngineAvailability.ForConfig"/> in the language <see cref="Loc.S"/> answers in now.</summary>
    private (string? Problem, int Count, string Selected) EngineDropdownJudgement(E2eBackendTab.EngineDropdown read)
    {
        var (closed, open) = (read.Closed!, read.Open!);
        var options = TtsEngineAvailability.ForConfig(_engine.AvailableEngines, _config.EchokrauTts,
            _engine.LatestWrapperVersion, _engine.ClientLanguageCode, listUnavailable: true, Loc.S);
        var expected = options.Select(o => o.Label).ToList();
        var selected = TtsEngineAvailability.LabelFor(options, _config.EchokrauTts.TtsBackendArg);
        var problem = E2eUiChecks.DropdownProblem(closed.Texts, open.Texts, expected, selected);
        return (problem == null ? null : $"{problem} ({closed.Texts.Count} texts closed, {open.Texts.Count} open).", expected.Count, selected);
    }

    // ── wizard ──────────────────────────────────────────────────────────────

    /// <summary>
    /// /ekfirst on a finished config: back to step 0 (both engines offered) → Remote → step 1 shows only the
    /// EchokrauTTS remote section → "Test connection" against the configured (local) URL → Next → summary.
    /// The mode is put back to what it was in every case.
    /// </summary>
    private async Task<SelfTestResult> WizardAsync(E2eContext ctx, CancellationToken ct)
    {
        var mode = _config.EchokrauTts.InstanceType;
        var engine = _config.BackendSelection;
        var problems = new List<string>();
        try
        {
            if (await _ui.OpenAsync(OwnedWindowIds.FirstTime, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
            for (var i = 0; i < 3 && _wizard.Step > 0; i++)
                await _ui.StepAsync(OwnedWindowIds.FirstTime, "back", ct).ConfigureAwait(false);
            var step0 = await _ui.StateAsync(OwnedWindowIds.FirstTime).ConfigureAwait(false);
            if (step0 == null || _wizard.Step != 0) return SelfTestResult.Fail($"wizard not on step 0 after Back (step {_wizard.Step}).");
            Seen(step0);
            foreach (var label in new[] { Loc.S("Welcome to Echokraut!"), "AllTalk", "EchokrauTTS" })
                if (!step0.Shows(label)) problems.Add($"step 0 does not show '{label}'");

            await _onFramework(() =>
            {
                _wizard.ChooseEngine(TTSBackends.EchokrauTTS);
                _wizard.ChooseMode(AlltalkInstanceType.Remote);
            }).ConfigureAwait(false);
            await _ui.SettleAsync(ct).ConfigureAwait(false);
            var step1 = await _ui.StateAsync(OwnedWindowIds.FirstTime).ConfigureAwait(false);
            if (step1 == null) return SelfTestResult.Fail("wizard closed after choosing Remote.");
            Seen(step1);
            if (!step1.Shows(Loc.S("Remote Server"))) problems.Add("step 1 title is not 'Remote Server'");
            // The URL field's label is only its placeholder (hidden while a URL is set): the section's Test button marks it.
            if (!step1.Shows(Loc.S("Test"))) problems.Add("EchokrauTTS remote section not shown (no 'Test' button)");
            foreach (var local in new[] { Loc.S("Install"), Loc.S("Reinstall") })
                if (step1.Shows(local)) problems.Add($"local section shown in Remote mode ('{local}')");

            var tested = await TestConnectionAsync(ct).ConfigureAwait(false);
            if (tested != null) problems.Add(tested);
            else
            {
                var next = false;
                await _onFramework(() => next = _wizard.Next()).ConfigureAwait(false);
                await _ui.SettleAsync(ct).ConfigureAwait(false);
                var step2 = await _ui.StateAsync(OwnedWindowIds.FirstTime).ConfigureAwait(false);
                if (!next || step2 == null) problems.Add($"Next refused after a successful test (step {_wizard.Step})");
                else
                {
                    Seen(step2);
                    if (!step2.Texts.Any(t => t.Text.Contains("EchokrauTTS", StringComparison.Ordinal)))
                        problems.Add("step 2 summary does not name EchokrauTTS");
                }
            }
        }
        finally
        {
            await _onFramework(() =>
            {
                _wizard.ChooseEngine(engine);
                _wizard.ChooseMode(mode);
            }).ConfigureAwait(false);
            await _ui.CloseAsync(OwnedWindowIds.FirstTime, ct).ConfigureAwait(false);
        }
        if (_config.EchokrauTts.InstanceType != mode || _config.BackendSelection != engine)
            problems.Add($"mode not put back ({_config.BackendSelection}/{_config.EchokrauTts.InstanceType})");
        if (_config.FirstTime) problems.Add("FirstTime true again");
        return problems.Count == 0
            ? SelfTestResult.Pass("Step 0 offers both engines; Remote shows only the EchokrauTTS remote section; 'Test connection' succeeds against the configured URL; Next -> summary; mode put back.")
            : SelfTestResult.Fail(string.Join("; ", problems) + ".");
    }

    /// <summary>Presses "Test connection" and waits for the result label; null when it reads "Connection successful".</summary>
    private async Task<string?> TestConnectionAsync(CancellationToken ct)
    {
        if (await _ui.StepAsync(OwnedWindowIds.FirstTime, "test-connection", ct).ConfigureAwait(false) is { } error) return error;
        var success = Loc.S("Connection successful");
        var errorPrefix = string.Format(Loc.S("Error: {0}"), "");
        var state = await _ui.WaitForAsync(OwnedWindowIds.FirstTime,
            w => !_wizard.RemoteTestRunning && (w.Shows(success) || w.Texts.Any(t => t.Text.StartsWith(errorPrefix, StringComparison.Ordinal))),
            _ui.Wait * 1.5, ct).ConfigureAwait(false);
        if (state == null) return $"no test result within {(_ui.Wait * 1.5).TotalSeconds:0} s";
        Seen(state);
        if (!state.Shows(success))
            return "test connection: " + (state.Texts.FirstOrDefault(t => t.Text.StartsWith(errorPrefix, StringComparison.Ordinal))?.Text ?? "?");
        return _wizard.CanAdvance ? null : "test succeeded but Next stays locked";
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    /// <summary>Every translation key in the client language: the fixed labels a window can show.</summary>
    private static HashSet<string> LocalizedLabels() => Loc.Keys.Select(Loc.S).ToHashSet(StringComparer.Ordinal);

    private void Seen(OwnedWindowState state)
    {
        // Part loc judges the client language only; a French "Dialogue" read under an override is no fallback.
        if (_foreignLanguageRounds > 0) return;
        lock (_seenTexts) _seenTexts.AddRange(state.Texts.Where(t => !t.Verbatim).Select(t => t.Text));
    }

    private int _foreignLanguageRounds;

    /// <summary><see cref="Loc.Override"/> for a language round; window texts read until it is disposed stay out of part loc.</summary>
    private IDisposable ForeignLanguage(ClientLanguage lang)
    {
        var restore = Loc.Override(lang);
        Interlocked.Increment(ref _foreignLanguageRounds);
        return new ForeignRound(this, restore);
    }

    private sealed class ForeignRound(UiStage stage, IDisposable restore) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            restore.Dispose();
            Interlocked.Decrement(ref stage._foreignLanguageRounds);
        }
    }

    private async Task CloseAllAsync(CancellationToken ct)
    {
        foreach (var w in await _ui.SnapshotAsync().ConfigureAwait(false))
            if (w.Alive) await _ui.CloseAsync(w.Id, ct).ConfigureAwait(false);
    }
}
