using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Windows.Native;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Services;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Stage <c>ui</c> against a simulated set of own windows (the window manager's side of the probes).</summary>
[Collection(LocOverrideCollection.Name)]
public partial class UiStageTests : IDisposable
{
    // As Plugin.PluginVersion spells it (with "v"); the changelog resources and entries name it "v0.19.3.3" too.
    private const string Version = "v0.19.3.3";

    private readonly FakeWindows _windows = new();
    private readonly Configuration _config = new()
    {
        FirstTime = false,
        BackendSelection = TTSBackends.EchokrauTTS,
        LastSeenChangelogVersion = Version,
        EchokrauTts = { InstanceType = AlltalkInstanceType.Local, LocalInstall = true, TtsEngine = "xtts", AutoStartLocalInstance = false },
    };
    private readonly Mock<IEchokrauTtsInstanceService> _ek = new();
    private readonly Mock<IAlltalkInstanceService> _at = new();
    private readonly Mock<IBackendService> _backend = new();
    private readonly Mock<IBatchModeService> _batch = new();
    private readonly List<string> _commandsRun = [];
    private readonly HashSet<string> _registered = ["/ek", "/ekconfig", "/ekfirst", "/ekdata", "/ekt"];
    private ClientLanguage _language = ClientLanguage.English;
    private bool _touched;
    private readonly FirstTimeWizardController _wizard;
    private readonly ChangelogService _changelog;

    public UiStageTests()
    {
        _wizard = new FirstTimeWizardController(_config, _at.Object, _ek.Object, _backend.Object, _batch.Object, TestHost.Windows);
        var clientState = new Mock<IClientState>();
        clientState.Setup(c => c.ClientLanguage).Returns(ClientLanguage.English);
        _changelog = new ChangelogService(new Mock<ILogService>().Object, _config, clientState.Object, Version,
            ChangelogServiceTests.Asm(
                ("Echokraut.Resources.Changelogs.v0.19.3.2_EN.txt", "old"),
                ("Echokraut.Resources.Changelogs.v0.19.3.3_EN.txt", "new")));
        // Like the real window manager: every part that opens a dev-only window has to turn the mode on first.
        _windows.DeveloperMode = () => _config.DeveloperMode;
    }

    private Task<bool> Process(string command)
    {
        _commandsRun.Add(command);
        if (command is "/ek" or "/ekconfig" && _cfg != null)
        {
            _cfg.Route(command == "/ek" ? MainWindowOpener.CommandMain : MainWindowOpener.CommandConfig);
            return Task.FromResult(true);
        }
        string? window = command switch
        {
            "/ek" or "/ekconfig" => OwnedWindowIds.Config,
            "/ekfirst" => OwnedWindowIds.FirstTime,
            "/ekdata" => OwnedWindowIds.GameDataTools,
            _ => null,
        };
        // As CommandService: without developer mode /ekdata only prints a chat line.
        if (window == OwnedWindowIds.GameDataTools && !_config.DeveloperMode) window = null;
        if (window != null) _windows[window].Open = !_windows[window].Open;
        switch (command)
        {
            case "/ekt": _config.Enabled = !_config.Enabled; break;
            case "/ekttalk": _config.VoiceDialogue = !_config.VoiceDialogue; break;
            case "/ektbtalk": _config.VoiceBattleDialogue = !_config.VoiceBattleDialogue; break;
            case "/ektbubble": _config.VoiceBubble = !_config.VoiceBubble; break;
            case "/ektchat": _config.VoiceChat = !_config.VoiceChat; break;
            case "/ektcutschoice": _config.VoicePlayerChoicesCutscene = !_config.VoicePlayerChoicesCutscene; break;
            case "/ektchoice": _config.VoicePlayerChoices = !_config.VoicePlayerChoices; break;
        }
        return Task.FromResult(true);
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
    private IHostPlatformService _platform = TestHost.Windows;
    /// <summary>The engine port probe of the self-reload (part host-platform watches it).</summary>
    private Func<int, bool> _portOpen = _ => false;
    private IReadOnlyList<EchokrautVoice> _voiceList = [];

    private UiStage Stage(string dll, Func<string, Task<bool>>? process = null, IOwnedWindowsService? windows = null) => new(
        new E2eUiDriver(windows ?? _windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1),
            TimeSpan.FromMilliseconds(200)),
        process ?? Process, () => _registered, _config, _wizard, _changelog, _ek.Object,
        new E2eSelfReload(_ek.Object, _at.Object, _config, dll, (p, _) => Task.FromResult(_portOpen(p)),
            () => new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc), (_, _) => _touched = true,
            E2eTestTime.Instant, TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(5),
            _windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.FromMilliseconds(50)),
        null, a => { a(); _afterFramework?.Invoke(); return Task.CompletedTask; }, () => _language, Version, _platform,
        poll: TimeSpan.FromMilliseconds(1), absentWait: TimeSpan.FromMilliseconds(30),
        remoteUrls: _remoteUrls.Object, wrapperLog: _ => _wrapperLog,
        backendLog: () => Task.FromResult<IReadOnlyList<LogMessage>>(_backendLog.ToList()),
        noRestartWindow: TimeSpan.FromMilliseconds(5), statusWait: TimeSpan.FromMilliseconds(5),
        voices: () => _voiceList, time: _partTime ?? _time,
        seed: new E2eListSeed(new Mock<IDatabaseService>().Object, new Mock<INpcDataService>().Object, _backend.Object),
        voiceKey: () => "voice-a", phoneticOriginals: () => _phonetics, npcNames: () => _npcNames,
        playerNames: () => _playerNames, characterClips: _characterClips,
        updateConfig: _updateConfig, mouse: _mouse, frames: _frames);

    private IE2eMouse? _mouse;
    private E2eFrameMonitor? _frames;

    private E2eCharacterClipsSeams? _characterClips;
    /// <summary>A clock of its own for a part whose waits must pass without real time.</summary>
    private TimeProvider? _partTime;
    private IReadOnlyList<string> _phonetics = [];
    private IReadOnlyList<string> _npcNames = [];
    private IReadOnlyList<string> _playerNames = [];

    private readonly Mock<IRemoteUrlService> _remoteUrls = new();
    private readonly FakeWrapperLog _wrapperLog = new();
    private readonly List<LogMessage> _backendLog = [];

    internal sealed class FakeWrapperLog : IE2eWrapperLog
    {
        public readonly List<string> Lines = [];
        public long Mark() => Lines.Count;
        public IReadOnlyList<string> Since(long mark) => Lines.Skip((int)mark).ToList();
    }

    private static readonly string[] AllParts =
        ["dev-off", "host-platform", "commands", "alias", "backend-reopen", "engine-dropdown", "engine-choice", "omnivoice-steps", "omnivoice-old-installer", "wizard", "gv-detail-first-tab", "sweep", "clamp", "loc", "lang", "changelog", "controls", "lists", "reopen-lists", "characters", "voice-page", "list-click", "search", "panel-ends", "voice-pack", "audio-package", "dropdown-close", "character-clips", "character-volume", "batch-voiceless", "update-config"];

    /// <summary>A state on an E2E config where every part except <paramref name="part"/> was already reported.</summary>
    private static E2eState OnlyPart(string part)
    {
        var s = E2eStateStoreTests.State();
        s.Phase = E2ePhase.Stages;
        s.ConfigIsE2e = true;
        s.StageResults.Add(new E2eStageReport(FirstTimeStage.StageId, SelfTestOutcome.Pass, "", 0));
        foreach (var p in AllParts.Where(p => p != part))
            s.StageResults.Add(new E2eStageReport(UiStage.PartId(p), SelfTestOutcome.Pass, "", 0));
        return s;
    }

    private async Task<E2eStageReport> RunPart(string part, E2eState? state = null, Func<string, Task<bool>>? process = null,
        IOwnedWindowsService? windows = null)
    {
        var dll = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".dll");
        File.WriteAllText(dll, "");
        try
        {
            state ??= OnlyPart(part);
            await Stage(dll, process, windows).RunAsync(new E2eContext(state, () => { }, _ => { }), CancellationToken.None);
            return state.ResultOf(UiStage.PartId(part))!;
        }
        finally
        {
            File.Delete(dll);
        }
    }

    [Fact]
    public async Task RealConfig_IsSkipped_NothingRuns()
    {
        var state = OnlyPart("commands");
        state.ConfigIsE2e = false;

        var r = await Stage("x.dll").RunAsync(new E2eContext(state, () => { }, _ => { }), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Empty(_commandsRun);
    }

    // ── commands + alias ───────────────────────────────────────────────────

    private FakeConfigWindow MainWindow() => _cfg = new FakeConfigWindow(_windows, _config);

    [Fact]
    public async Task Commands_RouteOpensHomeSwitchesToSettingsAndCloses_TogglesFlipBack_Pass()
    {
        var cfg = MainWindow();
        var before = (_config.Enabled, _config.VoiceChat, _config.VoiceDialogue);

        var r = await RunPart("commands");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.StartsWith("/ek opens Home, /ekttalk flips its Dialogue box, /ekconfig switches to the Settings overview and closes; ", r.Detail);
        Assert.Equal(before, (_config.Enabled, _config.VoiceChat, _config.VoiceDialogue));
        Assert.All(_windows.Windows.Values, w => Assert.False(w.Open));
        Assert.Equal(["/ek", "/ekttalk", "/ekttalk", "/ekconfig", "/ekconfig", "/ekfirst", "/ekfirst", "/ekdata", "/ekdata"],
            _commandsRun.Take(9));
        Assert.Equal(FakeConfigWindow.SettingsTab, cfg.Tab);
        Assert.False(_config.DeveloperMode);
    }

    [Fact]
    public async Task Commands_EkOpensAnotherWindowInsteadOfHome_Fails()
    {
        MainWindow();
        Task<bool> Old(string command)
        {
            if (command != "/ek") return Process(command);
            _commandsRun.Add(command);
            _windows[OwnedWindowIds.EngineStorage].Open = !_windows[OwnedWindowIds.EngineStorage].Open;
            return Task.FromResult(true);
        }

        var r = await RunPart("commands", process: Old);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"/ek did not open {OwnedWindowIds.Config}", r.Detail);
    }

    [Fact]
    public async Task Commands_EkConfigOnHomeClosesInsteadOfSwitching_Fails()
    {
        var cfg = MainWindow();
        Task<bool> Toggle(string command)
        {
            if (command != "/ekconfig") return Process(command);
            _commandsRun.Add(command);
            _windows[OwnedWindowIds.Config].Open = false;
            return Task.FromResult(true);
        }

        var r = await RunPart("commands", process: Toggle);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("/ekconfig on the open main window closed it instead of showing the Settings overview", r.Detail);
        Assert.Equal(FakeConfigWindow.HomeTab, cfg.Tab);
    }

    [Fact]
    public async Task Commands_EkConfigKeepsTheLastSettingsPage_FailsNamingTheMissingOverview()
    {
        var cfg = MainWindow();
        Task<bool> KeepPage(string command)
        {
            if (command != "/ekconfig" || !_windows[OwnedWindowIds.Config].Open) return Process(command);
            _commandsRun.Add(command);
            cfg.Tab = FakeConfigWindow.SettingsTab;
            cfg.Page = SettingsPageView.Reset;
            return Task.FromResult(true);
        }

        var r = await RunPart("commands", process: KeepPage);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("/ekconfig on Home: the Settings overview does not show the section 'Dialogue'", r.Detail);
    }

    [Fact]
    public async Task Commands_HomeDialogueBoxDoesNotFollowTheToggle_Fails()
    {
        MainWindow().HomeDialogueStale = true;
        var before = _config.VoiceDialogue;

        var r = await RunPart("commands");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal(before, _config.VoiceDialogue);
        Assert.StartsWith($"/ekttalk set dialogue {(before ? "off" : "on")} but Home's Dialogue box does not show {(before ? "off" : "on")}", r.Detail);
    }

    [Fact]
    public async Task Commands_ToggleWithoutEffect_AndWindowThatStaysShut_Fail()
    {
        MainWindow();
        Task<bool> Broken(string command) =>
            command is "/ektchat" or "/ekdata" ? Task.FromResult(true) : Process(command);

        var r = await RunPart("commands", process: Broken);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("/ektchat did not flip", r.Detail);
        Assert.Contains($"/ekdata did not open {OwnedWindowIds.GameDataTools}", r.Detail);
    }

    // ── lang ───────────────────────────────────────────────────────────────

    /// <summary>The main window in the shown language with the seeded characters and a TTS model dropdown of two engines.</summary>
    private FakeConfigWindow LangWindows()
    {
        SeededCharacters();
        var cfg = _cfg!;
        cfg.Localized = true;
        _ek.Setup(e => e.AvailableEngines).Returns(new List<TtsEngineInfo>
        {
            new() { Id = "omnivoice", Name = "OmniVoice" }, new() { Id = "xtts", Name = "XTTS" },
        });
        var open = false;
        var config = _windows[OwnedWindowIds.Config];
        config.Steps["dropdown:engine:open"] = () => open = true;
        config.Steps["dropdown:engine:close"] = () => open = false;
        cfg.EngineDropDownTexts = () =>
        {
            var engines = TtsEngineAvailability.ForConfig(_ek.Object.AvailableEngines, _config.EchokrauTts, null, null,
                listUnavailable: true, Echokraut.Localization.Loc.S);
            var selected = TtsEngineAvailability.LabelFor(engines, _config.EchokrauTts.TtsBackendArg);
            return open ? [selected, .. engines.Select(e => e.Label)] : [selected];
        };
        return cfg;
    }

    private static readonly string LongName = E2eListSeed.CharacterName(2);

    [Fact]
    public async Task Lang_EveryLanguageUncutAndApart_ClientLanguageIncluded_Pass()
    {
        var cfg = LangWindows();
        // A name the row shortens is data: named in the detail, no finding.
        cfg.Adjust = t => t.Text == LongName ? t with { Text = "Echokraut Selftest 0...", Ellipsis = true } : t;

        var r = await RunPart("lang", Seeded("lang"));

        Assert.True(r.Outcome == SelfTestOutcome.Pass, r.Detail);
        Assert.Matches(@"English \d+ texts, nothing cut or overlapping, 'Local instance' next to 'Backend: online'", r.Detail);
        Assert.Matches(@"French \d+ texts, nothing cut or overlapping, '[^']+' next to 'Backend : en ligne'", r.Detail);
        Assert.Matches(@"Japanese \d+ texts, nothing cut or overlapping, '[^']+' next to 'バックエンド: オンライン'", r.Detail);
        Assert.Matches(@"German \d+ texts, nothing cut or overlapping, 'Lokale Instanz' next to 'Backend: online'", r.Detail);
        Assert.EndsWith("Shortened, not judged: 'Echokraut Selftest 0...'.", r.Detail);
        Assert.Equal(4, cfg.StepsRun.Count(s => s == NativeConfigWindow.DeveloperTabStep));
        Assert.Equal(4, cfg.StepsRun.Count(s => s == NativeConfigWindow.CharactersTabStep));
        Assert.Equal(ClientLanguage.English, Echokraut.Localization.Loc.Language);
        Assert.False(_config.DeveloperMode);
    }

    [Fact]
    public async Task Lang_EnglishLabels_FailEveryOtherLanguage_NotTheClients()
    {
        LangWindows().Localized = false;

        var r = await RunPart("lang", Seeded("lang"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        foreach (var lang in new[] { "French", "Japanese", "German" })
            Assert.Contains($"{lang}: ", r.Detail);
        Assert.DoesNotContain("English: ", r.Detail);
        // Each tab the round visits shows up as untranslated.
        Assert.Contains("What is voiced", r.Detail);
        Assert.Contains("Generate all missing", r.Detail);
        Assert.Contains("Delete saved", r.Detail);
        Assert.Contains("Clear logs", r.Detail);
    }

    [Fact]
    public async Task Lang_LabelCutOnlyInTheClientLanguage_Fails()
    {
        using var client = Echokraut.Localization.Loc.Override(ClientLanguage.German);
        _language = ClientLanguage.German;
        var label = Echokraut.Localization.Loc.S("Clear logs");
        LangWindows().Adjust = t => t.Text == label ? t with { DrawWidth = 400 } : t;

        var r = await RunPart("lang", Seeded("lang"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"German: Developer: '{label}' cut off (400 px text in 300 px).", r.Detail);
    }

    [Fact]
    public async Task Lang_EmptyCharactersList_FailsInEveryLanguage()
    {
        LangWindows().Characters.Npcs = [];

        var r = await RunPart("lang", Seeded("lang"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        foreach (var lang in new[] { "English", "French", "Japanese", "German" })
            Assert.Contains($"{lang}: the Characters list shows no row", r.Detail);
    }

    [Fact]
    public async Task Lang_LabelCutOnlyWithAdvancedOpen_Fails_AndAdvancedIsClosedAgain()
    {
        var cfg = LangWindows();
        cfg.Adjust = t => t.Text == "Delete saved" && cfg.Characters.Advanced ? t with { Text = "Delete sa...", Ellipsis = true } : t;

        var r = await RunPart("lang", Seeded("lang"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("English: Characters page, Advanced open: 'Delete sa...' shortened from 'Delete saved'.", r.Detail);
        Assert.False(cfg.Characters.Advanced);
    }

    [Fact]
    public async Task Lang_HeaderStatusShortenedInFrench_Fails()
    {
        LangWindows().Adjust = t => t.Text == "Backend : en ligne" ? t with { Text = "Backend : en li...", Ellipsis = true } : t;

        var r = await RunPart("lang", Seeded("lang"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("French: Engine tab: 'Backend : en li...' next to ", r.Detail);
        Assert.DoesNotContain("English: ", r.Detail);
    }

    [Theory]
    [InlineData("Quests", "Characters list")]
    [InlineData("Voice this character", "Characters page")]
    public async Task Lang_TextsDrawnOverEachOther_Fail(string label, string where)
    {
        LangWindows().Adjust = t => t.Text == label ? t with { ScreenY = t.ScreenY - 15, NodeHeight = 18 } : t with { NodeHeight = 18 };

        var r = await RunPart("lang", Seeded("lang"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"English: {where}: '", r.Detail);
        Assert.Contains($"overlaps '{label}'", r.Detail);
    }

    [Fact]
    public async Task Alias_Missing_FailsAndNamesIt()
    {
        var r = await RunPart("alias");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("/echokraut is not registered", r.Detail);

        _registered.Add(UiStage.Alias);
        Assert.Equal(SelfTestOutcome.Pass, (await RunPart("alias")).Outcome);
    }

    // ── Backend tab ────────────────────────────────────────────────────────

    private bool _advancedExpanded;
    private int _foldOpens;
    private const string CacheOption = "Reuse identical lines for a few minutes (restarts local instance)";

    /// <summary>
    /// The Engine tab: the "Local instance" header, <paramref name="block"/> (per opening, 1-based) outside the fold, the
    /// Advanced toggle and with the fold open the response cache; the fold steps set it, every open of the closed window
    /// collapses it unless <paramref name="foldSurvivesReopen"/>.
    /// </summary>
    private void BackendTab(Func<int, List<string>> block, bool foldSurvivesReopen = false)
    {
        var config = _windows[OwnedWindowIds.Config];
        var openings = 0;
        void Render() => config.Texts =
            ["Local instance", .. block(openings), $"{(_advancedExpanded ? "[-]" : "[+]")} Advanced", .. _advancedExpanded ? [CacheOption] : Array.Empty<string>()];
        config.OnOpen = () =>
        {
            openings++;
            if (!foldSurvivesReopen) _advancedExpanded = false;
            Render();
        };
        config.Steps[NativeConfigWindow.EngineTabStep] = Render;
        config.Steps[E2eBackendTab.AdvancedOpenStep] = () => { _foldOpens++; _advancedExpanded = true; Render(); };
        config.Steps[E2eBackendTab.AdvancedCloseStep] = () => { _advancedExpanded = false; Render(); };
    }

    private static string[] StartStopRow() =>
        [Echokraut.Localization.Loc.S("Running"), Echokraut.Localization.Loc.S("Stop"), Echokraut.Localization.Loc.S("Engines and disk space...")];

    [Fact]
    public async Task BackendReopen_FoldOpenedBeforeTheClose_CollapsedAfterTheReopen_SameLabels_Pass()
    {
        BackendTab(_ => ["Reinstall", "Start", "Engine", .. StartStopRow()]);

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("Advanced fold opened before the close and collapsed again after the reopen, none of its options shown", r.Detail);
        Assert.Equal(1, _foldOpens);
        Assert.False(_advancedExpanded);
    }

    [Fact]
    public async Task BackendReopen_FoldStillOpenAfterTheReopen_FailsNamingTheToggleAndTheOption()
    {
        BackendTab(_ => ["Reinstall", .. StartStopRow()], foldSurvivesReopen: true);

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("after close + reopen gained '" + CacheOption + "'; after close + reopen: Advanced fold expanded, expected collapsed; " +
                          $"after close + reopen: '{CacheOption}' shown with the Advanced fold collapsed (", r.Detail);
    }

    [Fact]
    public async Task BackendReopen_EngineDropdownCaptionLost_FailsEvenThoughTheTabLabelReadsTheSame()
    {
        var config = _windows[OwnedWindowIds.Config];
        var openings = 0;
        config.OnOpen = () => openings++;
        config.Steps[NativeConfigWindow.EngineTabStep] = () => { };
        config.Steps[E2eBackendTab.AdvancedOpenStep] = () => _advancedExpanded = true;
        config.Items = () =>
        {
            List<string> block = ["Reinstall", .. StartStopRow()];
            if (openings == 1) block.Insert(1, "Engine");
            return
            [
                new OwnedWindowText("Home", 80, 40, false, 0, 30),
                new OwnedWindowText("Engine", 80, 40, false, 90, 30),
                new OwnedWindowText("Local instance", 300, 200, false, 0, 80),
                .. block.Select((t, i) => new OwnedWindowText(t, 300, 100, false, 0, 110 + i * 24)),
                new OwnedWindowText("[+] Advanced", 300, 100, false, 0, 300),
            ];
        };

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("after close + reopen lost 'Engine'", r.Detail);
    }

    [Fact]
    public async Task BackendReopen_LabelLostAfterTheReopen_Fails()
    {
        BackendTab(n => n == 1 ? ["Reinstall", "Start", .. StartStopRow()] : ["Reinstall", .. StartStopRow()]);

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("after close + reopen lost 'Start'", r.Detail);
    }

    [Fact]
    public async Task BackendReopen_StartStopRowHiddenOnBothOpenings_Fails()
    {
        BackendTab(_ => ["Reinstall", "Engine"]);

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("start button not shown (none of 'Start', 'Starting...', 'Running')", r.Detail);
        Assert.Contains("stop button 'Stop' not shown", r.Detail);
        Assert.Contains("engine storage button 'Engines and disk space...' not shown", r.Detail);
    }

    [Theory]
    [InlineData("Start")]
    [InlineData("Starting...")]
    [InlineData("Running")]
    public async Task BackendReopen_EachStartButtonState_Pass(string startLabel)
    {
        BackendTab(_ => ["Reinstall", startLabel, "Stop", "Engines and disk space..."]);

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
    }

    [Fact]
    public async Task BackendReopen_StorageButtonShownWithoutLocalInstall_Fails()
    {
        _config.EchokrauTts.LocalInstall = false;
        BackendTab(_ => ["Install", "Start", "Stop", "Engines and disk space..."]);

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("engine storage button 'Engines and disk space...' shown without a local install", r.Detail);
    }

    [Fact]
    public async Task BackendReopen_NoLocalInstallWithoutStorageButton_Pass()
    {
        _config.EchokrauTts.LocalInstall = false;
        BackendTab(_ => ["Install", "Start", "Stop"]);

        var r = await RunPart("backend-reopen");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
    }

    private static OwnedWindowState EngineTab(params string[] texts) =>
        new(OwnedWindowIds.Config, true, true, default, default, default,
            texts.Select((t, i) => new OwnedWindowText(t, 300, 50, false, 0, i * 24)).ToList());

    private static readonly string[] LocalBlock = ["Local instance", "Reinstall", .. StartStopRow()];

    [Fact]
    public void SectionProblems_FoldOpen_OnlyTheEnginesOptions_IsEmpty()
    {
        _config.EchokrauTts.TtsEngine = "omnivoice";

        var problems = Stage("x.dll").SectionProblems(EngineTab([.. LocalBlock, "[-] Advanced", CacheOption, "OmniVoice: diffusion steps"]), foldOpen: true);

        Assert.Empty(problems);
    }

    [Fact]
    public void SectionProblems_FoldOpen_ForeignOptionShown_AndOwnOptionMissing_BothNamed()
    {
        _config.EchokrauTts.TtsEngine = "omnivoice";

        var problems = Stage("x.dll").SectionProblems(EngineTab([.. LocalBlock, "[-] Advanced", "Pocket TTS: model size"]), foldOpen: true);

        Assert.Equal(["'Pocket TTS: model size' shown for engine omnivoice", "'OmniVoice: diffusion steps' missing for engine omnivoice"], problems);
    }

    [Fact]
    public void SectionProblems_FoldCollapsed_AFoldOptionShown_Named()
    {
        var problems = Stage("x.dll").SectionProblems(EngineTab([.. LocalBlock, "[+] Advanced", "OmniVoice: diffusion steps"]), foldOpen: false);

        Assert.Equal(["'OmniVoice: diffusion steps' shown with the Advanced fold collapsed"], problems);
    }

    [Theory]
    [InlineData(true, "[+] Advanced", "Advanced fold collapsed, expected expanded")]
    [InlineData(false, "[-] Advanced", "Advanced fold expanded, expected collapsed")]
    [InlineData(true, "Advanced", "Advanced toggle '[-] Advanced' not shown")]
    [InlineData(false, "Advanced", "Advanced toggle '[+] Advanced' not shown")]
    public void SectionProblems_ToggleNotInTheExpectedState_Named(bool foldOpen, string toggle, string expected)
    {
        var problems = Stage("x.dll").SectionProblems(EngineTab([.. LocalBlock, toggle]), foldOpen);

        Assert.Equal([expected], problems);
    }

    [Fact]
    public void SectionProblems_RemoteHeaderInLocalMode_Named()
    {
        var problems = Stage("x.dll").SectionProblems(EngineTab([.. LocalBlock, "[+] Advanced", "Remote connection"]), foldOpen: false);

        Assert.Equal(["remote header 'Remote connection' shown in Local mode"], problems);
    }

    [Fact]
    public void SectionProblems_LocalHeaderMissing_OnlyThat()
    {
        var problems = Stage("x.dll").SectionProblems(EngineTab("Reinstall", "[+] Advanced"), foldOpen: false);

        Assert.Equal(["local header 'Local instance' not shown"], problems);
    }

    [Fact]
    public void SectionProblems_RemoteMode_NotJudged()
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;

        Assert.Empty(Stage("x.dll").SectionProblems(EngineTab("Remote connection"), foldOpen: true));
    }

    // ── engine choice ──────────────────────────────────────────────────────

    private static LogMessage InstanceTypeLine(string text) => new()
    {
        Type = Echotools.Logging.Enums.LogType.Info, Method = "SwitchInstanceTypeAsync", Message = text,
        EventId = new EchoEventId(0, Echotools.Logging.Enums.TextSource.Backend),
    };

    [Fact]
    public async Task EngineChoice_EchokrauTtsRun_PlainLine_SelectedModeClickDispatchesNothing_ConfirmSkippedWithTheReason_Pass()
    {
        var cfg = MainWindow();
        var clicks = 0;
        cfg.SelectedModeClicked = () => clicks++;

        var r = await RunPart("engine-choice");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal("plain line 'Engine: EchokrauTTS'; only the selected mode 'Local TTS' is gold; a click on the selected mode button (Local) dispatched nothing; " +
                     UiStage.EnginePageConfirmSkipped + ".", r.Detail);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public async Task EngineChoice_GoldOnAModeThatIsNotSelected_Fails()
    {
        MainWindow().Adjust = t => t.Text == "Remote Server" ? t with { Color = EngineChoiceView.SelectedTextRgba } : t;

        var r = await RunPart("engine-choice");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("mode buttons: 'Remote Server' is gold.", r.Detail);
    }

    [Fact]
    public async Task EngineChoice_HostWithoutLocalHosting_LocalGreyedForGoodIsNoFinding_Pass()
    {
        _platform = TestHost.MacOs;
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;
        MainWindow().LocalHosting = false;

        var r = await RunPart("engine-choice");

        Assert.True(r.Outcome == SelfTestOutcome.Pass, r.Detail);
        Assert.Contains("only the selected mode 'Remote Server' is gold", r.Detail);
    }

    [Fact]
    public async Task EngineChoice_SelectedModeClickWritesASwitchLine_Fails()
    {
        var cfg = MainWindow();
        // An older line of the other engine was there before the click and does not count.
        _backendLog.Add(InstanceTypeLine("EchokrauTTS instance type: Remote"));
        cfg.SelectedModeClicked = () => _backendLog.Add(InstanceTypeLine("EchokrauTTS instance type: Local"));

        var r = await RunPart("engine-choice");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("a click on the selected mode button (Local) dispatched a switch (1 new 'EchokrauTTS instance type:' Backend log line(s)).", r.Detail);
    }

    [Fact]
    public async Task EngineChoice_SelectorShownAlthoughOnlyEchokrauTtsIsOffered_FailsNamingEachSign()
    {
        MainWindow().SelectorAlways = true;

        var r = await RunPart("engine-choice");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("engine selector offered as a dropdown although only EchokrauTTS is offered; plain engine line 'Engine: EchokrauTTS' " +
                     "not shown; selector label 'EchokrauTTS' shown although only EchokrauTTS is offered.", r.Detail);
    }

    [Fact]
    public async Task EngineChoice_AllTalkRun_SelectorShown_PickAsksFirst_CancelKeepsAllTalk_Pass()
    {
        _config.BackendSelection = TTSBackends.Alltalk;
        _config.Alltalk.InstanceType = AlltalkInstanceType.Remote;
        var confirm = _windows.Windows[NativeConfigWindow.EngineSwitchConfirmId] = new FakeWindows.Window
        {
            Texts = ["Switch from AllTalk to EchokrauTTS?", "Switch", "Cancel"],
        };
        var cfg = MainWindow();
        cfg.EngineRequested = () => confirm.Open = true;

        var r = await RunPart("engine-choice");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal("engine selector dropdown (AllTalk is the engine); only the selected mode 'Remote Server' is gold; a click on the selected mode button (Remote) dispatched nothing; " +
                     "the EchokrauTTS pick asks first and Cancel keeps AllTalk.", r.Detail);
        Assert.Equal(TTSBackends.Alltalk, _config.BackendSelection);
        Assert.False(confirm.Open);
    }

    [Fact]
    public async Task EngineChoice_AllTalkRun_PickOpensNoConfirm_Fails()
    {
        _config.BackendSelection = TTSBackends.Alltalk;
        _windows.Windows[NativeConfigWindow.EngineSwitchConfirmId] = new FakeWindows.Window();
        MainWindow();

        var r = await RunPart("engine-choice");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("action:engine-request:echokrautts opened no engine switch confirm within 0 s.", r.Detail);
    }

    // ── wizard ─────────────────────────────────────────────────────────────

    private int _wizardAsks;
    private int _wizardSwitches;
    private bool _wizardRowAlways;
    private bool _wizardAskSwitchesAtOnce;

    /// <summary>
    /// The wizard: step 0's engine label and row only while AllTalk is the engine (as <see cref="EngineChoiceView"/> decides),
    /// the EchokrauTTS button's action opening the switch confirm, its Switch action calling <c>ChooseEngine</c>; the fault
    /// fields break one rule each.
    /// </summary>
    private void Wizard()
    {
        var w = _windows[OwnedWindowIds.FirstTime];
        var confirm = _windows.Windows[NativeFirstTimeWindow.EngineSwitchConfirmId] = new FakeWindows.Window
        {
            Texts = ["Switch from AllTalk to EchokrauTTS?", "After the switch, AllTalk can no longer be selected as the engine.", "Switch", "Cancel"],
        };
        var results = new List<string>();
        w.Items = () =>
        {
            List<string> texts = ["Welcome to Echokraut!"];
            if (_wizardRowAlways || EngineChoiceView.SelectorShown(_config.BackendSelection))
                texts.AddRange(["Choose your TTS engine:", "AllTalk", "EchokrauTTS"]);
            texts.AddRange(["Remote Server", "Test", "Engine: EchokrauTTS", .. results]);
            return texts.Select((t, i) => new OwnedWindowText(t, 300, 50, false, 0, i * 24)).ToList();
        };
        w.Steps["back"] = _wizard.Back;
        w.Steps["test-connection"] = () => results.Add(_wizard.TestConnectionAsync().GetAwaiter().GetResult().Message);
        w.Actions[OwnedWindowActions.WizardEngineEchokrauTts] = () =>
        {
            if (_wizard.Step != 0 || _config.BackendSelection != TTSBackends.Alltalk) return false;
            _wizardAsks++;
            if (_wizardAskSwitchesAtOnce) _wizard.ChooseEngine(TTSBackends.EchokrauTTS);
            confirm.Open = true;
            return true;
        };
        w.Actions[OwnedWindowActions.WizardEngineSwitchConfirm] = () =>
        {
            if (!confirm.Open) return false;
            confirm.Open = false;
            _wizardSwitches++;
            _wizard.ChooseEngine(TTSBackends.EchokrauTTS);
            return true;
        };
    }

    [Fact]
    public async Task Wizard_FailedConnectionTest_FailsAndPutsTheModeBack()
    {
        Wizard();
        _backend.Setup(b => b.CheckReady(It.IsAny<EKEventId>())).ReturnsAsync("refused");

        var r = await RunPart("wizard");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("test connection: Error: refused.", r.Detail);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
        Assert.False(_config.FirstTime);
        Assert.False(_windows[OwnedWindowIds.FirstTime].Open);
    }

    [Fact]
    public async Task Wizard_EchokrauTtsConfig_NoEngineRow_ConfirmCancelThenSwitch_ReachesTheSummary_EngineAndModeBack()
    {
        Wizard();
        _backend.Setup(b => b.CheckReady(It.IsAny<EKEventId>())).ReturnsAsync("Ready");

        var r = await RunPart("wizard");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.StartsWith("Step 0 shows no engine row (only EchokrauTTS offered); with AllTalk set (config only) the EchokrauTTS button asks first", r.Detail);
        Assert.Equal(2, _wizardAsks);
        Assert.Equal(1, _wizardSwitches);
        Assert.False(_windows[NativeFirstTimeWindow.EngineSwitchConfirmId].Open);
        Assert.Equal(TTSBackends.EchokrauTTS, _config.BackendSelection);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
    }

    [Fact]
    public async Task Wizard_StartsOnAllTalk_EngineRowShown_AllTalkRestoredAfterwards()
    {
        _config.BackendSelection = TTSBackends.Alltalk;
        Wizard();
        _backend.Setup(b => b.CheckReady(It.IsAny<EKEventId>())).ReturnsAsync("Ready");

        var r = await RunPart("wizard");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.StartsWith("Step 0 offers both engines;", r.Detail);
        Assert.Equal(TTSBackends.Alltalk, _config.BackendSelection);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
    }

    [Fact]
    public async Task Wizard_EngineRowOnAnEchokrauTtsConfig_FailsNamingEachText()
    {
        _wizardRowAlways = true;
        Wizard();
        _backend.Setup(b => b.CheckReady(It.IsAny<EKEventId>())).ReturnsAsync("Ready");

        var r = await RunPart("wizard");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("step 0 with EchokrauTTS: 'Choose your TTS engine:' shown although only EchokrauTTS is offered; " +
                          "step 0 with EchokrauTTS: 'AllTalk' shown although only EchokrauTTS is offered; " +
                          "step 0 with EchokrauTTS: 'EchokrauTTS' shown although only EchokrauTTS is offered; " +
                          "step 0 after the switch: 'Choose your TTS engine:' shown although only EchokrauTTS is offered", r.Detail);
    }

    [Fact]
    public async Task Wizard_EngineSwitchesBeforeTheAnswer_CancelFails_EngineStillPutBack()
    {
        _wizardAskSwitchesAtOnce = true;
        Wizard();
        _backend.Setup(b => b.CheckReady(It.IsAny<EKEventId>())).ReturnsAsync("Ready");

        var r = await RunPart("wizard");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("Cancel of the engine switch confirm left EchokrauTTS, not AllTalk; " +
                          "action:wizard-engine:echokrautts: step action:wizard-engine:echokrautts refused.", r.Detail);
        Assert.Equal(TTSBackends.EchokrauTTS, _config.BackendSelection);
        Assert.False(_windows[NativeFirstTimeWindow.EngineSwitchConfirmId].Open);
    }

    // ── clamp ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Clamp_WindowThatCanBePushedOff_FailsWithItsId()
    {
        _windows[OwnedWindowIds.GameDataTools].Clamps = false;

        var r = await RunPart("clamp");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains(OwnedWindowIds.GameDataTools, r.Detail);
        Assert.DoesNotContain(OwnedWindowIds.Config + " at", r.Detail);
        // Each window goes back where it was.
        Assert.Equal(new Vector2(100, 100), _windows[OwnedWindowIds.Config].Position);
    }

    [Fact]
    public async Task Clamp_AllClamped_Pass()
    {
        Assert.Equal(SelfTestOutcome.Pass, (await RunPart("clamp")).Outcome);
    }

    // ── sweep + loc ────────────────────────────────────────────────────────

    [Fact]
    public async Task Sweep_StepFreezesTheGame_Fails_NamingTheTimeOfTheFrame()
    {
        var game = new FreezingGame();
        _frames = game.Frames;
        var frozen = false;
        _windows[OwnedWindowIds.Config].OnOpen = () =>
        {
            if (frozen) return;
            frozen = true;
            game.Freeze();
        };

        var r = await RunPart("sweep");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("a step " + FreezingGame.FreezeText, r.Detail);
    }

    [Fact]
    public async Task Sweep_StepThatClosesItsWindow_FailsAndLocSeesItsTexts()
    {
        var config = _windows[OwnedWindowIds.Config];
        config.Texts = ["General", "Logs"];
        config.Steps["tab:developer"] = () => { };
        config.Steps["tab:x"] = () => config.Open = false;
        _windows[OwnedWindowIds.GameDataTools].Steps["dropdown:a:open"] = () => { };
        _language = ClientLanguage.German;
        var state = OnlyPart("sweep");
        state.StageResults.RemoveAll(r => r.Id == UiStage.PartId("loc"));

        var sweep = await RunPart("sweep", state);
        var loc = state.ResultOf(UiStage.PartId("loc"))!;

        Assert.Equal(SelfTestOutcome.Fail, sweep.Outcome);
        Assert.Contains($"{OwnedWindowIds.Config} closed after tab:x", sweep.Detail);
        Assert.Equal(SelfTestOutcome.Fail, loc.Outcome);
        Assert.Contains("'General' (translation 'Allgemein' not used)", loc.Detail);
    }

    [Fact]
    public async Task Sweep_GameVoiceCharacters_ItsFirstRowOpensTheDetail_WhichIsSweptAndClosed()
    {
        _windows[OwnedWindowIds.Config].Steps["tab:developer"] = () => { };
        _windows[OwnedWindowIds.GameDataTools].Steps["dropdown:a:open"] = () => { };
        var list = _windows[OwnedWindowIds.GameVoiceCharacters];
        var detail = _windows[OwnedWindowIds.GameVoiceCharacterDetail];
        var characters = list.List("characters", 30, 12);
        list.Steps["detail:characters:open-first"] = () => detail.Open = true;
        var tokens = detail.List("tokens", 40, 10);
        detail.Steps["tab:tokens"] = () => { };
        _windows[OwnedWindowIds.EngineStorage].Steps["refresh"] = () => { };
        var state = OnlyPart("sweep");

        var sweep = await RunPart("sweep", state);

        Assert.Equal(SelfTestOutcome.Pass, sweep.Outcome);
        // 3 windows with one step each, list end/start + open-first, detail end/start + tab; then both closed.
        Assert.StartsWith("9 steps over 4 windows + details", sweep.Detail);
        Assert.Equal((0, 0), (characters.First, tokens.First));
        Assert.False(list.Open);
        Assert.False(detail.Open);
    }

    // Run 20261205: the Logs tab showed EchokrauTtsBackend's log message "Done", the English key of "Fertig".
    [Fact]
    public async Task Sweep_LogRowEqualToAnEnglishKey_IsNoFallbackForPartLoc()
    {
        var config = _windows[OwnedWindowIds.Config];
        config.Items = () =>
        [
            new OwnedWindowText("Allgemein", 300, 50, false, 0, 0),
            new OwnedWindowText("Done", 300, 50, false, 0, 24, Verbatim: true),
        ];
        config.Steps["tab:developer"] = () => { };
        _language = ClientLanguage.German;
        var state = OnlyPart("sweep");
        state.StageResults.RemoveAll(r => r.Id == UiStage.PartId("loc"));

        await RunPart("sweep", state);
        var loc = state.ResultOf(UiStage.PartId("loc"))!;

        Assert.Equal(SelfTestOutcome.Pass, loc.Outcome);
    }

    [Fact]
    public async Task Loc_EnglishClient_Skips()
    {
        Assert.Equal(SelfTestOutcome.Skipped, (await RunPart("loc")).Outcome);
    }

    // ── changelog ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Changelog_Start_ArmsThePreviousVersionAndTouches_NoReload_PutsItBack()
    {
        var state = OnlyPart("changelog");

        var r = await RunPart("changelog", state);

        Assert.True(_touched);
        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("No reload", r.Detail);
        Assert.Equal(Version, _config.LastSeenChangelogVersion);
        Assert.DoesNotContain(UiStage.ChangelogMark, state.Marks.Keys);
    }

    [Fact]
    public async Task Changelog_AfterFirstReload_ReadsIt_MovesTheMarkerAndReloadsAgain()
    {
        var state = OnlyPart("changelog");
        state.Marks[UiStage.ChangelogMark] = "armed";
        state.Marks[UiStage.ChangelogLastSeenMark] = Version;
        _config.LastSeenChangelogVersion = "0.19.3.2";
        var popup = _windows[OwnedWindowIds.Changelog];
        popup.Open = true;
        popup.Texts = ["What's New", $"Echokraut {Version}"];
        popup.Steps["read"] = () => { _changelog.MarkAllSeen(); popup.Open = false; };

        var r = await RunPart("changelog", state);

        Assert.True(_touched);
        Assert.Equal(Version, _config.LastSeenChangelogVersion);
        Assert.False(popup.Open);
        // Only the missing reload fails it: title, version, the one unseen entry and "read" were all right.
        Assert.DoesNotContain("First reload", r.Detail);
    }

    private static E2eState AfterSecondReload(string firstProblems = "")
    {
        var state = OnlyPart("changelog");
        state.Marks[UiStage.ChangelogMark] = "read";
        state.Marks["ui-changelog-problems"] = firstProblems;
        state.Marks[UiStage.ChangelogLastSeenMark] = Version;
        return state;
    }

    [Fact]
    public async Task Changelog_AfterSecondReload_NothingOpens_Pass_MarksGone()
    {
        var state = AfterSecondReload();

        var r = await RunPart("changelog", state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.DoesNotContain(UiStage.ChangelogMark, state.Marks.Keys);
        Assert.False(_touched);
    }

    [Fact]
    public async Task Changelog_AfterSecondReload_PopupAgain_OrEarlierProblem_Fail()
    {
        _windows[OwnedWindowIds.Changelog].Open = true;

        var r = await RunPart("changelog", AfterSecondReload("version 'Echokraut 0.19.3.3' not in the title bar"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("not in the title bar", r.Detail);
        Assert.Contains($"{OwnedWindowIds.Changelog} opened again", r.Detail);
    }

    // ── OmniVoice steps (R2b) ──────────────────────────────────────────────

    private readonly RemoteUrlsData _urls = new() { InstallerVersion = "ELI-1.3.4.0" };
    private int? _active = 16;
    private bool _stepsOpen;
    private bool _engineOpen;
    private bool _scrolledToEnd;
    private int _shownOptions = 3;
    private Func<string, OwnedWindowText, OwnedWindowText> _tweak = (_, t) => t;

    /// <summary>The wizard's Advanced fold (the Backend tab's is <see cref="_advancedExpanded"/>).</summary>
    private bool _wizardFold;
    /// <summary>The window ignores the stage's fold open step (only a dropdown's own navigate opens it).</summary>
    private bool _configFoldStepIgnored;
    private bool _wizardFoldStepIgnored;

    /// <summary>Engine omnivoice running with <see cref="_active"/> steps; catalog omnivoice first, then xtts.</summary>
    private void OmniVoice()
    {
        _config.EchokrauTts.TtsEngine = "omnivoice";
        _config.EchokrauTts.OmniVoiceSteps = 16;
        _config.InstalledInstallerVersion = "ELI-1.3.4.0";
        _remoteUrls.Setup(r => r.Urls).Returns(_urls);
        _ek.Setup(e => e.InstanceRunning).Returns(() => _active != null);
        _ek.Setup(e => e.ActiveOmniVoiceSteps).Returns(() => _active);
        _ek.Setup(e => e.AvailableEngines).Returns(new List<TtsEngineInfo>
        {
            new() { Id = "omnivoice", Name = "OmniVoice" }, new() { Id = "xtts", Name = "XTTS" },
        });
        var config = _windows[OwnedWindowIds.Config];
        config.OnOpen = () => _advancedExpanded = false;
        config.Steps[NativeConfigWindow.EngineTabStep] = () => { };
        config.Steps[E2eBackendTab.AdvancedOpenStep] = () => _advancedExpanded |= !_configFoldStepIgnored;
        config.Steps[E2eBackendTab.AdvancedCloseStep] = () => _advancedExpanded = false;
        config.Steps[NativeConfigWindow.EngineScrollEndStep] = () => _scrolledToEnd = true;
        config.Steps[NativeConfigWindow.EngineScrollStartStep] = () => _scrolledToEnd = false;
        // A fold dropdown's navigate opens the fold, as the builder's sweep case does.
        config.Steps["dropdown:omnivoice-steps:open"] = () => _stepsOpen = _advancedExpanded = true;
        config.Steps["dropdown:omnivoice-steps:close"] = () => _stepsOpen = false;
        config.Steps["dropdown:engine:open"] = () => _engineOpen = true;
        config.Steps["dropdown:engine:close"] = () => _engineOpen = false;
        config.Items = () => Rows(backendTab: true, local: true, _advancedExpanded);
        var wizard = _windows[OwnedWindowIds.FirstTime];
        wizard.OnOpen = () => _wizardFold = false;
        wizard.Steps[E2eBackendTab.AdvancedOpenStep] = () => _wizardFold |= !_wizardFoldStepIgnored;
        wizard.Steps[E2eBackendTab.AdvancedCloseStep] = () => _wizardFold = false;
        wizard.Steps[NativeFirstTimeWindow.ScrollEndStep] = () => _scrolledToEnd = true;
        wizard.Steps[NativeFirstTimeWindow.ScrollStartStep] = () => _scrolledToEnd = false;
        wizard.Steps["dropdown:omnivoice-steps:open"] = () => _stepsOpen = _wizardFold = true;
        wizard.Steps["dropdown:omnivoice-steps:close"] = () => _stepsOpen = false;
        wizard.Steps["dropdown:engine:open"] = () => _engineOpen = true;
        wizard.Steps["dropdown:engine:close"] = () => _engineOpen = false;
        wizard.Items = () => Rows(backendTab: false, _wizard.Step == 1 && _config.EchokrauTts.InstanceType == AlltalkInstanceType.Local, _wizardFold);
    }

    /// <summary>
    /// What the window draws, in the current plugin language, 24 px rows, everything inside the scroll area: the Backend
    /// tab's "Local instance" header, TTS model label, install and start/stop rows, the Advanced toggle, with the fold
    /// open the OmniVoice option group; opened lists last.
    /// </summary>
    private List<OwnedWindowText> Rows(bool backendTab, bool local, bool foldOpen)
    {
        var rows = new List<string>();
        if (local)
        {
            if (backendTab) rows.Add(Echokraut.Localization.Loc.S("Local instance"));
            var engines = TtsEngineAvailability.ForConfig(_ek.Object.AvailableEngines, _config.EchokrauTts, null, null,
                listUnavailable: backendTab, Echokraut.Localization.Loc.S);
            rows.Add(TtsEngineAvailability.LabelFor(engines, _config.EchokrauTts.TtsBackendArg));
            rows.Add(Echokraut.Localization.Loc.S("Reinstall"));
            rows.AddRange(StartStopRow());
            rows.Add(Echokraut.Windows.Native.NativeEchokrauTtsBuilder.LocalInstanceNodes.AdvancedToggleText(foldOpen));
            var options = OmniVoiceStepsText.Options(Echokraut.Localization.Loc.S);
            if (foldOpen)
            {
                rows.Add(Echokraut.Localization.Loc.S("OmniVoice: diffusion steps"));
                rows.Add(PocketOptionLabels.LabelOf(options, _config.EchokrauTts.OmniVoiceStepsEffective));
                var status = OmniVoiceStepsText.Status(_config.EchokrauTts.OmniVoiceStepsEffective, _active, _active != null,
                    _config.InstalledInstallerVersion, Echokraut.Localization.Loc.S);
                if (status.Length > 0) rows.Add(status);
            }
            if (_stepsOpen) rows.AddRange(options.Take(_shownOptions).Select(o => o.Label));
            if (_engineOpen) rows.AddRange(engines.Select(o => o.Label));
        }
        return rows.Select((text, i) => _tweak(text, new OwnedWindowText(text, 400, 120, false, 10, 100 + i * 24, 20, 20))).ToList();
    }

    [Fact]
    public async Task OmniVoiceSteps_AllShownInFull_PassInEveryLanguage_AndPutsEverythingBack()
    {
        OmniVoice();

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("English (client), French, Japanese", r.Detail);
        Assert.Contains("status 'Running with 16 diffusion steps'", r.Detail);
        Assert.False(_advancedExpanded);
        Assert.False(_wizardFold);
        Assert.False(_scrolledToEnd);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
        Assert.Equal(TTSBackends.EchokrauTTS, _config.BackendSelection);
        Assert.Equal(Dalamud.Game.ClientLanguage.English, Echokraut.Localization.Loc.Language);
    }

    // Run 20261204-184819: the French round's "Dialogue" (same word as the English key) failed part loc in a German client.
    [Fact]
    public async Task OmniVoiceSteps_TextsOfTheFrenchRound_DoNotCountAsEnglishInPartLoc()
    {
        OmniVoice();
        var wizard = _windows[OwnedWindowIds.FirstTime];
        var rows = wizard.Items!;
        wizard.Items = () => [.. rows(), new OwnedWindowText(Echokraut.Localization.Loc.S("Dialogue"), 200, 80, false, 600, 900, 20, 20)];
        _language = ClientLanguage.German;
        var state = OnlyPart("omnivoice-steps");
        state.StageResults.RemoveAll(r => r.Id == UiStage.PartId("loc"));

        using (Echokraut.Localization.Loc.Override(ClientLanguage.German))
            await RunPart("omnivoice-steps", state);
        var loc = state.ResultOf(UiStage.PartId("loc"))!;

        Assert.Equal(SelfTestOutcome.Pass, loc.Outcome);
    }

    [Fact]
    public async Task OmniVoiceSteps_StatusCutBelowTheScrollArea_FailsInBothWindows()
    {
        OmniVoice();
        _tweak = (text, t) => text.StartsWith("Running with", StringComparison.Ordinal) ? t with { InClip = false } : t;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("English (client): Backend tab: 'Running with 16 diffusion steps' at (10,", r.Detail);
        Assert.Contains("English (client): wizard: 'Running with 16 diffusion steps' at (10,", r.Detail);
    }

    // Run 20261214-102112: the status line appeared after the first scroll to the end; a second scroll showed it in full.
    [Fact]
    public async Task OmniVoiceSteps_WizardStatusBelowTheFirstScrollEnd_PassesAfterScrollingAgain()
    {
        OmniVoice();
        var wizardScrolls = 0;
        _windows[OwnedWindowIds.FirstTime].Steps[NativeFirstTimeWindow.ScrollEndStep] = () =>
        {
            _scrolledToEnd = true;
            wizardScrolls++;
        };
        _tweak = (text, t) => text.StartsWith("Running with", StringComparison.Ordinal) && wizardScrolls % 2 == 1
            ? t with { InClip = false } : t;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
    }

    [Fact]
    public async Task OmniVoiceSteps_TwoLineStatusInAOneLineNode_Fails()
    {
        OmniVoice();
        _tweak = (text, t) => text.StartsWith("Running with", StringComparison.Ordinal) ? t with { Wraps = true, DrawHeight = 40 } : t;

        var r = await RunPart("omnivoice-steps");

        Assert.Contains("'Running with 16 diffusion steps' cut off (40 px high text in 20 px)", r.Detail);
    }

    [Fact]
    public async Task OmniVoiceSteps_DropdownShowsOnlyTwoOptions_Fails()
    {
        OmniVoice();
        _shownOptions = 2;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("Backend tab steps dropdown: 2 of 3 options shown, missing '32 - slowest, marginally better'", r.Detail);
    }

    [Fact]
    public async Task OmniVoiceSteps_EngineNotRunning_ExpectsTheStatusLineHidden()
    {
        OmniVoice();
        _active = null;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("status line hidden", r.Detail);
    }

    [Fact]
    public async Task OmniVoiceSteps_OtherEngine_IsSkipped()
    {
        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Contains("active engine is xtts, not omnivoice", r.Detail);
    }

    [Fact]
    public async Task OmniVoiceSteps_FoldNotOpenedBeforeTheGroupIsRead_FailsInTheBackendTab()
    {
        OmniVoice();
        _configFoldStepIgnored = true;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("English (client): Backend tab: 'OmniVoice: diffusion steps' not shown; '16 - recommended' not shown; " +
                          "'Running with 16 diffusion steps' not shown;", r.Detail);
        Assert.DoesNotContain("wizard:", r.Detail);
    }

    [Fact]
    public async Task OmniVoiceSteps_WizardFoldNotOpenedBeforeTheGroupIsRead_FailsInTheWizard()
    {
        OmniVoice();
        _wizardFoldStepIgnored = true;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("English (client): wizard: 'OmniVoice: diffusion steps' not shown; '16 - recommended' not shown; " +
                          "'Running with 16 diffusion steps' not shown;", r.Detail);
        Assert.DoesNotContain("Backend tab", r.Detail);
    }

    // ── mixed state 2 ───────────────────────────────────────────────────────

    /// <summary>The service's rule for an old installer: persist, log Info "not restarting", no restart.</summary>
    private void OldInstallerKeepsRunning() =>
        _ek.Setup(e => e.SetOmniVoiceSteps(It.IsAny<int>())).Callback((int s) =>
        {
            _config.EchokrauTts.OmniVoiceSteps = s;
            _backendLog.Add(new LogMessage
            {
                Type = Echotools.Logging.Enums.LogType.Info, Method = "SetOmniVoiceSteps",
                Message = $"OmniVoice steps set to {s}; not restarting: installer {_config.InstalledInstallerVersion} " +
                          $"(remote {_urls.InstallerVersion}) does not pass it before 1.3.4.0",
                EventId = new EchoEventId(0, Echotools.Logging.Enums.TextSource.Backend),
            });
        });

    [Fact]
    public async Task OldInstaller_NoRestart_MismatchShown_Pass_AndEverythingPutBack()
    {
        OmniVoice();
        OldInstallerKeepsRunning();
        var state = OnlyPart("omnivoice-old-installer");

        var r = await RunPart("omnivoice-old-installer", state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("steps 8 saved", r.Detail);
        _ek.Verify(e => e.SetOmniVoiceSteps(8), Times.Once);
        Assert.Equal(16, _config.EchokrauTts.OmniVoiceSteps);
        Assert.Equal("ELI-1.3.4.0", _config.InstalledInstallerVersion);
        Assert.Equal("ELI-1.3.4.0", _urls.InstallerVersion);
        Assert.DoesNotContain(UiStage.OmniVoiceStepsMark, state.Marks.Keys);
        Assert.DoesNotContain(UiStage.OmniVoiceRemoteInstallerMark, state.Marks.Keys);
        Assert.Empty(state.TouchedOptions);
    }

    [Fact]
    public async Task OldInstaller_ServiceRestarts_FailsWithEverySignal_AndStillPutsBack()
    {
        OmniVoice();
        var starting = false;
        _ek.Setup(e => e.InstanceStarting).Returns(() => starting);
        _ek.Setup(e => e.SetOmniVoiceSteps(It.IsAny<int>())).Callback((int s) =>
        {
            _config.EchokrauTts.OmniVoiceSteps = s;
            starting = true;
            _wrapperLog.Lines.Add("Mode: start | ttsBackend=omnivoice | omnivoiceSteps=8");
            _backendLog.Add(new LogMessage { Type = Echotools.Logging.Enums.LogType.Info, Method = "m",
                Message = "Restarting local instance: OmniVoice steps set to 8",
                EventId = new EchoEventId(0, Echotools.Logging.Enums.TextSource.Backend) });
        });

        var r = await RunPart("omnivoice-old-installer");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("instead of 'not restarting'", r.Detail);
        Assert.Contains("engine was starting (restarted)", r.Detail);
        Assert.Contains("1 new installer Mode line(s) (restarted)", r.Detail);
        Assert.Equal(16, _config.EchokrauTts.OmniVoiceSteps);
        Assert.Equal("ELI-1.3.4.0", _config.InstalledInstallerVersion);
        Assert.Equal("ELI-1.3.4.0", _urls.InstallerVersion);
    }

    [Fact]
    public async Task OldInstaller_RestartedStage_PutsBackFromTheMarksFirst()
    {
        OmniVoice();
        _config.EchokrauTts.TtsEngine = "xtts";
        _config.EchokrauTts.OmniVoiceSteps = 8;
        _config.InstalledInstallerVersion = UiStage.OldInstallerVersion;
        _urls.InstallerVersion = UiStage.OldInstallerVersion;
        var state = OnlyPart("omnivoice-old-installer");
        state.Marks[UiStage.OmniVoiceStepsMark] = "32";
        state.Marks[UiStage.OmniVoiceRemoteInstallerMark] = "ELI-1.3.4.0";
        state.TouchedOptions[nameof(Configuration.InstalledInstallerVersion)] = "\"ELI-1.3.4.0\"";

        var r = await RunPart("omnivoice-old-installer", state);

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Equal(32, _config.EchokrauTts.OmniVoiceSteps);
        Assert.Equal("ELI-1.3.4.0", _config.InstalledInstallerVersion);
        Assert.Equal("ELI-1.3.4.0", _urls.InstallerVersion);
        Assert.Empty(state.Marks.Keys.Where(k => k.StartsWith("ui-omnivoice", StringComparison.Ordinal)));
        Assert.Empty(state.TouchedOptions);
    }

    [Fact]
    public async Task OldInstaller_EngineNotRunning_Fails_WithoutChangingAnything()
    {
        OmniVoice();
        _active = null;

        var r = await RunPart("omnivoice-old-installer");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("engine not running with known steps", r.Detail);
        _ek.Verify(e => e.SetOmniVoiceSteps(It.IsAny<int>()), Times.Never);
        Assert.Equal("ELI-1.3.4.0", _config.InstalledInstallerVersion);
    }

    [Fact]
    public async Task OmniVoiceSteps_BackendTabEngineDropdownNotOmniVoiceFirst_Fails()
    {
        OmniVoice();
        // The opened list (rows after "Reinstall") starts with something other than OmniVoice.
        _tweak = (text, t) => _engineOpen && t.ScreenY > 230 && text.StartsWith("OmniVoice", StringComparison.Ordinal) ? t with { Text = "something else" } : t;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("Backend tab engine dropdown:", r.Detail);
    }

    [Fact]
    public async Task OmniVoiceSteps_RemoteMode_IsSkipped()
    {
        OmniVoice();
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;

        var r = await RunPart("omnivoice-steps");

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Contains("EchokrauTTS is not in Local mode", r.Detail);
    }

    [Fact]
    public async Task OmniVoiceSteps_AllTalkBackend_IsSkipped()
    {
        OmniVoice();
        _config.BackendSelection = TTSBackends.Alltalk;

        var r = await RunPart("omnivoice-old-installer");

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Contains("backend is not EchokrauTTS", r.Detail);
        _ek.Verify(e => e.SetOmniVoiceSteps(It.IsAny<int>()), Times.Never);
    }

    // -- recycled Voices list --

    private static List<EchokrautVoice> Voices(int count) =>
        Enumerable.Range(0, count).Select(i => new EchokrautVoice { voiceName = $"Voice{i:000}" }).ToList();

    /// <summary>The config window on the Voices tab with a fake recycled list showing the names of its visible rows.</summary>
    private FakeWindows.FakeList VoicesWindow(int total, int visible, string? narrator = null)
    {
        _voiceList = Voices(total);
        var window = _windows[OwnedWindowIds.Config];
        window.Steps["tab:voices"] = () => { };
        var list = window.List("voices", total, visible);
        window.Items = () => _voiceList.Skip(list.First).Take(list.Visible)
            .Select((v, i) => new OwnedWindowText(v.VoiceName == narrator ? $"{v.VoiceName} (Narrator)" : v.VoiceName, 200, 60, false, 0, i * 28))
            .ToList();
        return list;
    }

    private async Task<(string? Summary, List<string> Problems)> WalkVoices(int atLeast)
    {
        var problems = new List<string>();
        var summary = await Stage("x.dll").VoiceListWalkAsync(OwnedWindowIds.Config, "tab:voices", atLeast, problems, CancellationToken.None);
        return (summary, problems);
    }

    [Fact]
    public async Task VoiceListWalk_150RowsWalkedToTheEndAndBack_NoProblem()
    {
        var list = VoicesWindow(150, 10, narrator: "Voice149");

        var (summary, problems) = await WalkVoices(101);

        Assert.Empty(problems);
        Assert.Equal("voices 150 rows, end at row 140 (10 visible)", summary);
        Assert.Equal(0, list.First);
        Assert.False(_windows[OwnedWindowIds.Config].Open);
    }

    [Fact]
    public async Task VoiceListWalk_FewerRowsThanRequired_IsAProblem()
    {
        VoicesWindow(50, 10);

        var (_, problems) = await WalkVoices(101);

        var problem = Assert.Single(problems);
        Assert.Contains("counts 50 rows, expected at least 101", problem);
    }

    [Fact]
    public async Task VoiceListWalk_EndStepThatDoesNotScroll_IsAProblem()
    {
        VoicesWindow(150, 10);
        _windows[OwnedWindowIds.Config].Steps["list:voices:end"] = () => { };

        var (_, problems) = await WalkVoices(101);

        var problem = Assert.Single(problems);
        Assert.Contains("at the end the first visible row is 0, expected 140", problem);
        Assert.Contains("the last row's name is not shown at the end", problem);
    }

    [Fact]
    public async Task VoiceListWalk_VoiceSourcesPageShown_WalksAfterBackToTheList()
    {
        var list = VoicesWindow(150, 10);
        var window = _windows[OwnedWindowIds.Config];
        var sourcesShown = true;
        var rows = window.Items!;
        window.Steps[NativeConfigWindow.VoiceSourcesBackStep] = () => sourcesShown = false;
        // The voice sources page hides the voice list: only its title is shown.
        window.Items = () => sourcesShown ? [new OwnedWindowText("Voice sources", 200, 60, false)] : rows();
        window.Controls = () => sourcesShown ? [] : [list.Control("voices")];

        var (summary, problems) = await WalkVoices(101);

        Assert.Empty(problems);
        Assert.False(sourcesShown);
        Assert.Equal("voices 150 rows, end at row 140 (10 visible)", summary);
    }

    [Fact]
    public async Task TypeAndCount_ListReportsTheOldTotalFirst_ReturnsTheNewTotal()
    {
        var window = _windows[OwnedWindowIds.Config];
        window.Steps["type:voice-search=Voice01"] = () => { };
        var probes = 0;
        window.Controls = () =>
        {
            probes++;
            var total = probes <= 3 ? 150 : 10;
            return [new OwnedWindowControl("voices", OwnedWindowControlKind.List, [], null, 0, total, 10)];
        };

        var (total, error) = await Stage("x.dll").TypeAndCountAsync(OwnedWindowIds.Config, "voice-search", "voices", "Voice01", 10, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(10, total);
    }

    [Fact]
    public async Task TypeAndCount_ListNeverReachesTheExpectedTotal_ReturnsWhatItShows()
    {
        var window = _windows[OwnedWindowIds.Config];
        window.Steps["type:voice-search=zz"] = () => { };
        window.Controls = () => [new OwnedWindowControl("voices", OwnedWindowControlKind.List, [], null, 0, 150, 10)];

        var (total, error) = await Stage("x.dll").TypeAndCountAsync(OwnedWindowIds.Config, "voice-search", "voices", "zz", 0, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(150, total);
    }

    // -- generalized list walks, clips, logs, full text --

    private static E2eContext Ctx(E2eState? state = null) => new(state ?? E2eStateStoreTests.State(), () => { }, _ => { });

    private static List<string> Names(string prefix, int count) =>
        Enumerable.Range(0, count).Select(i => $"{prefix}{i:000}").ToList();

    /// <summary>The config window on the Phonetics tab with a recycled list drawing <paramref name="rows"/> (its order).</summary>
    private FakeWindows.FakeList PhoneticsWindow(IReadOnlyList<string> rows, int visible, Func<IReadOnlyList<string>, IReadOnlyList<string>>? draw = null)
    {
        var window = _windows[OwnedWindowIds.Config];
        window.Steps["page:settings/pronunciation"] = () => { };
        var list = window.List("phonetics", rows.Count, visible);
        window.Items = () => list.Rows(draw?.Invoke(rows) ?? rows);
        return list;
    }

    private async Task<(string? Summary, List<string> Problems)> Walk(string window, string? tab, string list, int atLeast,
        (string, string)? expected, int endAttempts = 1)
    {
        var problems = new List<string>();
        var summary = await Stage("x.dll").ListWalkAsync(window, tab, list, atLeast, expected, problems, CancellationToken.None, endAttempts);
        return (summary, problems);
    }

    [Fact]
    public async Task ListWalk_130RowsWith12Visible_WalkedToTheEndAndBackWithNames_NoProblem()
    {
        var names = Names("EkE2Elist", 130);
        var list = PhoneticsWindow(names, 12);

        var (summary, problems) = await Walk(OwnedWindowIds.Config, "page:settings/pronunciation", "phonetics", 110, UiStage.Ends(names));

        Assert.Empty(problems);
        Assert.Equal("phonetics 130 rows, end at row 118 (12 visible)", summary);
        Assert.Equal(0, list.First);
        Assert.False(_windows[OwnedWindowIds.Config].Open);
    }

    [Fact]
    public async Task ListWalk_LastNameNotDrawnAtTheEnd_IsAProblem()
    {
        var names = Names("EkE2Elist", 130);
        PhoneticsWindow(names, 12, draw: rows => [.. rows.Take(rows.Count - 1), "something else"]);

        var (_, problems) = await Walk(OwnedWindowIds.Config, "page:settings/pronunciation", "phonetics", 110, UiStage.Ends(names));

        var problem = Assert.Single(problems);
        Assert.Equal("phonetics (first 'EkE2Elist000', last 'EkE2Elist129'): the last row's name is not shown at the end", problem);
    }

    [Fact]
    public async Task ListWalk_WithoutNames_JudgesOnlyTheRows()
    {
        var window = _windows[OwnedWindowIds.Config];
        window.Steps["tab:developer/None"] = () => { };
        window.List("developer/None", 40, 18);

        var (summary, problems) = await Walk(OwnedWindowIds.Config, "tab:developer/None", "developer/None", 1, null);

        Assert.Empty(problems);
        Assert.Equal("developer/None 40 rows, end at row 22 (18 visible)", summary);

        window.Steps["list:developer/None:end"] = () => { };
        (_, problems) = await Walk(OwnedWindowIds.Config, "tab:developer/None", "developer/None", 1, null);
        Assert.Equal(["developer/None: at the end the first visible row is 0, expected 22 (40 rows, 18 visible)"], problems);
    }

    [Fact]
    public void Ends_SortsOrdinalIgnoringCase_IndependentOfTheWindow()
    {
        Assert.Equal(("A", "b"), UiStage.Ends(["b", "a2", "A"]));
        Assert.Null(UiStage.Ends([]));
    }

    /// <summary>
    /// The General log tab: a list of <paramref name="total"/> entries, its first visible entry's full text in the popup,
    /// and the "always jump to bottom" value each end step saw.
    /// </summary>
    private (FakeWindows.FakeList List, List<bool> JumpSeen) LogsWindow(int total, int visible, string fullText = "10:15:02  OnUpdate  [3]\nVoice ready.")
    {
        var window = _windows[OwnedWindowIds.Config];
        window.Steps["tab:developer/None"] = () => { };
        var list = window.List("developer/None", total, visible);
        var jumpSeen = new List<bool>();
        window.Steps["list:developer/None:end"] = () =>
        {
            jumpSeen.Add(_config.GetLogSource(Echotools.Logging.Enums.TextSource.None).JumpToBottom);
            list.ScrollTo(int.MaxValue);
        };
        _windows.TextOpenFirst(OwnedWindowIds.Config, "developer", () => ("OnUpdate", fullText));
        return (list, jumpSeen);
    }

    private async Task<(string? Summary, List<string> Problems)> WalkLogs(E2eState state)
    {
        var problems = new List<string>();
        var summary = await Stage("x.dll").LogsWalkAsync(Ctx(state), problems, CancellationToken.None);
        return (summary, problems);
    }

    [Fact]
    public async Task LogsWalk_JumpToBottomOffForTheWalk_FullEntryShown_EverythingPutBack()
    {
        _config.GetLogSource(Echotools.Logging.Enums.TextSource.None).JumpToBottom = true;
        var (_, jumpSeen) = LogsWindow(40, 18);
        var state = E2eStateStoreTests.State();

        var (summary, problems) = await WalkLogs(state);

        Assert.Empty(problems);
        Assert.Equal("developer/None 40 rows, end at row 22 (18 visible)", summary);
        Assert.Equal([false], jumpSeen);
        Assert.True(_config.GetLogSource(Echotools.Logging.Enums.TextSource.None).JumpToBottom);
        Assert.Empty(state.TouchedOptions);
        Assert.False(_windows[OwnedWindowIds.TextView].Open);
    }

    [Fact]
    public async Task LogsWalk_NewLinesMoveTheEndAfterTheFirstEndStep_TheEndStepIsRetried()
    {
        var (list, jumpSeen) = LogsWindow(40, 18);
        var grows = 1;
        _windows[OwnedWindowIds.Config].Steps["list:developer/None:end"] = () =>
        {
            jumpSeen.Add(false);
            list.ScrollTo(int.MaxValue);
            // A new line arrives right after the step: the list's end moved before the stage reads it.
            if (grows-- > 0) list.Total += 5;
        };

        var (summary, problems) = await WalkLogs(E2eStateStoreTests.State());

        Assert.Empty(problems);
        Assert.Equal(2, jumpSeen.Count);
        Assert.Equal("developer/None 45 rows, end at row 27 (18 visible)", summary);
    }

    [Fact]
    public async Task LogsWalk_FullTextWithoutTheTimeLine_IsAProblem()
    {
        LogsWindow(40, 18, fullText: "OnUpdate\nVoice ready.");

        var (_, problems) = await WalkLogs(E2eStateStoreTests.State());

        Assert.Equal(["developer/None full text: first line 'OnUpdate' is not 'HH:mm:ss  Title'"], problems);
        Assert.False(_windows[OwnedWindowIds.TextView].Open);
    }

    private const string SeededNpc = "Echokraut Selftest 001";

    /// <summary>
    /// The Characters tab on the bare config window (the lists parts draw several tabs there): <paramref name="npcs"/>
    /// as list rows, the seeded NPC with its clips; <paramref name="selectTab"/> runs when a step selects the tab.
    /// </summary>
    private FakeCharactersTab CharactersOnConfig(IReadOnlyList<string> npcs, Action selectTab)
    {
        var config = _windows[OwnedWindowIds.Config];
        var chars = new FakeCharactersTab(_windows, config, selectTab, () => _config.DeveloperMode) { Npcs = [.. npcs] };
        config.Steps[NativeConfigWindow.CharactersTabStep] = selectTab;
        return chars;
    }

    private FakeCharactersTab ClipsWindows(Func<int, string>? popupText = null)
    {
        var config = _windows[OwnedWindowIds.Config];
        var chars = CharactersOnConfig(Names("Npc", 120).Append(SeededNpc).ToList(), () => { });
        chars.PopupText = popupText;
        config.Items = chars.Items;
        return chars;
    }

    private async Task<(string? Summary, List<string> Problems)> WalkClips()
    {
        var problems = new List<string>();
        var summary = await Stage("x.dll").ClipsWalkAsync(problems, CancellationToken.None);
        return (summary, problems);
    }

    [Fact]
    public async Task ClipsWalk_SearchPageWalkAndFullText_NoProblem_AllClosedAgain()
    {
        var chars = ClipsWindows();

        var (summary, problems) = await WalkClips();

        Assert.Empty(problems);
        // 110 clips + the one group header, 14 visible.
        Assert.Equal("clips 111 rows, end at row 97 (14 visible)", summary);
        Assert.Equal(0, chars.Clips.First);
        Assert.All(new[] { OwnedWindowIds.Config, OwnedWindowIds.TextView }, id => Assert.False(_windows[id].Open));
    }

    [Fact]
    public async Task ClipsWalk_PopupShowsAnotherText_IsAProblem()
    {
        ClipsWindows(popupText: clip => "[Game voice] " + UiStage.SeededClipText(clip));

        var (_, problems) = await WalkClips();

        Assert.Equal(["clips full text: the full-text window shows '[Game voice] Echokraut Selftest 001 line 001.' " +
                      "instead of 'Echokraut Selftest 001 line 001.'"], problems);
    }

    [Fact]
    public async Task ClipsWalk_PopupNeverOpens_IsAProblem()
    {
        ClipsWindows();
        _windows[OwnedWindowIds.Config].Guarded[NativeConfigWindow.CharacterClipsOpenFirstStep] = () => true;

        var (_, problems) = await WalkClips();

        Assert.Equal(["clips full text: the full-text window did not open"], problems);
    }

    [Fact]
    public async Task ClipsWalk_SearchKeepsOtherCharacters_StopsBeforeOpeningAPage()
    {
        var chars = ClipsWindows();
        chars.Npcs.Add(SeededNpc + " (copy)");

        var (summary, problems) = await WalkClips();

        Assert.Null(summary);
        Assert.Equal([$"Characters search '{SeededNpc}' counts 2 rows instead of 1"], problems);
        Assert.Null(chars.PageName);
    }

    [Fact]
    public async Task ClipsWalk_PageShowsTheClipsWithoutTheirGroupHeader_IsAProblem()
    {
        var chars = ClipsWindows();
        chars.Clips.CountOf = () => chars.PageName == null ? 0 : E2eListSeed.DetailClips;

        var (_, problems) = await WalkClips();

        Assert.Contains("counts 110 rows, expected at least 111", Assert.Single(problems));
    }

    // -- parts lists, reopen-lists and the quest filter on the List controls --

    /// <summary>Every seeded list as the windows draw it, with the oracles the stage reads; the seed already written.</summary>
    private FakeCharactersTab SeededWindows(Func<string, int, bool>? questType = null, int players = 15)
    {
        _voiceList = Voices(150);
        _phonetics = [.. Enumerable.Range(1, E2eListSeed.Phonetics).Select(E2eListSeed.PhoneticOriginal), "abc"];
        _npcNames = [.. Enumerable.Range(1, E2eListSeed.Characters).Select(E2eListSeed.CharacterName), "Alphinaud"];
        _playerNames = Names("Player", players);
        var phonRows = _phonetics.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        var voiceRows = _voiceList.Select(v => v.VoiceName).ToList();

        var config = _windows[OwnedWindowIds.Config];
        var tab = "";
        var voices = config.List("voices", voiceRows.Count, 10);
        var phonetics = config.List("phonetics", phonRows.Count, 12);
        var (logs, _) = LogsWindow(40, 18);
        var chars = CharactersOnConfig(_npcNames, () => tab = "characters");
        chars.Players = [.. _playerNames];
        if (questType != null) chars.HasQuestType = questType;
        config.Steps["tab:voices"] = () => tab = "voices";
        config.Steps["page:settings/pronunciation"] = () => tab = "phonetics";
        config.Steps["tab:developer/None"] = () => tab = "logs";
        config.Items = () => tab switch
        {
            "voices" => voices.Rows(voiceRows),
            "phonetics" => phonetics.Rows(phonRows),
            "characters" => chars.Items(),
            _ => logs.Rows(Enumerable.Range(0, logs.Total).Select(i => $"10:15:{i % 60:00}").ToList()),
        };
        return chars;
    }

    private static E2eState Seeded(string part)
    {
        var state = OnlyPart(part);
        state.Marks[UiStage.SeedMark] = "seeded";
        return state;
    }

    [Fact]
    public async Task Lists_EveryListWalkedFullTextsShownQuestFilterSplits_Pass()
    {
        SeededWindows();

        var r = await RunPart("lists", Seeded("lists"));

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("voices 150 rows, end at row 140 (10 visible)", r.Detail);
        Assert.Contains("phonetics 111 rows, end at row 99 (12 visible)", r.Detail);
        Assert.Contains("characters 121 rows, end at row 109 (12 visible)", r.Detail);
        Assert.Contains("players 15 rows, end at row 3 (12 visible)", r.Detail);
        Assert.Contains("clips 111 rows, end at row 97 (14 visible)", r.Detail);
        Assert.Contains("developer/None 40 rows, end at row 22 (18 visible)", r.Detail);
        Assert.All(_windows.Windows.Values, w => Assert.False(w.Open));
        Assert.True(_config.GetLogSource(Echotools.Logging.Enums.TextSource.None).JumpToBottom);
    }

    [Fact]
    public async Task Lists_NoPlayerMapped_ThePlayersListIsEmpty_Pass()
    {
        var chars = SeededWindows(players: 0);

        var r = await RunPart("lists", Seeded("lists"));

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("players 0 rows (none mapped)", r.Detail);
        Assert.False(chars.ShowPlayers);
    }

    [Fact]
    public async Task Lists_ShowPlayersKeepsTheNpcs_Fails()
    {
        var chars = SeededWindows();
        chars.Players = chars.Npcs;

        var r = await RunPart("lists", Seeded("lists"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("the last row's name is not shown at the end", r.Detail);
    }

    [Fact]
    public async Task Lists_QuestFilterThatKeepsEveryNpc_Fails()
    {
        SeededWindows(questType: (_, _) => true);

        var r = await RunPart("lists", Seeded("lists"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("filter 'Main Scenario': not filtered (121 of 121)", r.Detail);
        Assert.Contains("filter 'Side Quest': not filtered (121 of 121)", r.Detail);
    }

    // -- part gv-detail-first-tab --

    /// <summary>The detail as the first open shows it, and what tab 0 shows after switching away and back.</summary>
    private void GameVoiceDetailOpensWith(string[] first, string[]? afterSwitch = null)
    {
        var detail = _windows[OwnedWindowIds.GameVoiceCharacterDetail];
        _windows[OwnedWindowIds.GameVoiceCharacters].Steps["detail:characters:open-first"] = () =>
        {
            detail.Open = true;
            detail.Texts = [.. first];
        };
        detail.Steps["tab:npc-ids"] = () => detail.Texts = ["NPC ids"];
        detail.Steps["tab:character"] = () => detail.Texts = [.. afterSwitch ?? first];
    }

    private static readonly string[] TabZero = ["Character", "NPC ids", "Display name", "Comment", "Effective tokens: zada"];

    [Fact]
    public async Task GvDetailFirstTab_SameTextsAsAfterSwitching_Pass_AndTheOptInIsOffAgain()
    {
        GameVoiceDetailOpensWith(TabZero);

        var r = await RunPart("gv-detail-first-tab");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal("The detail opened on its first tab with only that tab's texts ('Display name', 'Comment'), 5 text(s) as after switching tabs.", r.Detail);
        Assert.False(_config.GameVoiceReferenceEnabled);
        Assert.All(new[] { OwnedWindowIds.GameVoiceCharacters, OwnedWindowIds.GameVoiceCharacterDetail }, id => Assert.False(_windows[id].Open));
    }

    [Fact]
    public async Task GvDetailFirstTab_OtherTabsTextsAtTheFirstOpen_FailsNamingThem()
    {
        GameVoiceDetailOpensWith([.. TabZero, "Search NPC name", "zada", "No names."], afterSwitch: TabZero);

        var r = await RunPart("gv-detail-first-tab");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("At the first open the detail shows texts of other tabs on its first tab: 'Search NPC name', 'No names.', 'zada'.", r.Detail);
    }

    [Fact]
    public async Task GvDetailFirstTab_TabZeroTextMissing_Fails()
    {
        GameVoiceDetailOpensWith(["Display name", "Effective tokens: none"]);

        var r = await RunPart("gv-detail-first-tab");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("At the first open the detail does not show its first tab: 'Comment' missing.", r.Detail);
    }

    [Fact]
    public async Task GvDetailFirstTab_DetailNeverOpens_Fails()
    {
        _windows[OwnedWindowIds.GameVoiceCharacters].Steps["detail:characters:open-first"] = () => { };

        var r = await RunPart("gv-detail-first-tab");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("detail:characters:open-first did not open EKGameVoiceCharacterDetail.", r.Detail);
        Assert.False(_config.GameVoiceReferenceEnabled);
    }

    [Fact]
    public async Task ReopenLists_EveryListCountsItsRows_Pass()
    {
        SeededWindows();

        var r = await RunPart("reopen-lists", Seeded("reopen-lists"));

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal("Reopened, every list shows its rows: voices 150 rows, phonetics 111 rows, characters 121 rows.", r.Detail);
    }

    [Fact]
    public async Task ReopenLists_CharactersKeepTheSearchAndQuestFilterOfTheLastOpen_FailsWithIt()
    {
        SeededWindows().KeepsFiltersOnReopen = true;

        var r = await RunPart("reopen-lists", Seeded("reopen-lists"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        // "Echokraut Selftest 01" + Main Scenario: 010, 013, 016, 019.
        Assert.Equal("characters after reopening the window shows 4 rows, it has at least 120.", r.Detail);
    }

    [Fact]
    public async Task ReopenLists_PhoneticsEmptyAfterReopen_FailsWithIt()
    {
        SeededWindows();
        _windows[OwnedWindowIds.Config].Lists["phonetics"].Total = 0;

        var r = await RunPart("reopen-lists", Seeded("reopen-lists"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("phonetics after reopening the window shows no rows, it has at least 110.", r.Detail);
    }

    [Fact]
    public async Task Sweep_TextStep_PopupTextsSeen_PopupClosedAgain()
    {
        var config = _windows[OwnedWindowIds.Config];
        config.Steps["tab:developer"] = () => { };
        _windows.TextOpenFirst(OwnedWindowIds.Config, "developer", () => ("OnUpdate", "10:15:02  OnUpdate\nDone"));
        _windows[OwnedWindowIds.GameDataTools].Steps["dropdown:a:open"] = () => { };
        _windows[OwnedWindowIds.GameVoiceCharacters].Steps["list:characters:end"] = () => { };
        _windows[OwnedWindowIds.EngineStorage].Steps["refresh"] = () => { };
        _language = ClientLanguage.German;
        var state = OnlyPart("sweep");
        state.StageResults.RemoveAll(r => r.Id == UiStage.PartId("loc"));

        var sweep = await RunPart("sweep", state);
        var loc = state.ResultOf(UiStage.PartId("loc"))!;

        Assert.Equal(SelfTestOutcome.Pass, sweep.Outcome);
        Assert.False(_windows[OwnedWindowIds.TextView].Open);
        // The popup's own label was read (English key in a German client); its body is data and never counts.
        Assert.Contains("'Full text' (translation", loc.Detail);
        Assert.DoesNotContain("'Done'", loc.Detail);
    }
    // -- part characters and the Characters page in the sweep --

    private static readonly string FirstSorted = "Alphinaud";
    private static readonly string LastSeeded = E2eListSeed.CharacterName(E2eListSeed.Characters);

    /// <summary>The main window with the seeded characters (plus one name sorted before them) on its Characters tab.</summary>
    private FakeCharactersTab SeededCharacters()
    {
        _npcNames = [.. Enumerable.Range(1, E2eListSeed.Characters).Select(E2eListSeed.CharacterName), FirstSorted];
        var cfg = MainWindow();
        cfg.Characters.Npcs = [.. _npcNames];
        return cfg.Characters;
    }

    [Fact]
    public async Task Characters_BackWrapToggleAndToolbarRoute_Pass_WindowClosed()
    {
        var chars = SeededCharacters();

        var r = await RunPart("characters", Seeded("characters"));

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal($"Back keeps row 109; previous on the first row -> {LastSeeded}, next -> {FirstSorted}; " +
                     "first group 111 -> 1 -> 111 clip rows; " +
                     $"toolbar -> {E2eListSeed.CharacterName(2)}'s page, an unknown speaker -> the list searching '{UiStage.UnknownSpeaker}'.", r.Detail);
        Assert.False(_windows[OwnedWindowIds.Config].Open);
        Assert.False(chars.Collapsed);
    }

    [Fact]
    public async Task Characters_BackShowsTheListFromTheTop_Fails()
    {
        SeededCharacters().BackToTop = true;

        var r = await RunPart("characters", Seeded("characters"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("Back shows the list from row 0 instead of row 109 (", r.Detail);
    }

    [Fact]
    public async Task Characters_PreviousOnTheFirstRowDoesNotWrap_Fails()
    {
        SeededCharacters().NoWrap = true;

        var r = await RunPart("characters", Seeded("characters"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"previous on the first row does not show {LastSeeded}'s page (", r.Detail);
    }

    [Fact]
    public async Task Characters_FirstGroupToggleChangesNothing_Fails()
    {
        SeededCharacters().ToggleDoesNothing = true;

        var r = await RunPart("characters", Seeded("characters"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"{SeededNpc}'s page shows 111 -> 111 clip rows, expected 111 -> 1 -> 111 around the first group's toggle (", r.Detail);
    }

    [Fact]
    public async Task Characters_ToolbarRouteForAnUnknownSpeakerLeavesTheSearchEmpty_Fails()
    {
        SeededCharacters().ToolbarIgnoresUnknown = true;

        var r = await RunPart("characters", Seeded("characters"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"the toolbar route for an unknown speaker leaves the search at '' instead of '{UiStage.UnknownSpeaker}'", r.Detail);
    }

    [Fact]
    public async Task Characters_ListWithoutTheSeed_FailsBeforeAnyStep()
    {
        SeededCharacters().Npcs = ["Alphinaud"];

        var r = await RunPart("characters", Seeded("characters"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"the Characters list counts 1 rows, the seed alone has {E2eListSeed.Characters}.", r.Detail);
    }

    // -- part voice-page --

    private static EchokrautVoice NamedVoice(int i, bool enabled = true) =>
        new() { voiceName = $"Voice{i:00}", BackendVoice = $"Voice{i:00}.wav", IsEnabled = enabled };

    private static readonly string SampleCharacter = E2eListSeed.CharacterName(1);

    /// <summary>15 voices (Voice00 disabled, so Voice01 is the part's voice at "2 / 15"), the list shows 10 rows.</summary>
    private FakeVoicesTab VoicePageWindow(int count = 15)
    {
        _voiceList = Enumerable.Range(0, count).Select(i => NamedVoice(i, enabled: i != 0)).ToList();
        var cfg = MainWindow();
        cfg.Characters.Npcs = [SampleCharacter];
        return cfg.WithVoicePage(() => _voiceList);
    }

    private EchokrautVoice VoiceAt(int i) => _voiceList[i];

    private const string VoicePagePass =
        "'Voice01' at 2 / 15; previous on the first voice -> Voice14 (15 / 15), next -> Voice00 (1 / 15); " +
        "use as random on stored and shown after reopening; narrator mark in the header and the list row ('Voice01 (Narrator)'); " +
        "put back; voice sample enabled, Echokraut Selftest 001's sample enabled (voice 'Voice A'); Back keeps row 5; " +
        "voice sources shows both titles, Back shows the list.";

    [Fact]
    public void VoicePage_RunsAfterCharactersBeforeSweep()
    {
        var ids = Stage("x.dll").PartIds.ToList();

        Assert.Equal(ids.IndexOf("characters") + 1, ids.IndexOf("voice-page"));
        Assert.Equal(ids.IndexOf("voice-page") + 1, ids.IndexOf("sweep"));
    }

    [Fact]
    public async Task VoicePage_HeaderWrapStoredWritesSamplesBackAndSources_Pass_EverythingPutBack()
    {
        var voices = VoicePageWindow();
        var state = Seeded("voice-page");

        var r = await RunPart("voice-page", state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(VoicePagePass, r.Detail);
        Assert.False(VoiceAt(1).UseAsRandom);
        Assert.Equal("", _config.NarratorVoice);
        Assert.Equal(
            [("Voice01.wav", "random=true"), ("Voice01.wav", "narrator=true"), ("Voice01.wav", "random=false"), ("Voice01.wav", "narrator=false")],
            voices.Sets);
        Assert.DoesNotContain(UiStage.VoicePageKeyMark, state.Marks.Keys);
        Assert.False(_windows[OwnedWindowIds.Config].Open);
    }

    [Fact]
    public async Task VoicePage_PositionOffByOne_Fails()
    {
        VoicePageWindow().WrongPosition = true;

        var r = await RunPart("voice-page", Seeded("voice-page"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("Voice01's page shows the position '1 / 15' instead of '2 / 15'; ", r.Detail);
    }

    [Fact]
    public async Task VoicePage_PreviousOnTheFirstVoiceDoesNotWrap_Fails()
    {
        VoicePageWindow().NoWrap = true;

        var r = await RunPart("voice-page", Seeded("voice-page"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("previous on the first voice shows 'Voice00' instead of 'Voice14' (", r.Detail);
    }

    [Fact]
    public async Task VoicePage_RandomShownButNotStoredInTheVoiceList_Fails()
    {
        VoicePageWindow().RandomNotStored = true;

        var r = await RunPart("voice-page", Seeded("voice-page"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("action:voice-page-set:random=true: the voice list (DB) holds use as random False instead of True (", r.Detail);
        Assert.False(VoiceAt(1).UseAsRandom);
    }

    [Fact]
    public async Task VoicePage_NarratorMarkMissing_Fails_RandomAndNarratorStillPutBack()
    {
        var voices = VoicePageWindow();
        voices.NoNarratorMark = true;
        var state = Seeded("voice-page");

        var r = await RunPart("voice-page", state);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("action:voice-page-set:narrator=true: the page header shows 'Voice01' instead of 'Voice01 (Narrator)' (", r.Detail);
        Assert.Contains("; put back; ", r.Detail);
        Assert.False(VoiceAt(1).UseAsRandom);
        Assert.Equal("", _config.NarratorVoice);
        Assert.Equal([("Voice01.wav", "random=false"), ("Voice01.wav", "narrator=false")], voices.Sets.Skip(2));
        Assert.DoesNotContain(UiStage.VoicePageKeyMark, state.Marks.Keys);
    }

    [Fact]
    public async Task VoicePage_RestartedStage_PutsTheMarkedOriginalsBackFirst()
    {
        var voices = VoicePageWindow();
        // A run that ended mid-part: Voice05 left with random off and as the narrator, originally random on and no narrator.
        _config.NarratorVoice = "Voice05.wav";
        var state = Seeded("voice-page");
        state.Marks[UiStage.VoicePageKeyMark] = "Voice05.wav";
        state.Marks[UiStage.VoicePageRandomMark] = "true";
        state.Marks[UiStage.VoicePageNarratorMark] = "";

        var r = await RunPart("voice-page", state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal([("Voice05.wav", "random=true"), ("Voice05.wav", "narrator=false")], voices.Sets.Take(2));
        Assert.True(VoiceAt(5).UseAsRandom);
        Assert.False(VoiceAt(1).UseAsRandom);
        Assert.Equal("", _config.NarratorVoice);
        Assert.DoesNotContain(UiStage.VoicePageKeyMark, state.Marks.Keys);
    }

    [Fact]
    public async Task VoicePage_NarratorWasAnotherVoice_ThatVoiceIsTheNarratorAgain()
    {
        var voices = VoicePageWindow();
        _config.NarratorVoice = "Voice07.wav";

        var r = await RunPart("voice-page", Seeded("voice-page"));

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(VoicePagePass, r.Detail);
        Assert.Equal("Voice07.wav", _config.NarratorVoice);
        Assert.Equal(("Voice07.wav", "narrator=true"), voices.Sets[^1]);
    }

    [Fact]
    public async Task VoicePage_CharacterSampleEnabledWithoutAVoice_Fails()
    {
        VoicePageWindow();
        _cfg!.Characters.SampleIgnoresVoice = true;
        _cfg.Characters.Of(SampleCharacter).Voice = "(none)";

        var r = await RunPart("voice-page", Seeded("voice-page"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"{SampleCharacter}'s sample button is enabled with live generation True and voice '(none)' (", r.Detail);
    }

    [Fact]
    public async Task VoicePage_BackShowsTheListFromTheTop_Fails()
    {
        VoicePageWindow().BackToTop = true;

        var r = await RunPart("voice-page", Seeded("voice-page"));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("Back shows the voice list from row 0 instead of row 5 (", r.Detail);
    }

    [Fact]
    public async Task VoicePage_OneVoice_SkippedWithoutAnyChange()
    {
        var voices = VoicePageWindow(count: 1);
        _voiceList = [NamedVoice(1)];

        var r = await RunPart("voice-page", Seeded("voice-page"));

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Equal("The Voices list shows 1 voices, the voice page needs at least 2.", r.Detail);
        Assert.Empty(voices.Sets);
    }

    /// <summary>The sweep's other windows with one step each (the sweep fails a window without any).</summary>
    private void OtherSweptWindows()
    {
        _windows[OwnedWindowIds.GameDataTools].Steps["dropdown:a:open"] = () => { };
        _windows[OwnedWindowIds.GameVoiceCharacters].Steps["list:characters:end"] = () => { };
        _windows[OwnedWindowIds.EngineStorage].Steps["refresh"] = () => { };
    }

    [Fact]
    public async Task Sweep_CharactersPageSteps_RunOnTheFirstRowsPage_TogglesPutBack_Pass()
    {
        var chars = CharactersOnConfig([SeededNpc, "Npc000"], () => { });
        _windows[OwnedWindowIds.Config].Items = chars.Items;
        OtherSweptWindows();

        var r = await RunPart("sweep");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        // Config: tab, 2 list moves per list, 4 dropdown steps and 7 page steps; one step in each other window.
        Assert.StartsWith("19 steps over 4 windows + details", r.Detail);
        Assert.False(chars.Collapsed);
        Assert.False(chars.Advanced);
        Assert.False(_windows[OwnedWindowIds.TextView].Open);
    }

    [Fact]
    public async Task Sweep_NoCharacterMapped_PageStepsSkippedWithANote_Pass()
    {
        var chars = CharactersOnConfig([], () => { });
        _windows[OwnedWindowIds.Config].Items = chars.Items;
        OtherSweptWindows();

        var r = await RunPart("sweep");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.StartsWith("10 steps over 4 windows + details", r.Detail);
        Assert.EndsWith("(Characters page steps skipped: no character mapped).", r.Detail);
    }

    [Fact]
    public async Task Sweep_FirstCharacterWithoutClips_ClipStepsSkippedWithANote_Pass()
    {
        var chars = CharactersOnConfig(["Npc000"], () => { });
        _windows[OwnedWindowIds.Config].Items = chars.Items;
        OtherSweptWindows();

        var r = await RunPart("sweep");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.StartsWith("17 steps over 4 windows + details", r.Detail);
        Assert.EndsWith("(Characters clip steps skipped: the first character has no clip).", r.Detail);
    }

    [Fact]
    public async Task Controls_CharactersShowAndQuestsPicked_EveryOriginalBack()
    {
        var cfg = MainWindow();
        cfg.Characters.Npcs = ["Npc000"];

        await RunPart("controls");

        Assert.Contains(NativeConfigWindow.CharactersTabStep, cfg.StepsRun);
        Assert.False(cfg.Characters.ShowPlayers);
        Assert.Equal(0, cfg.Characters.QuestIndex);
    }

    // -- part dev-off --

    private const string NpcName = "Thancred";
    private Action? _afterFramework;
    private FakeConfigWindow? _cfg;

    /// <summary>
    /// The windows as the real ones follow developer mode: the config window (<see cref="FakeConfigWindow"/>) with its
    /// Characters tab (one mapped NPC, whose page shows the game-voice button and runs its action only with the mode).
    /// The parameters break one of them: a Developer tab rule, a (step, label) shown in both modes, the page's
    /// game-voice button or action, the Game Data Tools button offered without the mode.
    /// </summary>
    private FakeConfigWindow DevModeWindows(Func<bool>? developerOffered = null, (string Tab, string Label)? alwaysShown = null,
        bool pageButtonAlways = false, bool pageActionAlways = false, bool gameDataToolsAlways = false)
    {
        var cfg = new FakeConfigWindow(_windows, _config)
        {
            DeveloperOffered = developerOffered, AlwaysShown = alwaysShown, GameDataToolsAlways = gameDataToolsAlways,
            OpenGameDataTools = () => _windows[OwnedWindowIds.GameDataTools].Open = true,
        };
        _cfg = cfg;
        cfg.Characters.Npcs = [NpcName];
        cfg.Characters.DevButtonAlways = pageButtonAlways;
        cfg.Characters.GameVoiceActionAlways = pageActionAlways;
        cfg.Characters.GameVoiceClick = _ => _windows[OwnedWindowIds.GameVoiceCharacterDetail].Open = true;
        _npcNames = [NpcName];
        return cfg;
    }

    private E2eState DevOffState() => OnlyPart("dev-off");

    [Fact]
    public async Task DevOff_WindowsFollowTheMode_Pass_ModeBackAndNothingOpen()
    {
        DevModeWindows();
        var state = DevOffState();

        var r = await RunPart("dev-off", state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("Settings opens on the overview", r.Detail);
        Assert.DoesNotContain("not run", r.Detail);
        Assert.False(_config.DeveloperMode);
        Assert.DoesNotContain(nameof(Configuration.DeveloperMode), state.TouchedOptions.Keys);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
        Assert.Contains("/ekdata", _commandsRun);
        Assert.All(_windows.Windows.Values, w => Assert.False(w.Open));
        Assert.False(_cfg!.AdvancedExpanded);
        // Both modes judged the local block with the Advanced fold open.
        Assert.Equal(2, _cfg.StepsRun.Count(s => s == E2eBackendTab.AdvancedOpenStep));
        Assert.False(_cfg.VoiceSourcesShown);
        Assert.Contains(NativeConfigWindow.VoiceSourcesStep, _cfg.StepsRun);
        // Every page a part opened was left with Back before the next page or tab step.
        Assert.Contains(NativeConfigWindow.SettingsPageStep(SettingsPageView.Reset), _cfg.StepsRun);
        Assert.Contains(NativeConfigWindow.SettingsBackStep, _cfg.StepsRun);
        // The Game Data Tools button was clicked on the Developer tab (with live generation it opens the window).
        Assert.Contains(NativeConfigWindow.DeveloperGameDataToolsControl, _cfg.StepsRun);
        // The mode switch ran with the Voices tab active, the switch back with the Engine tab.
        Assert.Contains(NativeConfigWindow.VoicesTabStep, _cfg.StepsRun);
    }

    [Fact]
    public async Task DevOff_PageHeaderOnTheOverview_Fails()
    {
        DevModeWindows().HeaderOnOverview = true;

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("after opening the Settings overview shows the page header's 'Back'", r.Detail);
        Assert.Contains("after Back the Settings overview shows the page header's 'Back'", r.Detail);
    }

    [Fact]
    public async Task DevOff_NextOnTheLastPageDoesNotWrap_Fails()
    {
        DevModeWindows().Neighbor = (current, direction, liveGen) =>
            current == SettingsPageView.Developer && direction > 0 ? SettingsPageView.Developer : SettingsPageView.OverviewNeighbor(current, direction, liveGen);

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("developer + page:settings/next: the page 'Dialogue' is not shown; developer + page:settings/next: instead of the page 'Dialogue' the window shows 'Developer mode'.", r.Detail);
    }

    [Fact]
    public async Task DevOff_SummaryNotRefreshedAfterBack_FailsNamingTheOldOne()
    {
        DevModeWindows().StaleSummaries = true;

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("after switching developer mode and Back the overview does not show 'Developer mode off' (still 'Developer mode on'); ", r.Detail);
        Assert.False(_config.DeveloperMode);
    }

    [Fact]
    public async Task DevOff_ChatStaysInAudioFilesOnly_FailsAndTheModeComesBack()
    {
        DevModeWindows().ChatAlways = true;

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("in Audio Files Only mode the Settings overview shows 'Chat' without live generation", r.Detail);
        Assert.Contains("bubbles + page:settings/next: the page '3D audio' is not shown", r.Detail);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
    }

    [Fact]
    public async Task DevOff_NoneModeLineMissingOnTheBackendTab_Fails()
    {
        DevModeWindows().NoneLineMissing = true;

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"the Engine tab in Audio Files Only mode does not show '{FakeConfigWindow.NoneModeLine}'.", r.Detail);
    }

    [Fact]
    public async Task DevOff_ModeSwitchWithTheVoicesTabActiveClosesTheWindow_FailsAndPutsTheModeBack()
    {
        var cfg = DevModeWindows();
        var config = _windows[OwnedWindowIds.Config];
        var liveGen = _config.HasLiveGeneration;
        _afterFramework = () =>
        {
            if (_config.HasLiveGeneration != liveGen && cfg.Tab == NativeConfigWindow.VoicesTabStep) config.Open = false;
            liveGen = _config.HasLiveGeneration;
        };

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("switching to Audio Files Only with the Voices tab active closed the config window.", r.Detail);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
    }

    [Fact]
    public async Task DevOff_VanishedVoicesTabDoesNotFallBackToHome_Fails()
    {
        DevModeWindows().NoHomeFallback = true;

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("switching to Audio Files Only on the Voices tab: Home is not shown ('What is voiced', 'Last spoken line' missing)", r.Detail);
        Assert.Contains("switching developer mode off on the Developer tab: Home is not shown ('What is voiced', 'Last spoken line' missing)", r.Detail);
    }

    [Fact]
    public async Task DevOff_GameDataToolsButtonTakesAClickWithoutLiveGeneration_Fails()
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        DevModeWindows().GameDataToolsWithoutLiveGen = true;

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("with developer mode the Game Data Tools button took a click without live generation", r.Detail);
        Assert.False(_windows[OwnedWindowIds.GameDataTools].Open);
    }

    [Theory]
    [InlineData(true, true, true, null)]
    [InlineData(true, false, false, "the Game Data Tools button refused the click")]
    [InlineData(true, true, false, "the Game Data Tools button did not open the window")]
    [InlineData(false, false, false, null)]
    [InlineData(false, true, true, "the Game Data Tools button took a click without live generation")]
    [InlineData(false, false, true, "Game Data Tools opened without live generation")]
    public void GameDataToolsClickProblem_OpensWithLiveGeneration_RefusedWithout(bool liveGen, bool clicked, bool opened, string? expected) =>
        Assert.Equal(expected, UiStage.GameDataToolsClickProblem(liveGen, clicked, opened));

    [Fact]
    public async Task DevOff_StartsInAudioFilesOnly_PassesAndNamesTheSkippedRound()
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        DevModeWindows();

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("Audio Files Only round not run: the run has no live generation to switch away from", r.Detail);
    }

    // -- parts panel-ends, voice-pack, audio-package --

    /// <summary>The config window of <see cref="DevModeWindows"/>; its fault fields break one panel end.</summary>
    private FakeConfigWindow PackageWindows() => DevModeWindows();

    [Fact]
    public async Task PanelEnds_LastControlsVisibleAtTheEnd_Pass_AndFoldsBack()
    {
        var cfg = PackageWindows();

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("Dialogue, NPC Bubbles, Chat, 3D audio, Text, Storage and sharing, Reset Data, Developer mode, Pronunciation list, " +
                        "Home, Developer, Characters, Characters page, Voice pack, Game voice reference, Local instance, Local instance ([-] Advanced).", r.Detail);
        foreach (var step in new[] { NativeConfigWindow.PronunciationPageStep, NativeConfigWindow.HomeTabStep, NativeConfigWindow.HomeScrollEndStep,
                     NativeConfigWindow.HomeScrollStartStep, NativeConfigWindow.CharactersTabStep, NativeConfigWindow.DeveloperTabStep })
            Assert.Contains(step, cfg.StepsRun);
        Assert.DoesNotContain(NativeConfigWindow.SettingsPageStep("help"), cfg.StepsRun);
        Assert.False(cfg.HomeAtEnd);
        Assert.False(cfg.VoiceSourcesShown);
        Assert.False(cfg.VoiceSourcesAtEnd);
        Assert.Contains(NativeConfigWindow.VoiceSourcesScrollEndStep, cfg.StepsRun);
        Assert.False(cfg.AdvancedExpanded);
        Assert.Contains(E2eBackendTab.AdvancedOpenStep, cfg.StepsRun);
        Assert.False(cfg.AtEnd);
        Assert.Null(cfg.Page);
        Assert.Null(cfg.Characters.PageName);
        Assert.Equal(0, cfg.Characters.List.First);
    }

    [Fact]
    public async Task PanelEnds_NoCharacterMapped_PageNotedAsNotChecked_Pass()
    {
        PackageWindows().Characters.Npcs = [];

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.EndsWith("(Characters page not checked: no character mapped).", r.Detail);
    }

    [Fact]
    public async Task PanelEnds_CharactersFooterCounterCutOff_Fails()
    {
        PackageWindows().Characters.CounterCutOff = true;

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("Characters scrolled to its end cuts its clip counter '0 / 0 clips' off.", r.Detail);
    }

    [Fact]
    public async Task PanelEnds_CharacterPageDeleteSavedCutOff_Fails()
    {
        PackageWindows().Characters.DeleteCutOff = true;

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("Characters page scrolled to its end cuts its last control 'Delete saved' off.", r.Detail);
    }

    [Fact]
    public async Task PanelEnds_AudioFilesOnly_ChatPageNotJudged_Pass()
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        var cfg = PackageWindows();

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("Dialogue, NPC Bubbles, 3D audio, Text, Storage and sharing, Reset Data, Developer mode, Home,", r.Detail);
        Assert.DoesNotContain(NativeConfigWindow.SettingsPageStep(SettingsPageView.Chat), cfg.StepsRun);
        Assert.DoesNotContain(NativeConfigWindow.PronunciationPageStep, cfg.StepsRun);
        Assert.Null(cfg.Page);
    }

    [Theory]
    [InlineData(SettingsPageView.Chat, "Chat scrolled to its end cuts its last control 'Voice cross-world linkshells' off")]
    [InlineData(SettingsPageView.Storage, "Storage and sharing scrolled to its end cuts its last control 'No package operation run yet.' off")]
    [InlineData(SettingsPageView.Developer, "Developer mode scrolled to its end cuts its last control 'Shows maintainer tools: Developer tab (logs, Game Data Tools), custom engine data.' off")]
    [InlineData(SettingsPageView.Text, "Text scrolled to its end cuts its last control 'Pronunciation list' off")]
    [InlineData("home", "Home scrolled to its end cuts its last control '/ek opens this window - /ekt toggles voicing' off")]
    [InlineData("developer-tools", "Developer scrolled to its end cuts its last control 'Game Data Tools' off")]
    [InlineData("engine", "Local instance scrolled to its end cuts its last control '[+] Advanced' off")]
    [InlineData("engine-advanced", "Local instance ([-] Advanced) scrolled to its end cuts its last control 'Install only custom data' off")]
    public async Task PanelEnds_SettingsPageLastControlCutOff_FailsNamingThePage(string page, string expected)
    {
        PackageWindows().CutOffPage = page;

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal(expected + ".", r.Detail);
    }

    [Theory]
    [InlineData(SettingsPageView.Dialogue, "Dialogue does not show its last control 'Streaming generation (play audio before full text is generated)'")]
    [InlineData(SettingsPageView.ThreeD, "3D audio does not show its last control 'Audible range'")]
    [InlineData(SettingsPageView.Reset, "Reset Data does not show its last control 'Wipe database & local audio'")]
    [InlineData(SettingsPageView.Pronunciation, "Pronunciation list does not show its last control 'Add'")]
    [InlineData("developer-tab", "Developer does not show its last control 'Always jump to bottom'")]
    [InlineData("engine-advanced", "Local instance ([-] Advanced) does not show its last control 'Install only custom data'")]
    public async Task PanelEnds_SettingsPageDropsItsLastControl_FailsNamingThePage(string page, string expected)
    {
        PackageWindows().MissingLastPage = page;

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal(expected + ".", r.Detail);
    }

    [Theory]
    [InlineData("Voice pack")]
    [InlineData("Game voice reference")]
    public async Task PanelEnds_OnlyTheOtherVoiceSourcesPanelShowsIdle_FailsNamingThePanel(string cutOff)
    {
        PackageWindows().VoiceSourcesCutOff = cutOff;

        var r = await RunPart("panel-ends");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"{cutOff} scrolled to its end cuts its last control 'Idle' off.", r.Detail);
    }

    /// <summary>
    /// A local engine whose voice folder holds one sample; Download asks (unless <paramref name="asks"/> is false), the
    /// confirm replaces the folder with <paramref name="packVoices"/> samples, and the voice list then lists
    /// <paramref name="listed"/> voices (default: all of them). The download runs (mode buttons greyed) until the voice sources
    /// are shown again; with <paramref name="endsAtOnce"/> it is over before anyone looks.
    /// </summary>
    private string VoicePackSetup(bool asks = true, int packVoices = 3, int? listed = null, bool endsAtOnce = false)
    {
        PackageWindows();
        var root = Path.Combine(Path.GetTempPath(), "ek-vp-" + Guid.NewGuid().ToString("N"));
        _cleanup.Add(root);
        _config.TtsInstallRoot = root;
        var folder = VoicePackTarget.For(_config).EngineFolder!;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Old.wav"), "old");
        _voiceList = Voices(1);

        _windows.Windows[NativeConfigWindow.VoicePackConfirmId] = new FakeWindows.Window();
        var confirm = _windows[NativeConfigWindow.VoicePackConfirmId];
        confirm.Texts = ["Replace the voices?", $"Replaces the voices in {folder}."];
        var config = _windows[OwnedWindowIds.Config];
        var cfg = _cfg;
        var running = false;
        cfg.ModesLocked = () => running;
        var showSources = config.Steps[NativeConfigWindow.VoiceSourcesStep];
        config.Steps[NativeConfigWindow.VoiceSourcesStep] = () =>
        {
            showSources();
            cfg.VoicePackDone |= running;
            running = false;
        };
        config.Steps[NativeConfigWindow.VoicePackDownloadStep] = () => confirm.Open = asks;
        config.Steps[NativeConfigWindow.VoicePackConfirmStep] = () =>
        {
            if (!confirm.Open) return;
            confirm.Open = false;
            Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            for (var i = 0; i < packVoices; i++)
            {
                File.WriteAllText(Path.Combine(folder, $"Voice{i}.wav"), "wav");
                File.WriteAllText(Path.Combine(folder, $"Voice{i}.txt"), "text");
            }
            foreach (var required in E2eVoicePackFiles.Required) File.WriteAllText(Path.Combine(folder, required), "x");
            _voiceList = Voices(listed ?? packVoices);
            running = !endsAtOnce;
            cfg.VoicePackDone = endsAtOnce;
        };
        return folder;
    }

    private readonly List<string> _cleanup = [];

    public void Dispose()
    {
        foreach (var dir in _cleanup.Where(Directory.Exists)) Directory.Delete(dir, true);
    }

    [Fact]
    public async Task VoicePack_AsksCancelKeepsFolderConfirmReplaces_Pass()
    {
        var folder = VoicePackSetup();

        var r = await RunPart("voice-pack");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains($"Download asked first ('Replaces the voices in {folder}.')", r.Detail);
        Assert.Contains("the voice list lists all 3", r.Detail);
        Assert.EndsWith("during the download every mode button was greyed and none gold, afterwards only 'Local TTS' is gold.", r.Detail);
        Assert.False(File.Exists(Path.Combine(folder, "Old.wav")));
        Assert.False(_windows[NativeConfigWindow.VoicePackConfirmId].Open);
        Assert.Contains(NativeConfigWindow.VoiceSourcesStep, _cfg.StepsRun);
        Assert.False(_cfg.VoiceSourcesShown);
    }

    [Fact]
    public async Task VoicePack_DownloadDoesNotAsk_Fails()
    {
        var folder = VoicePackSetup(asks: false);

        var r = await RunPart("voice-pack");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("did not ask 'Replace the voices?'", r.Detail);
        Assert.True(File.Exists(Path.Combine(folder, "Old.wav")));
    }

    [Fact]
    public async Task VoicePack_DownloadOverBeforeTheRead_Fails()
    {
        VoicePackSetup(endsAtOnce: true);

        var r = await RunPart("voice-pack");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("locked mode buttons not seen during the download: 'Local TTS' is gold; 'Local TTS' is not greyed (opacity 1.00)", r.Detail);
        Assert.EndsWith("(the download was over right after the read).", r.Detail);
    }

    [Fact]
    public async Task VoicePack_SelectedModeStaysGoldDuringTheDownload_Fails()
    {
        VoicePackSetup();
        _cfg!.Adjust = t => t.Text == "Local TTS" ? t with { Color = EngineChoiceView.SelectedTextRgba } : t;

        var r = await RunPart("voice-pack");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("locked mode buttons not seen during the download: 'Local TTS' is gold (", r.Detail);
    }

    [Fact]
    public async Task VoicePack_ModeButtonsStayGreyedAfterTheDownload_Fails()
    {
        VoicePackSetup();
        _cfg!.ModesLocked = () => true;

        var r = await RunPart("voice-pack");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("mode buttons after the download: 'Local TTS' is selected but not gold; 'Local TTS' is greyed (opacity 0.24)", r.Detail);
    }

    [Fact]
    public async Task VoicePack_VoiceListMissesSamples_Fails()
    {
        VoicePackSetup(packVoices: 3, listed: 2);

        var r = await RunPart("voice-pack");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("the voice list lists 2 voice(s), the folder holds 3 sample(s)", r.Detail);
    }

    [Fact]
    public async Task VoicePack_RemoteEngine_Skipped()
    {
        PackageWindows();
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;

        var r = await RunPart("voice-pack");

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
    }

    /// <summary>Export writes the typed path and reports; Import reports <paramref name="importFailed"/> failed clips.</summary>
    private (List<AlltalkInstanceType> Modes, Func<string?> Package) AudioPackageSetup(bool exportUsable = true, int importFailed = 0)
    {
        var cfg = PackageWindows();
        var config = _windows[OwnedWindowIds.Config];
        string? typed = null;
        var modes = new List<AlltalkInstanceType>();
        var package = Path.Combine(Path.GetTempPath(), $"ek-e2e-{E2eStateStoreTests.State().Id}.ekpack");
        config.Steps[Echokraut.Windows.E2eUi.E2eSweepSteps.TypeStep(NativeConfigWindow.PackagePathField, package)] = () => typed = package;
        config.Controls = () =>
        [
            new OwnedWindowControl(NativeConfigWindow.PackageExportControl, OwnedWindowControlKind.Button, [], "Export Package", 0, 1, exportUsable ? 1 : 0),
            new OwnedWindowControl(NativeConfigWindow.PackageImportControl, OwnedWindowControlKind.Button, [], "Import Package", 0, 1, 1),
        ];
        config.Steps[NativeConfigWindow.PackageExportStep] = () =>
        {
            modes.Add(_config.EchokrauTts.InstanceType);
            if (typed == null) return;
            File.WriteAllText(typed, "pack");
            cfg.PackageOutput = $"Package written: {typed}\nFiles: 2";
        };
        config.Steps[NativeConfigWindow.PackageImportStep] = () =>
            cfg.PackageOutput = $"Package imported\nClips: 2 · Already present: 2 · Failed: {importFailed}";
        return (modes, () => typed);
    }

    [Fact]
    public async Task AudioPackage_ExportAndImportInAudioFilesOnly_Pass_ModeBackAndPackageGone()
    {
        var (modes, typed) = AudioPackageSetup();

        var r = await RunPart("audio-package");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal([AlltalkInstanceType.None], modes);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
        Assert.Equal(TTSBackends.EchokrauTTS, _config.BackendSelection);
        Assert.False(File.Exists(typed()));
        Assert.False(_windows[OwnedWindowIds.Config].Open);
    }

    [Fact]
    public async Task AudioPackage_ExportDimmedInAudioFilesOnly_Fails()
    {
        AudioPackageSetup(exportUsable: false);

        var r = await RunPart("audio-package");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains($"'{NativeConfigWindow.PackageExportControl}' is not usable in Audio Files Only mode", r.Detail);
        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
    }

    [Fact]
    public async Task AudioPackage_ImportReportsFailures_Fails()
    {
        AudioPackageSetup(importFailed: 1);

        var r = await RunPart("audio-package");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("Import reports failed clips", r.Detail);
    }

    [Fact]
    public async Task DevOff_GameDataToolsButtonWithoutTheMode_Fails()
    {
        DevModeWindows(gameDataToolsAlways: true);

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("without developer mode the Developer tab's Game Data Tools button is offered", r.Detail);
        Assert.DoesNotContain("with developer mode the Developer tab's Game Data Tools button", r.Detail);
        Assert.False(_windows[OwnedWindowIds.GameDataTools].Open);
    }

    [Fact]
    public async Task DevOff_SwitchClosesTheOpenConfigWindow_FailsNamingTheSwitch()
    {
        DevModeWindows();
        var config = _windows[OwnedWindowIds.Config];
        var lastMode = _config.DeveloperMode;
        _afterFramework = () =>
        {
            if (_config.DeveloperMode != lastMode) config.Open = false;
            lastMode = _config.DeveloperMode;
        };

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("switching developer mode off closed the config window", r.Detail);
        Assert.Contains("switching developer mode on closed the config window", r.Detail);
        Assert.False(_config.DeveloperMode);
    }

    [Fact]
    public async Task DevOff_DevWindowsOpenWithoutTheMode_FailsNamingEach()
    {
        DevModeWindows();
        _windows.DeveloperMode = null;

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        foreach (var id in new[] { OwnedWindowIds.GameDataTools, OwnedWindowIds.GameVoiceCharacters, OwnedWindowIds.GameVoiceCharacterDetail })
            Assert.Contains($"without developer mode opening {id} answered 'opened' instead of '{id} needs developer mode'", r.Detail);
        Assert.Contains($"{OwnedWindowIds.GameVoiceCharacters} stayed open after switching developer mode off", r.Detail);
    }

    [Fact]
    public async Task DevOff_EkDataOpensGameDataToolsWithoutTheMode_Fails()
    {
        DevModeWindows();
        Task<bool> Leaky(string command)
        {
            if (command != "/ekdata") return Process(command);
            _commandsRun.Add(command);
            _windows[OwnedWindowIds.GameDataTools].Open = true;
            return Task.FromResult(true);
        }
        _windows.DeveloperMode = null;

        var r = await RunPart("dev-off", process: Leaky);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains($"/ekdata without developer mode opened {OwnedWindowIds.GameDataTools}", r.Detail);
    }

    [Fact]
    public async Task DevOff_DeveloperTabWithoutTheMode_Fails()
    {
        DevModeWindows(developerOffered: () => true);

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("without developer mode the Developer tab is offered", r.Detail);
    }

    [Theory]
    [InlineData("page:settings/reset", "Reload remote mappings")]
    [InlineData("page:settings/storage", "Auto-generate shareable alias variants for player-name dialog")]
    [InlineData("button:voices:sources", "Game voice characters...")]
    [InlineData("button:voices:sources", "Check the best clips with Whisper (slower, better)")]
    public async Task DevOff_ConfigDevControlWithoutTheMode_Fails(string tab, string label)
    {
        DevModeWindows(alwaysShown: (tab, label));

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"without developer mode {tab} shows '{label}'.", r.Detail);
    }

    [Fact]
    public async Task DevOff_BuilderCustomDataWithoutTheMode_Fails()
    {
        DevModeWindows(alwaysShown: ("builder", ""));

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("without developer mode the EchokrauTTS local section shows 'Install only custom data'.", r.Detail);
    }

    [Fact]
    public async Task DevOff_CustomDataSet_HintMissingWithoutTheMode_Fails()
    {
        _config.EchokrauTts.CustomModelUrl = "https://example.org/model.zip";
        DevModeWindows();

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("without developer mode the custom-data hint is missing.", r.Detail);
    }

    [Fact]
    public async Task DevOff_CharacterPageShowsTheGameVoiceButton_FailsWithoutPressingIt()
    {
        DevModeWindows(pageButtonAlways: true);

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("without developer mode the character page shows the game-voice button 'Create game voice character'.", r.Detail);
        Assert.False(_windows[OwnedWindowIds.GameVoiceCharacterDetail].Open);
    }

    [Fact]
    public async Task DevOff_CharacterPageRunsTheGameVoiceActionWithoutTheButton_Fails()
    {
        DevModeWindows(pageActionAlways: true);

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"without developer mode the character page runs {OwnedWindowActions.CharacterGameVoice}.", r.Detail);
    }

    [Fact]
    public async Task DevOff_NoMappedNpc_PassesAndNamesTheSkippedCheck()
    {
        DevModeWindows();
        _npcNames = [];

        var r = await RunPart("dev-off");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.EndsWith("(character page not checked: no mapped NPC in the client language).", r.Detail);
    }

    [Theory]
    [InlineData(true, true, null)]
    [InlineData(true, false, "without developer mode page:settings/developer scrolled to its end cuts 'Developer mode' off")]
    [InlineData(false, true, "without developer mode page:settings/developer does not show 'Developer mode'")]
    public void DevControlProblems_DeveloperPageCheckboxBesideTheSameTitleMustBeInsideTheScrolledPanel(bool checkbox, bool inClip,
        string? expected)
    {
        var label = Echokraut.Localization.Loc.S(DeveloperModeView.CheckboxLabel);
        // The page header's title reads like the checkbox and sits outside the scrolled panel.
        var title = new OwnedWindowText(label, 200, 120, false, 10, 40);
        var state = new OwnedWindowState(OwnedWindowIds.Config, true, true, Vector2.Zero, new Vector2(800, 600), new Vector2(1920, 1080),
            checkbox ? [title, new OwnedWindowText(label, 200, 120, false, 10, 580, InClip: inClip)] : [title]);

        var problems = UiStage.DevControlProblems(state, UiStage.DeveloperPageStep, dev: false).ToList();

        Assert.Equal(expected == null ? [] : [expected], problems);
    }

    // -- part controls: the config window's picks and sliders --

    private int _volume;
    private int _range;

    /// <summary>
    /// The main window's controls: the package-language pick (Storage and sharing page), the reset-target pick (Reset
    /// page), the volume slider (Home) and the 3D range slider (3D audio page), each label drawn only on its page. A slide
    /// writes the option at once; a reopened window builds its sliders from the options, or with
    /// <paramref name="rangeKeptOnReopen"/> false the 3D slider from the value of its first build.
    /// </summary>
    private List<string> ControlsWindow(bool rangeKeptOnReopen = true)
    {
        var run = new List<string>();
        var config = _windows[OwnedWindowIds.Config];
        string? page = null;
        var picks = new Dictionary<string, (string Page, string[] Options, int Selected)>
        {
            ["package-language"] = (SettingsPageView.Storage, ["All", "English"], 0),
            [NativeConfigWindow.ResetTargetControl] = (SettingsPageView.Reset, ["Mapped NPCs", "Mapped players", "Mapped bubbles"], 0),
        };
        foreach (var id in new[] { SettingsPageView.Storage, SettingsPageView.Reset, SettingsPageView.ThreeD })
        {
            var step = NativeConfigWindow.SettingsPageStep(id);
            config.Steps[step] = () => { page = id; run.Add(step); };
        }
        config.Steps[NativeConfigWindow.SettingsBackStep] = () => { page = null; run.Add(NativeConfigWindow.SettingsBackStep); };
        config.Steps[NativeConfigWindow.HomeTabStep] = () => { page = "home"; run.Add(NativeConfigWindow.HomeTabStep); };
        config.Offers = step => step != NativeConfigWindow.SettingsBackStep || page is not (null or "home");
        foreach (var (name, pick) in picks)
            for (var i = 0; i < pick.Options.Length; i++)
            {
                var (control, index) = (name, i);
                config.Steps[$"pick:{name}:{i}"] = () => { picks[control] = picks[control] with { Selected = index }; run.Add($"pick {control} {index}"); };
            }
        for (var v = 0; v <= 200; v++)
        {
            var value = v;
            config.Steps[$"slide:global-volume={v}"] = () =>
            {
                _volume = value;
                _config.GlobalVolume = value / 100f;
                run.Add($"slide global-volume {value} on {page ?? "overview"}");
            };
            if (v > 100) continue;
            config.Steps[$"slide:{NativeConfigWindow.ThreeDRangeControl}={v}"] = () =>
            {
                _range = value;
                _config.Voice3DAudibleRange = value / 100f;
                run.Add($"slide 3d-range {value} on {page ?? "overview"}");
            };
        }
        var firstBuild = SettingsPageView.RangePercent(_config.Voice3DAudibleRange);
        config.OnOpen = () =>
        {
            page = null;
            _volume = (int)MathF.Round(_config.GlobalVolume * 100);
            _range = rangeKeptOnReopen ? SettingsPageView.RangePercent(_config.Voice3DAudibleRange) : firstBuild;
        };
        config.Items = () => picks.Values.Where(p => p.Page == page)
            .Select((p, i) => new OwnedWindowText(p.Options[p.Selected], 300, 50, false, 0, i * 30)).ToList();
        config.Controls = () =>
        [
            .. picks.Select(pair => new OwnedWindowControl(pair.Key, OwnedWindowControlKind.Pick, pair.Value.Options,
                pair.Value.Options[pair.Value.Selected], 0, 0, 0)),
            new OwnedWindowControl("global-volume", OwnedWindowControlKind.Slider, [], null, 0, 200, _volume),
            new OwnedWindowControl(NativeConfigWindow.ThreeDRangeControl, OwnedWindowControlKind.Slider, [], null, 0, 100, _range),
        ];
        return run;
    }

    [Fact]
    public async Task Controls_ConfigPicksOnTheirPages_SlidersMovedAndBack_3DRangeKeptAfterReopen()
    {
        _config.GlobalVolume = 1f;
        _config.Voice3DAudibleRange = 0.5f;
        var run = ControlsWindow();

        var r = await RunPart("controls");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.DoesNotContain("package-language", r.Detail);
        Assert.DoesNotContain("reset-target", r.Detail);
        Assert.DoesNotContain("3d-range", r.Detail);
        Assert.DoesNotContain("global-volume", r.Detail);
        Assert.Equal(
        [
            "page:settings/storage", "pick package-language 1", "pick package-language 0",
            "page:settings/reset", "pick reset-target 1", "pick reset-target 2", "pick reset-target 0", "page:settings/back",
        ], run.Take(8));
        // Moved on its page to min, max, middle and back, then to a value it did not hold for the reopen check.
        Assert.Equal(["slide 3d-range 0 on 3d", "slide 3d-range 100 on 3d", "slide 3d-range 50 on 3d", "slide 3d-range 50 on 3d",
            "slide 3d-range 51 on 3d"], run.Where(l => l.StartsWith("slide 3d-range", StringComparison.Ordinal)));
        // Global volume lives on Home: moved there to min, max, middle and back.
        Assert.Equal(["slide global-volume 0 on home", "slide global-volume 200 on home", "slide global-volume 100 on home",
            "slide global-volume 100 on home"], run.Where(l => l.StartsWith("slide global-volume", StringComparison.Ordinal)));
        Assert.Equal((1f, 0.5f), (_config.GlobalVolume, _config.Voice3DAudibleRange));
        Assert.False(_config.DeveloperMode);
    }

    [Fact]
    public async Task Controls_3DRangeNotKeptAfterReopen_Fails()
    {
        _config.Voice3DAudibleRange = 0.5f;
        ControlsWindow(rangeKeptOnReopen: false);

        var r = await RunPart("controls");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("3d-range after reopen: shows 50 instead of 51", r.Detail);
        Assert.DoesNotContain("3d-range ->", r.Detail);
        Assert.Equal(0.5f, _config.Voice3DAudibleRange);
    }

    [Theory]
    [InlineData(0, 100, 50, 51)]
    [InlineData(0, 100, 20, 50)]
    [InlineData(0, 1, 0, 1)]
    [InlineData(5, 5, 5, 4)]
    public void OtherSliderValue_MiddleUnlessCurrent(int min, int max, int current, int expected) =>
        Assert.Equal(expected, UiStage.OtherSliderValue(min, max, current));

    // -- Settings overview and pages --

    private static OwnedWindowState ConfigState(params string[] texts) =>
        new(OwnedWindowIds.Config, true, true, Vector2.Zero, new Vector2(800, 600), new Vector2(1920, 1080),
            texts.Select((t, i) => new OwnedWindowText(t, 300, 50, false, 0, i * 20)).ToList());

    private string[] OverviewTexts(bool liveGen) =>
        SettingsPageView.OverviewSections(liveGen).SelectMany(s => new[] { s.LabelKey, SettingsPageView.Summary(s.Id, _config, liveGen) }).ToArray();

    [Fact]
    public void OverviewProblems_EverySectionAndSummary_None()
    {
        Assert.Empty(UiStage.OverviewProblems(ConfigState(OverviewTexts(true)), _config, liveGen: true));
    }

    [Fact]
    public void OverviewProblems_SummaryCutWithAnEllipsis_CountsByItsPrefix()
    {
        _config.VoiceDialogue = true;
        var texts = OverviewTexts(true).Select(t => t.StartsWith("Dialogue on, battle", StringComparison.Ordinal) ? "Dialogue on, batt..." : t).ToArray();

        Assert.Contains("Dialogue on, batt...", texts);
        Assert.Empty(UiStage.OverviewProblems(ConfigState(texts), _config, liveGen: true));
    }

    [Fact]
    public void OverviewProblems_WrongSummaryAndChatWithoutLiveGeneration_Named()
    {
        _config.VoiceBubble = true;
        _config.VoiceBubblesInCity = false;
        var texts = OverviewTexts(false).Select(t => t == "Bubbles on, in cities off" ? "Bubbles on, in cities on" : t).Append("Chat").ToArray();

        var problems = UiStage.OverviewProblems(ConfigState(texts), _config, liveGen: false).ToList();

        Assert.Equal(["the Settings overview does not show the summary 'Bubbles on, in cities off' of 'NPC Bubbles'",
            "the Settings overview shows 'Chat' without live generation"], problems);
    }

    [Fact]
    public void PageProblems_HeaderAndOnlyItsTitle_None_ElseNamed()
    {
        Assert.Empty(UiStage.PageProblems(ConfigState("Back", "3D audio", "Previous", "Next", "Audible range"), SettingsPageView.ThreeD, false));

        var problems = UiStage.PageProblems(ConfigState("Back", "Chat", "Next"), SettingsPageView.ThreeD, true).ToList();

        Assert.Equal(["the page '3D audio' shows no 'Previous'", "the page '3D audio' is not shown",
            "instead of the page '3D audio' the window shows 'Chat'"], problems);
    }

    [Fact]
    public void SettingsPageLastControl_ChatEndsWithTheLastChannel_DeveloperWithTheHint_TextWithThePronunciationButton()
    {
        Assert.Equal("Voice cross-world linkshells", UiStage.SettingsPageLastControl(SettingsPageView.Chat, true));
        Assert.Equal("No package operation run yet.", UiStage.SettingsPageLastControl(SettingsPageView.Storage, true));
        Assert.Equal(DeveloperModeView.CheckboxHint, UiStage.SettingsPageLastControl(SettingsPageView.Developer, true));
        Assert.Equal("Pronunciation list", UiStage.SettingsPageLastControl(SettingsPageView.Text, true));
        Assert.Equal("Remove punctuation (may reduce speech hallucinations)", UiStage.SettingsPageLastControl(SettingsPageView.Text, false));
        Assert.Equal("Add", UiStage.SettingsPageLastControl(SettingsPageView.Pronunciation, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiStage.SettingsPageLastControl("help", true));
    }

    [Fact]
    public void MainTabEnds_HomeFooterDeveloperToolRowAndLogOptions()
    {
        Assert.Equal(
        [
            (NativeConfigWindow.HomeTabStep, "Home", "list:home:end", "list:home:start", "/ek opens this window - /ekt toggles voicing"),
            (NativeConfigWindow.DeveloperTabStep, "Developer", null, null, "Game Data Tools|Clear logs|Always jump to bottom"),
        ], UiStage.MainTabEnds.Select(t => (t.TabStep, t.LabelKey, t.EndStep, t.StartStep, string.Join("|", t.LastKeys))));
    }

    [Fact]
    public void HomeProblem_HomeLabels_None_ElseNamesTheMissingOnes()
    {
        Assert.Null(UiStage.HomeProblem(ConfigState("Playback", "What is voiced", "Last spoken line")));
        Assert.Equal("Home is not shown ('Last spoken line' missing)", UiStage.HomeProblem(ConfigState("What is voiced")));
    }

    // ── dropdown-close ──────────────────────────────────────────────────────

    /// <summary>What a faulty build leaves behind after a switch or close of an open dropdown.</summary>
    private enum Leak { None, Open, Slots, Collision, NotClosed }

    /// <summary>
    /// The window manager's side of the dropdown probes: windows with registered dropdowns, declared cases and skips; an
    /// open dropdown takes both free focus slots and puts its collision node on the root, a switch or close collapses it
    /// unless <see cref="Fault"/> says otherwise (per case, path and round = the n-th call of that path for that case).
    /// </summary>
    private sealed class DropDownRig
    {
        public sealed class Win
        {
            public bool Open;
            public List<string> Registered = [];
            public List<OwnedWindowDropDownCase> Cases = [];
            public List<OwnedWindowDropDownSkip> Skips = [];
            public readonly List<string> OpenNow = [];
            public HashSet<string> OpensHidden = [];
            public HashSet<string> RefusesOpen = [];
            public HashSet<string> OpensNothing = [];
            public int LeftSlots;
            public int LeftCollision;
            public const int BaseSlots = 1;

            public OwnedWindowDropDowns State(string id) => new(id, Registered, OpenNow.ToList(),
                OpenNow.Where(OpensHidden.Contains).ToList(), Open ? BaseSlots + 2 * OpenNow.Count + LeftSlots : -1,
                OpenNow.Count + LeftCollision, Open);
        }

        public readonly Dictionary<string, Win> Windows = new();
        public readonly OwnedWindowsService Service = new();
        public readonly List<string> Events = [];
        public Func<string, string, int, Leak> Fault = (_, _, _) => Leak.None;
        private readonly Dictionary<(string, string), int> _calls = new();

        public bool TalkVisible;
        public readonly Win Talk = new();
        /// <summary>Talk hides after this many dropdown reads once its dropdown is open; null = never.</summary>
        public int? TalkHidesAfter;
        public bool TalkHideLeavesOpen;
        public Action? OnTalkRead;

        public DropDownRig()
        {
            foreach (var id in new[] { OwnedWindowIds.Config, OwnedWindowIds.FirstTime, OwnedWindowIds.GameDataTools,
                         OwnedWindowIds.GameVoiceCharacters, OwnedWindowIds.GameVoiceCharacterDetail })
                Windows[id] = new Win();
            Service.ProbeRequested += Handle;
        }

        public Win this[string id] => Windows[id];

        /// <summary>One case with these switches, registered.</summary>
        public void Case(string window, string name, params string[] switches)
        {
            this[window].Registered.Add(name);
            this[window].Cases.Add(new OwnedWindowDropDownCase(name, switches));
        }

        public void Skip(string window, string name, string reason)
        {
            this[window].Registered.Add(name);
            this[window].Skips.Add(new OwnedWindowDropDownSkip(name, reason));
        }

        private Leak Next(string name, string path)
        {
            var call = _calls.GetValueOrDefault((name, path)) + 1;
            _calls[(name, path)] = call;
            return Fault(name, path, call);
        }

        private static void Apply(Win w, string name, Leak leak)
        {
            if (leak != Leak.Open) w.OpenNow.Remove(name);
            if (leak == Leak.Slots) w.LeftSlots += 2;
            if (leak == Leak.Collision) w.LeftCollision += 1;
        }

        private void OpenWindow(Win w, string id)
        {
            // The window is rebuilt in OnSetup: nothing of the old nodes is left.
            w.Open = true;
            w.OpenNow.Clear();
            w.LeftSlots = 0;
            w.LeftCollision = 0;
            Events.Add($"open {id}");
        }

        private void Handle(OwnedWindowsProbe p)
        {
            p.Handled = true;
            if (p.Kind == OwnedWindowProbeKind.Snapshot)
            {
                p.Windows = Windows.Select(entry => new OwnedWindowState(entry.Key, entry.Value.Open, entry.Value.Open,
                    new Vector2(100, 100), new Vector2(400, 300), new Vector2(1920, 1080), [])).ToList();
                return;
            }
            if (p.WindowId == OwnedWindowIds.Talk)
            {
                HandleTalk(p);
                return;
            }
            var w = Windows[p.WindowId!];
            switch (p.Kind)
            {
                case OwnedWindowProbeKind.Open: OpenWindow(w, p.WindowId!); break;
                case OwnedWindowProbeKind.Close:
                case OwnedWindowProbeKind.CloseCallback:
                    if (p.Kind == OwnedWindowProbeKind.CloseCallback && !w.Open) { p.Error = $"{p.WindowId} is not open"; break; }
                    var open = w.OpenNow.FirstOrDefault();
                    var leak = open != null ? Next(open, p.Kind.ToString()) : Leak.None;
                    if (open != null) Apply(w, open, leak);
                    var stays = leak == Leak.NotClosed;
                    p.DropDowns = w.State(p.WindowId!) with { AddonVisible = stays };
                    if (!stays)
                    {
                        w.Open = false;
                        w.OpenNow.Clear();
                    }
                    Events.Add($"close {p.WindowId}");
                    break;
                case OwnedWindowProbeKind.DropDowns: p.DropDowns = w.State(p.WindowId!); break;
                case OwnedWindowProbeKind.SweepSteps:
                    p.DropDownCases = w.Cases;
                    p.Skips = w.Skips;
                    p.Steps = w.Cases.SelectMany(c => new[] { DropDownSteps.Open(c.Name), DropDownSteps.Close(c.Name) }).ToList();
                    break;
                case OwnedWindowProbeKind.RunStep: p.Error = Run(w, p.WindowId!, p.Step!); break;
            }
        }

        private string? Run(Win w, string id, string step)
        {
            if (!w.Open) return $"{id} is not open";
            if (id == OwnedWindowIds.GameVoiceCharacters && step == UiStage.OpenFirstGameVoiceDetailStep)
            {
                OpenWindow(this[OwnedWindowIds.GameVoiceCharacterDetail], OwnedWindowIds.GameVoiceCharacterDetail);
                return null;
            }
            if (DropDownSteps.NameOf(step) is { } name)
            {
                if (step == DropDownSteps.Close(name)) { w.OpenNow.Remove(name); return null; }
                if (w.RefusesOpen.Contains(name)) return $"step {step} refused";
                if (!w.OpensNothing.Contains(name) && !w.OpenNow.Contains(name)) w.OpenNow.Add(name);
                return null;
            }
            var (switched, switchId) = DropDownSteps.ParseSwitch(step);
            if (switched == null) return $"no step {step}";
            Apply(w, switched, Next(switched, switchId!));
            return null;
        }

        private void HandleTalk(OwnedWindowsProbe p)
        {
            switch (p.Kind)
            {
                case OwnedWindowProbeKind.DropDowns:
                    OnTalkRead?.Invoke();
                    if (TalkVisible && Talk.OpenNow.Count > 0 && TalkHidesAfter != null && --TalkHidesAfter <= 0)
                    {
                        TalkVisible = false;
                        if (!TalkHideLeavesOpen) Talk.OpenNow.Clear();
                    }
                    Talk.Open = TalkVisible;
                    p.DropDowns = Talk.State(OwnedWindowIds.Talk);
                    break;
                case OwnedWindowProbeKind.SweepSteps:
                    p.DropDownCases = Talk.Cases;
                    p.Skips = Talk.Skips;
                    break;
                case OwnedWindowProbeKind.RunStep:
                    if (DropDownSteps.NameOf(p.Step!) is not { } name) { p.Error = $"Talk has no step {p.Step}"; break; }
                    if (p.Step == DropDownSteps.Open(name)) Talk.OpenNow.Add(name);
                    else Talk.OpenNow.Remove(name);
                    break;
                default:
                    p.Error = $"Talk answers only DropDowns, SweepSteps and RunStep, not {p.Kind}";
                    break;
            }
        }
    }

    /// <summary>
    /// Every window with the minimum cases of the E2E config (EchokrauTTS: the engine selector is a skip; engine xtts: no
    /// engine option dropdown), one switch each.
    /// </summary>
    private static DropDownRig MinimumRig()
    {
        var rig = new DropDownRig();
        rig.Skip(OwnedWindowIds.Config, DropDownNames.Backend, "only EchokrauTTS is offered");
        foreach (var name in new[] { DropDownNames.Engine, DropDownNames.ResetTarget, DropDownNames.PackageLanguage,
                     DropDownNames.CharactersShow, DropDownNames.CharactersQuests, DropDownNames.PageVoice, DropDownNames.PageRace,
                     DropDownNames.PageGender })
            rig.Case(OwnedWindowIds.Config, name, DropDownSwitchIds.TopTab);
        rig.Skip(OwnedWindowIds.Config, DropDownNames.OmniVoiceSteps, "engine xtts does not show it");
        rig.Case(OwnedWindowIds.FirstTime, DropDownNames.Engine, DropDownSwitchIds.WizardBack);
        rig.Case(OwnedWindowIds.GameDataTools, DropDownNames.QuestType);
        rig.Case(OwnedWindowIds.GameVoiceCharacterDetail, DropDownNames.ContextLanguage, DropDownSwitchIds.DetailTab);
        return rig;
    }

    private static DropDownRig TalkRig()
    {
        var rig = MinimumRig();
        rig.TalkVisible = true;
        rig.Talk.Registered.Add(DropDownNames.TalkVoice);
        rig.Talk.Cases.Add(new OwnedWindowDropDownCase(DropDownNames.TalkVoice, []));
        return rig;
    }

    private Task<E2eStageReport> RunDropDownClose(DropDownRig rig) => RunPart("dropdown-close", windows: rig.Service);

    [Fact]
    public async Task DropDownClose_EveryCaseThreeRounds_OtherWindowAfterEveryClose_DetailListsSkips_Pass()
    {
        var rig = MinimumRig();

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains($"{OwnedWindowIds.Config}: 8 cases checked (engine, reset-target, package-language, characters:show, "
                        + "characters:quests, page-voice, page-race, page-gender), 24 switches run, 3 rounds, skipped backend "
                        + "(only EchokrauTTS is offered), omnivoice-steps (engine xtts does not show it)", r.Detail);
        Assert.Contains($"{OwnedWindowIds.FirstTime}: 1 cases checked (engine), 3 switches run, 3 rounds", r.Detail);
        Assert.Contains($"{OwnedWindowIds.GameDataTools}: 1 cases checked (quest-type), 0 switches run, 3 rounds", r.Detail);
        Assert.Contains($"{OwnedWindowIds.GameVoiceCharacterDetail}: 1 cases checked (context-language), 3 switches run, 3 rounds", r.Detail);
        Assert.EndsWith(UiStage.TalkNoAddon + ".", r.Detail);
        // 11 cases x 3 rounds x 2 close paths, each followed by the other own window of that window.
        var expectedOther = new Dictionary<string, string>
        {
            [OwnedWindowIds.Config] = OwnedWindowIds.GameVoiceCharacters,
            [OwnedWindowIds.FirstTime] = OwnedWindowIds.GameVoiceCharacters,
            [OwnedWindowIds.GameDataTools] = OwnedWindowIds.GameVoiceCharacters,
            [OwnedWindowIds.GameVoiceCharacterDetail] = OwnedWindowIds.Config,
        };
        var followed = 0;
        for (var i = 0; i + 1 < rig.Events.Count; i++)
        {
            var parts = rig.Events[i].Split(' ');
            if (parts[0] == "close" && expectedOther.TryGetValue(parts[1], out var other) && rig.Events[i + 1] == $"open {other}") followed++;
        }
        Assert.Equal(11 * UiStage.DropDownCloseRounds * 2, followed);
    }

    [Theory]
    [InlineData(false, SelfTestOutcome.Pass)]
    [InlineData(true, SelfTestOutcome.Fail)]
    public async Task DropDownClose_EngineSectionSkipped_PassesOnlyWithoutLocalHosting(bool localHosting, SelfTestOutcome expected)
    {
        _platform = localHosting ? TestHost.Windows : TestHost.MacOs;
        var rig = MinimumRig();
        foreach (var id in new[] { OwnedWindowIds.Config, OwnedWindowIds.FirstTime })
        {
            rig[id].Cases.RemoveAll(c => c.Name == DropDownNames.Engine);
            rig[id].Skips.Add(new OwnedWindowDropDownSkip(DropDownNames.Engine, "EchokrauTTS local section not shown (EchokrauTTS, Remote)"));
        }

        var r = await RunDropDownClose(rig);

        Assert.Equal(expected, r.Outcome);
        if (localHosting)
            Assert.StartsWith($"{OwnedWindowIds.Config}: checks 7 of its 8 minimum dropdowns, not engine (skipped: ", r.Detail);
        else
            Assert.Contains($"{OwnedWindowIds.FirstTime}: 0 cases checked (), 0 switches run, 3 rounds", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_AllTalkIsTheEngine_TheEngineSelectorIsAMinimumCase_ASkipFails()
    {
        _config.BackendSelection = TTSBackends.Alltalk;
        var rig = MinimumRig();

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"{OwnedWindowIds.Config}: checks 8 of its 9 minimum dropdowns, not backend (skipped: only EchokrauTTS is offered) (", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_AllTalkIsTheEngine_TheEngineSelectorCaseChecked_Pass()
    {
        _config.BackendSelection = TTSBackends.Alltalk;
        var rig = MinimumRig();
        rig[OwnedWindowIds.Config].Skips.RemoveAll(s => s.Name == DropDownNames.Backend);
        rig[OwnedWindowIds.Config].Cases.Add(new OwnedWindowDropDownCase(DropDownNames.Backend, [DropDownSwitchIds.TopTab]));

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains($"{OwnedWindowIds.Config}: 9 cases checked (engine, reset-target, package-language, characters:show, "
                        + "characters:quests, page-voice, page-race, page-gender, backend), 27 switches run", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_RegisteredWithoutCaseOrSkip_FailsNamingIt()
    {
        var rig = MinimumRig();
        rig[OwnedWindowIds.Config].Registered.Add("a");

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"{OwnedWindowIds.Config}: registered without case or skip: a (", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_WindowChecksFewerThanItsMinimum_FailsNamingTheMissingOne()
    {
        var rig = MinimumRig();
        var tools = rig[OwnedWindowIds.GameDataTools];
        tools.Cases.Clear();
        tools.Skips.Add(new OwnedWindowDropDownSkip(DropDownNames.QuestType, "hidden"));

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"{OwnedWindowIds.GameDataTools}: checks 0 of its 1 minimum dropdowns, not quest-type (skipped: hidden) (", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_Round1SwitchAndRound2CloseCallbackFail_BothCollected()
    {
        var rig = MinimumRig();
        rig.Fault = (name, path, round) =>
            name == DropDownNames.Engine
            && ((path == DropDownSwitchIds.TopTab && round == 1) || (path == nameof(OwnedWindowProbeKind.CloseCallback) && round == 2))
                ? Leak.Open
                : Leak.None;

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        const string config = OwnedWindowIds.Config;
        Assert.StartsWith(
            $"{config} round 1 switch top-tab: engine still open; {config} round 1 switch top-tab: 3 focus slots used, 1 before opening engine; "
            + $"{config} round 1 switch top-tab: 1 focus collision node(s) still catching clicks; "
            + $"{config} round 2 close callback: engine still open; {config} round 2 close callback: 3 focus slots used, 1 before opening engine; "
            + $"{config} round 2 close callback: 1 focus collision node(s) still catching clicks (", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_SlotsAboveBaseline_CollisionShown_OpenedHidden_CouldNotOpen_WindowNotClosed_AllFail()
    {
        var rig = MinimumRig();
        var config = rig[OwnedWindowIds.Config];
        config.OpensHidden.Add(DropDownNames.ResetTarget);
        config.RefusesOpen.Add(DropDownNames.PageVoice);
        config.OpensNothing.Add(DropDownNames.PageRace);
        rig.Fault = (name, path, round) => (name, path, round) switch
        {
            (DropDownNames.CharactersQuests, DropDownSwitchIds.TopTab, 1) => Leak.Slots,
            (DropDownNames.Engine, DropDownSwitchIds.TopTab, 1) => Leak.Collision,
            (DropDownNames.CharactersShow, nameof(OwnedWindowProbeKind.Close), 1) => Leak.NotClosed,
            _ => Leak.None,
        };

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        const string id = OwnedWindowIds.Config;
        Assert.Contains($"{id} round 1 switch top-tab: 3 focus slots used, 1 before opening characters:quests;", r.Detail);
        Assert.DoesNotContain("characters:quests still open", r.Detail);
        Assert.Contains($"{id} round 1 switch top-tab: 1 focus collision node(s) still catching clicks;", r.Detail);
        Assert.Contains($"{id} round 1 switch top-tab: reset-target opened hidden;", r.Detail);
        Assert.Contains($"{id} round 1 switch top-tab: could not open page-voice (step dropdown:page-voice:open refused);", r.Detail);
        Assert.Contains($"{id} round 1 switch top-tab: could not open page-race;", r.Detail);
        Assert.Contains($"{id} round 1 SafeClose: window not closed;", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_TalkHidesWithTheDropDownOpen_NothingLeft_Pass()
    {
        var rig = TalkRig();
        rig.TalkHidesAfter = 3;

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.EndsWith("talk: talk-voice open while Talk hid, nothing left open, focus slots back to 1.", r.Detail);
    }

    [Fact]
    public async Task DropDownClose_TalkHidesButTheDropDownStaysOpen_Fails()
    {
        var rig = TalkRig();
        rig.TalkHidesAfter = 2;
        rig.TalkHideLeavesOpen = true;

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("talk: after Talk hid: talk-voice still open; talk: after Talk hid: 1 focus collision node(s) still catching clicks (",
            r.Detail);
    }

    [Fact]
    public async Task DropDownClose_TalkNeverHides_NotCheckableAfterTheWait_DropDownClosedAgain()
    {
        var rig = TalkRig();
        rig.OnTalkRead = () => _time.Advance(TimeSpan.FromSeconds(10));

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.EndsWith("talk: not checkable: Talk did not hide within 60 s.", r.Detail);
        Assert.Empty(rig.Talk.OpenNow);
    }

    [Fact]
    public async Task DropDownClose_TalkNotShown_NotCheckable()
    {
        var rig = MinimumRig();
        rig.Talk.Registered.Add(DropDownNames.TalkVoice);

        var r = await RunDropDownClose(rig);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.EndsWith("talk: not checkable (no Talk addon).", r.Detail);
    }

    [Fact]
    public void DropDownClose_RunsRightAfterSweep_AfterCharacters()
    {
        var ids = Stage("x.dll").PartIds.ToList();

        Assert.Equal(ids.IndexOf("sweep") + 1, ids.IndexOf("dropdown-close"));
        Assert.True(ids.IndexOf("characters") < ids.IndexOf("dropdown-close"));
    }

    [Fact]
    public void Timeout_IncludesTheDropDownCloseBudget()
    {
        // 18 cases x 3 rounds x (5 x 1 s + 2 x (2 s + 2 x 1 s)) + 3 x 5 x 8 s + 60 s.
        Assert.Equal(TimeSpan.FromSeconds(18 * 3 * 13 + 120 + 60), UiStage.DropDownCloseBudget);
        // 20 min + 3 x 5 ms + 5 ms + 10 min voice pack + 2 x 5 min package + the reload's 60 s wait, 30 ms port, 50 ms
        // window and 1 min + the budget.
        var characterParts = TimeSpan.FromMinutes(2 * 5 + 11 + 2 + 5); // engine wait of two parts, clips, volume, voiceless batch
        var updateConfig = TimeSpan.FromMinutes(2 * 5 + 6); // engine wait before and after the reload, checks
        var listClick = TimeSpan.FromMinutes(1);
        var stage = Stage("x.dll");
        var wait60 = E2eStateStoreTests.State().Request;
        Assert.Equal(TimeSpan.FromMinutes(42) + listClick + characterParts + updateConfig + TimeSpan.FromMilliseconds(100) + UiStage.DropDownCloseBudget, stage.Timeout);
        Assert.Equal(stage.Timeout, stage.TimeoutFor(wait60));
        Assert.Equal(stage.Timeout + TimeSpan.FromSeconds(240), stage.TimeoutFor(wait60 with { ReloadWaitSeconds = 300 }));
    }

    [Fact]
    public async Task Sweep_NoCharacterMapped_PageDropDownStepsSkippedWithThePageSteps_Pass()
    {
        var chars = CharactersOnConfig([], () => { });
        var config = _windows[OwnedWindowIds.Config];
        config.Items = chars.Items;
        foreach (var name in UiStage.CharacterPageDropDowns)
        {
            config.Guarded[DropDownSteps.Open(name)] = () => config.Run(NativeConfigWindow.CharacterPageStep) == null;
            config.Steps[DropDownSteps.Close(name)] = () => { };
        }
        OtherSweptWindows();

        var r = await RunPart("sweep");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.StartsWith("10 steps over 4 windows + details", r.Detail);
    }

    [Fact]
    public async Task Sweep_CharacterMapped_PageDropDownStepsRun_Pass()
    {
        var chars = CharactersOnConfig([SeededNpc, "Npc000"], () => { });
        var config = _windows[OwnedWindowIds.Config];
        config.Items = chars.Items;
        var opened = new List<string>();
        foreach (var name in UiStage.CharacterPageDropDowns)
        {
            config.Guarded[DropDownSteps.Open(name)] = () =>
            {
                if (config.Run(NativeConfigWindow.CharacterPageStep) != null) return false;
                opened.Add(name);
                return true;
            };
            config.Steps[DropDownSteps.Close(name)] = () => { };
        }
        OtherSweptWindows();

        var r = await RunPart("sweep");

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.StartsWith("25 steps over 4 windows + details", r.Detail);
        Assert.Equal(UiStage.CharacterPageDropDowns, opened);
    }
}
