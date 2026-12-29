using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Windows.Native;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>
/// The main window as the E2E sees it: the tab row (Home, Characters, Voices with live generation, Engine, Settings,
/// Developer with developer mode; a vanished tab falls back to Home), Home, the Characters tab (<see cref="FakeCharactersTab"/>), the Developer tab with its Game
/// Data Tools button, the Settings overview (titles + summaries), one page per section with Back / Previous / Next, the
/// pronunciation drill-down, each page's controls with its last one inside the clip only while the page is scrolled to its
/// end, the Engine tab, the Voices tab (list labels, voice sources page with its two titled panels; list rows and voice page through <see cref="WithVoicePage"/>) and the command route. The fault fields break one rule each.
/// Page contents are written out here (English), independent of the stage's tables.
/// </summary>
internal sealed class FakeConfigWindow
{
    public const string HomeTab = NativeConfigWindow.HomeTabStep;
    public const string CharactersTab = NativeConfigWindow.CharactersTabStep;
    public const string VoicesTab = NativeConfigWindow.VoicesTabStep;
    public const string EngineTab = NativeConfigWindow.EngineTabStep;
    public const string SettingsTab = NativeConfigWindow.SettingsTabStep;
    public const string DeveloperTab = NativeConfigWindow.DeveloperTabStep;
    public const string HomeHint = "/ek opens this window - /ekt toggles voicing";
    public const string NoneModeLine =
        "No live generation. Echokraut plays the audio files from the folder set in Settings > Storage and sharing.";

    private static readonly (string Step, int Index, string Label)[] Tabs =
    [
        (HomeTab, DeveloperModeView.HomeTab, "Home"),
        (CharactersTab, DeveloperModeView.CharactersTab, "Characters"),
        (VoicesTab, DeveloperModeView.VoicesTab, "Voices"),
        (EngineTab, DeveloperModeView.BackendTab, "Engine"),
        (SettingsTab, DeveloperModeView.SettingsTab, "Settings"),
        (DeveloperTab, DeveloperModeView.DeveloperTab, "Developer"),
    ];

    private readonly FakeWindows.Window _window;
    private readonly Configuration _config;
    private Dictionary<string, string> _summariesAtOpen = [];
    private bool _homeDialogueAtOpen;

    public string Tab = HomeTab;
    public string? Page;
    public bool AtEnd;
    public bool HomeAtEnd;
    /// <summary>The EchokrauTTS local block's Advanced fold; every open builds it collapsed unless <see cref="FoldSurvivesReopen"/>.</summary>
    public bool AdvancedExpanded;
    public bool FoldSurvivesReopen;
    /// <summary>The engine selector shows (and is declared as a dropdown case) also when only EchokrauTTS is offered.</summary>
    public bool SelectorAlways;
    /// <summary>Runs when <c>action:mode-click-selected</c> clicks the selected mode button (the window's handler is a no-op).</summary>
    public Action? SelectedModeClicked;
    /// <summary>Runs when <c>action:engine-request:echokrautts</c> picks EchokrauTTS while AllTalk is the engine.</summary>
    public Action? EngineRequested;
    /// <summary>The engine state right of the "Local instance" header; null = none drawn.</summary>
    public string? HeaderStatus = "Backend: online";
    /// <summary>The mode buttons are greyed (a batch runs); the host decides about "Local TTS" on its own.</summary>
    public Func<bool>? ModesLocked;
    public bool LocalHosting = true;
    /// <summary>Texts of the TTS model dropdown on the Engine tab.</summary>
    public Func<IEnumerable<string>>? EngineDropDownTexts;
    /// <summary>Labels in the language <see cref="Loc.S"/> answers in, like the real window; default the English keys.</summary>
    public bool Localized;
    /// <summary>Last word on every drawn text (a fault in its size, place, clip or colour).</summary>
    public Func<OwnedWindowText, OwnedWindowText>? Adjust;
    public bool VoiceSourcesShown;
    public bool VoiceSourcesAtEnd;
    public bool VoicePackDone;
    public string PackageOutput = "No package operation run yet.";
    public readonly List<string> StepsRun = [];

    /// <summary>Runs when the Developer tab's Game Data Tools button takes a click.</summary>
    public Action? OpenGameDataTools;

    /// <summary>A dev control shown in both modes ("builder" = the EchokrauTTS local section's custom data).</summary>
    public (string Where, string Label)? AlwaysShown;
    public Func<bool>? DeveloperOffered;
    /// <summary>The Game Data Tools button is a control without developer mode; it takes a click without live generation.</summary>
    public bool GameDataToolsAlways;
    public bool GameDataToolsWithoutLiveGen;
    /// <summary>The page or tab panel whose last control is never inside the clip, the one that does not draw its last control.</summary>
    public string? CutOffPage;
    public string? MissingLastPage;
    /// <summary>The voice sources panel ("Voice pack" or "Game voice reference") whose "Idle" stays outside the clip.</summary>
    public string? VoiceSourcesCutOff;
    public bool HeaderOnOverview;
    /// <summary>Summaries written once when the window opens, never refreshed.</summary>
    public bool StaleSummaries;
    /// <summary>The chat row and page stay without live generation.</summary>
    public bool ChatAlways;
    public bool NoneLineMissing;
    /// <summary>A vanished tab shows an empty panel instead of Home.</summary>
    public bool NoHomeFallback;
    /// <summary>Home's Dialogue checkbox keeps the value it was built with.</summary>
    public bool HomeDialogueStale;
    public Func<string?, int, bool, string> Neighbor = SettingsPageView.OverviewNeighbor;

    /// <summary>The Characters tab; its steps select the tab first.</summary>
    public readonly FakeCharactersTab Characters;

    /// <summary>The Voices list and voice page; null until <see cref="WithVoicePage"/> (the list level then shows only its labels).</summary>
    public FakeVoicesTab? Voices;

    public FakeConfigWindow(FakeWindows windows, Configuration config)
    {
        var window = windows[OwnedWindowIds.Config];
        _window = window;
        _config = config;
        window.Position = Vector2.Zero;
        window.Size = new Vector2(1000, 1000);
        foreach (var page in SettingsPageView.OverviewSections(true).Select(s => s.Id).Append(SettingsPageView.Pronunciation))
        {
            var id = page;
            Step(NativeConfigWindow.SettingsPageStep(id), () => { Tab = SettingsTab; Page = id; AtEnd = false; });
        }
        foreach (var (step, _, _) in Tabs)
        {
            var tab = step;
            Step(tab, () => Tab = tab);
        }
        Step(NativeConfigWindow.SettingsNextStep, () => ShowNeighbor(1));
        Step(NativeConfigWindow.SettingsPrevStep, () => ShowNeighbor(-1));
        Step(NativeConfigWindow.SettingsBackStep, () => { Page = SettingsPageView.BackTarget(ShownPage()); AtEnd = false; });
        Step(NativeConfigWindow.ScrollSettingsEndStep, () => AtEnd = true);
        Step(NativeConfigWindow.ScrollSettingsStartStep, () => AtEnd = false);
        Step(NativeConfigWindow.HomeScrollEndStep, () => HomeAtEnd = true);
        Step(NativeConfigWindow.HomeScrollStartStep, () => HomeAtEnd = false);
        // Set-style like the window's fold steps: a no-op success while the EchokrauTTS local block is hidden.
        Step(E2eBackendTab.AdvancedOpenStep, () => AdvancedExpanded = EkLocal || AdvancedExpanded);
        Step(E2eBackendTab.AdvancedCloseStep, () => AdvancedExpanded = false);
        Step(NativeConfigWindow.EngineScrollEndStep, () => { });
        Step(NativeConfigWindow.EngineScrollStartStep, () => { });
        Step(NativeConfigWindow.VoiceSourcesStep, () => ShowVoiceSources(true));
        Step(NativeConfigWindow.VoiceSourcesBackStep, () => ShowVoiceSources(false));
        Step(NativeConfigWindow.VoiceSourcesScrollEndStep, () => { ShowVoiceSources(true); VoiceSourcesAtEnd = true; });
        Step(NativeConfigWindow.VoiceSourcesScrollStartStep, () => { ShowVoiceSources(true); VoiceSourcesAtEnd = false; });
        Step(NativeConfigWindow.DeveloperGameDataToolsControl, () => OpenGameDataTools?.Invoke());
        Step(NativeConfigWindow.HomeDialogueExpectStep(true), () => { });
        Step(NativeConfigWindow.HomeDialogueExpectStep(false), () => { });
        window.OnOpen = () =>
        {
            Tab = HomeTab;
            Page = null;
            AtEnd = false;
            HomeAtEnd = false;
            VoiceSourcesShown = false;
            VoiceSourcesAtEnd = false;
            if (!FoldSurvivesReopen) AdvancedExpanded = false;
            _homeDialogueAtOpen = _config.VoiceDialogue;
            _summariesAtOpen = Sections(true).ToDictionary(s => s.Id, s => SettingsPageView.Summary(s.Id, _config, LiveGen));
        };
        Characters = new FakeCharactersTab(windows, window, () => Tab = CharactersTab, () => Dev) { LiveGen = () => LiveGen };
        window.Offers = Offers;
        window.Cases = () => SelectorShown ? [new OwnedWindowDropDownCase(DropDownNames.Backend, [DropDownSwitchIds.TopTab])] : [];
        window.Skips = () => SelectorShown ? [] : [new OwnedWindowDropDownSkip(DropDownNames.Backend, "only EchokrauTTS is offered")];
        window.Actions[OwnedWindowActions.ModeClickSelected] = () =>
        {
            if (ShownTab() != EngineTab) return false;
            SelectedModeClicked?.Invoke();
            return true;
        };
        window.Actions[OwnedWindowActions.EngineRequestEchokrauTts] = () =>
        {
            if (ShownTab() != EngineTab || _config.BackendSelection != Echokraut.Enums.TTSBackends.Alltalk) return false;
            EngineRequested?.Invoke();
            return true;
        };
        window.Items = Items;
        window.Controls = () =>
        [
            .. window.Extra.Select(e => e()),
            .. window.Lists.Select(kv => kv.Value.Control(kv.Key)),
            .. Dev || GameDataToolsAlways
                ? [new OwnedWindowControl(NativeConfigWindow.DeveloperGameDataToolsControl, OwnedWindowControlKind.Button, [],
                    "Game Data Tools", 0, 1, LiveGen ? 1 : 0)]
                : Array.Empty<OwnedWindowControl>(),
        ];
    }

    private bool Dev => _config.DeveloperMode;
    private bool SelectorShown => SelectorAlways || EngineChoiceView.SelectorShown(_config.BackendSelection);
    private bool EkLocal => _config.BackendSelection == Echokraut.Enums.TTSBackends.EchokrauTTS
                            && _config.EchokrauTts.InstanceType == Echokraut.Enums.AlltalkInstanceType.Local;
    private bool LiveGen => _config.HasLiveGeneration;

    /// <summary>What <c>/ek</c> (Home) and <c>/ekconfig</c> (Settings overview) do: open at, switch to, or close on the target.</summary>
    public void Route(MainWindowOpener opener)
    {
        var target = MainWindowRoute.TargetFor(opener);
        var shown = Tabs.First(t => t.Step == ShownTab()).Index;
        var decision = MainWindowRoute.Decide(_window.Open, shown, target.Tab);
        if (decision.Action == MainWindowAction.Close)
        {
            _window.Open = false;
            return;
        }
        if (decision.Action == MainWindowAction.Open)
        {
            _window.Open = true;
            _window.OnOpen?.Invoke();
        }
        Tab = Tabs.First(t => t.Index == target.Tab).Step;
        if (target.ResetSettingsPage) Page = null;
    }

    /// <summary>Adds the Voices list and voice page over <paramref name="voices"/> (the test's DB oracle).</summary>
    public FakeVoicesTab WithVoicePage(Func<IReadOnlyList<EchokrautVoice>> voices) =>
        Voices = new FakeVoicesTab(_window, _config, voices, () =>
        {
            Tab = VoicesTab;
            VoiceSourcesShown = false;
            VoiceSourcesAtEnd = false;
        }, () => LiveGen);

    private void ShowVoiceSources(bool shown)
    {
        Tab = VoicesTab;
        if (Voices != null) Voices.PageKey = null;
        VoiceSourcesShown = shown;
        if (!shown) VoiceSourcesAtEnd = false;
    }

    private void Step(string name, Action run) => _window.Steps[name] = () => { StepsRun.Add(name); run(); };

    private IReadOnlyList<(string Id, string LabelKey)> Sections(bool liveGen) => SettingsPageView.OverviewSections(liveGen || ChatAlways);

    private bool TabOffered(string tab) => tab switch
    {
        VoicesTab => LiveGen,
        DeveloperTab => (DeveloperOffered ?? (() => Dev))(),
        _ => true,
    };

    private string ShownTab() => TabOffered(Tab) || NoHomeFallback ? Tab : HomeTab;

    private bool HomeDialogueShown => HomeDialogueStale ? _homeDialogueAtOpen : _config.VoiceDialogue;

    private bool Offers(string step)
    {
        if (Tabs.Any(t => t.Step == step)) return TabOffered(step);
        if (step == NativeConfigWindow.DeveloperGameDataToolsControl)
            return (Dev || GameDataToolsAlways) && ShownTab() == DeveloperTab && (LiveGen || GameDataToolsWithoutLiveGen);
        if (step == NativeConfigWindow.HomeDialogueExpectStep(true)) return ShownTab() == HomeTab && HomeDialogueShown;
        if (step == NativeConfigWindow.HomeDialogueExpectStep(false)) return ShownTab() == HomeTab && !HomeDialogueShown;
        if (step is NativeConfigWindow.SettingsNextStep or NativeConfigWindow.SettingsPrevStep)
            return ShownPage() is { } page && !SettingsPageView.IsDrillDown(page);
        if (step == NativeConfigWindow.SettingsBackStep) return ShownPage() != null;
        if (step == NativeConfigWindow.SettingsPageStep(SettingsPageView.Chat)) return LiveGen || ChatAlways;
        if (step == NativeConfigWindow.PronunciationPageStep) return LiveGen;
        if (step is NativeConfigWindow.VoiceSourcesStep or NativeConfigWindow.VoiceSourcesBackStep
            or NativeConfigWindow.VoiceSourcesScrollEndStep or NativeConfigWindow.VoiceSourcesScrollStartStep) return LiveGen;
        return true;
    }

    private void ShowNeighbor(int direction)
    {
        Tab = SettingsTab;
        Page = Neighbor(ShownPage(), direction, LiveGen || ChatAlways);
        AtEnd = false;
    }

    /// <summary>The page shown; a page whose section is gone shows the overview (as the window does on the next frame).</summary>
    private string? ShownPage()
    {
        if (Page == SettingsPageView.Pronunciation) return LiveGen ? Page : null;
        return Page != null && Sections(LiveGen).Any(s => s.Id == Page) ? Page : null;
    }

    private bool DevShown(string label) => Dev || AlwaysShown?.Label == label;

    private List<OwnedWindowText> Items()
    {
        var tabRow = Tabs.Where(t => TabOffered(t.Step)).Select((t, i) => new OwnedWindowText(t.Label, 100, 50, false, i * 110, 0));
        var texts = new List<(string Text, bool InClip)>();
        void Add(string text, bool inClip = true) => texts.Add((text, inClip));
        switch (ShownTab())
        {
            case HomeTab: AddLast(Add, "home", HomeTexts(), HomeAtEnd); break;
            case CharactersTab:
                foreach (var (text, inClip) in Characters.Texts()) Add(text, inClip);
                break;
            case DeveloperTab: AddDeveloper(Add); break;
            case SettingsTab: AddSettings(Add); break;
            case EngineTab: AddBackend(Add); break;
            case VoicesTab: AddVoices(Add); break;
        }
        var items = texts.Select((t, i) => new OwnedWindowText(t.Text, 300, 50, false, 0, 40 + i * 20, InClip: t.InClip)).ToList();
        if (ShownTab() == EngineTab)
        {
            items = items.Select(WithModeLook).ToList();
            if (HeaderStatus != null && items.Find(t => t.Text == LocalHeader) is { } header)
                items.Add(header with { Text = HeaderStatus, ScreenX = 320 });
        }
        IEnumerable<OwnedWindowText> all = [.. tabRow, .. items];
        if (Localized) all = all.Select(t => t with { Text = Localize(t.Text) });
        return (Adjust == null ? all : all.Select(Adjust)).ToList();
    }

    private const string LocalHeader = "Local instance";

    private static readonly (string Label, Echokraut.Enums.AlltalkInstanceType Mode)[] Modes =
    [
        ("Local TTS", Echokraut.Enums.AlltalkInstanceType.Local),
        ("Remote Server", Echokraut.Enums.AlltalkInstanceType.Remote),
        ("Audio Files Only", Echokraut.Enums.AlltalkInstanceType.None),
    ];

    /// <summary>A mode button's label as the real one is drawn: gold when selected, 0.4 (button) x 0.6 (label) while disabled.</summary>
    private OwnedWindowText WithModeLook(OwnedWindowText text)
    {
        var index = Array.FindIndex(Modes, m => m.Label == text.Text);
        if (index < 0) return text;
        var mode = Modes[index].Mode;
        var enabled = ModesLocked?.Invoke() != true && (LocalHosting || mode != Echokraut.Enums.AlltalkInstanceType.Local);
        var look = EngineChoiceView.ChoiceLook(mode == _config.ActiveInstanceType, enabled);
        return text with { Color = look.TextColor ?? new Vector4(0.9f, 0.9f, 0.9f, 1f), Opacity = look.Enabled ? 1f : 0.24f };
    }

    private static string Localize(string text) =>
        text.StartsWith("[+] ", StringComparison.Ordinal) || text.StartsWith("[-] ", StringComparison.Ordinal)
            ? text[..4] + Loc.S(text[4..])
            : Loc.S(text);

    /// <summary>Adds a panel's controls; its last one is inside the clip only when <paramref name="atEnd"/> (and not cut off).</summary>
    private void AddLast(Action<string, bool> add, string panel, List<string> controls, bool atEnd)
    {
        if (MissingLastPage == panel) controls.RemoveAt(controls.Count - 1);
        for (var i = 0; i < controls.Count; i++)
            add(controls[i], i < controls.Count - 1 || atEnd && CutOffPage != panel);
    }

    private List<string> HomeTexts() =>
    [
        "EchokrauTTS - Local - Running", "Stop", "Engine settings",
        "Playback", "What is voiced", "Enabled", "Dialogue", "Battle dialogue", "NPC Bubbles", "Chat", "Details in Settings",
        "Last spoken line", "No line has been spoken yet. The last voiced line shows up here.", "Edit this character",
        "Version 0.20.0.0", "What's new", "Discord", HomeHint,
    ];

    private void AddDeveloper(Action<string, bool> add)
    {
        add("Game Data Tools", CutOffPage != "developer-tools");
        add("Game voice characters", true);
        add("Clear logs", true);
        AddLast(add, "developer-tab",
            ["General", "Dialogue", "Show debug logs", "Show error logs", "Show ID 0 entries", "Always jump to bottom"], true);
    }

    private void AddSettings(Action<string, bool> add)
    {
        var page = ShownPage();
        if (page == null)
        {
            if (HeaderOnOverview) add("Back", true);
            foreach (var (id, label) in Sections(LiveGen))
            {
                add(label, true);
                add(StaleSummaries && _summariesAtOpen.TryGetValue(id, out var old) ? old : SettingsPageView.Summary(id, _config, LiveGen), true);
            }
            return;
        }
        add("Back", true);
        add(SettingsPageView.TitleKeyOf(page), true);
        if (!SettingsPageView.IsDrillDown(page))
        {
            add("Previous", true);
            add("Next", true);
        }
        AddLast(add, page, PageControls(page), AtEnd);
    }

    private List<string> PageControls(string page)
    {
        List<string> list = page switch
        {
            SettingsPageView.Dialogue => ["Voice dialogue", "Streaming generation (play audio before full text is generated)"],
            SettingsPageView.Bubbles => ["Voice NPC bubbles", "Use camera as 3D sound source"],
            SettingsPageView.Chat => ["Voice chat", "Voice linkshells", "Voice cross-world linkshells"],
            SettingsPageView.ThreeD => ["Voice dialogue in 3D space", .. LiveGen ? ["Voice chat in 3D space"] : Array.Empty<string>(), "Audible range"],
            SettingsPageView.Text => ["Remove stutters", "Remove punctuation (may reduce speech hallucinations)", .. LiveGen ? ["Pronunciation list"] : Array.Empty<string>()],
            SettingsPageView.Storage =>
            [
                "Local audio directory path",
                .. DevShown("Auto-generate shareable alias variants for player-name dialog")
                    ? ["Auto-generate shareable alias variants for player-name dialog"] : Array.Empty<string>(),
                "Audio package", .. PackageOutput.Split('\n'),
            ],
            SettingsPageView.Reset =>
            [
                "Mapped NPCs", "Reset mapping", "Reload voices",
                .. DevShown("Reload remote mappings") ? ["Reload remote mappings"] : Array.Empty<string>(),
                "Wipe database & local audio",
            ],
            SettingsPageView.Developer => ["Developer mode", "Shows maintainer tools: Developer tab (logs, Game Data Tools), custom engine data."],
            SettingsPageView.Pronunciation => ["Original", "Corrected", "Add"],
            _ => [],
        };
        return list;
    }

    /// <summary>
    /// Engine tab: the selector (dropdown label while AllTalk is the engine) or the plain engine line, the mode row, the
    /// EchokrauTTS local block with its "Local instance" header, its rows outside the fold and the Advanced toggle as the
    /// last control ("engine"), with the fold open the response cache and, in developer mode, the custom-data row ("engine-advanced").
    /// </summary>
    private void AddBackend(Action<string, bool> add)
    {
        var engine = _config.BackendSelection;
        add(SelectorShown ? EngineChoiceView.Label(engine) : $"Engine: {EngineChoiceView.Label(Echokraut.Enums.TTSBackends.EchokrauTTS)}", true);
        foreach (var (label, _) in Modes) add(label, true);
        if (!LiveGen && !NoneLineMissing) add(NoneModeLine, true);
        if (!EkLocal) return;
        add(LocalHeader, true);
        foreach (var text in EngineDropDownTexts?.Invoke() ?? []) add(text, true);
        List<string> block = ["Reinstall", "Running", "Stop", "Engines and disk space...", "Auto-start local instance on plugin load",
            AdvancedExpanded ? "[-] Advanced" : "[+] Advanced"];
        if (!AdvancedExpanded)
        {
            AddLast(add, "engine", block, true);
            return;
        }
        foreach (var text in block) add(text, true);
        List<string> fold = ["Reuse identical lines for a few minutes (restarts local instance)"];
        if (Dev || AlwaysShown?.Where == "builder") fold.Add("Install only custom data");
        AddLast(add, "engine-advanced", fold, true);
    }

    private void AddVoices(Action<string, bool> add)
    {
        if (!VoiceSourcesShown)
        {
            foreach (var text in Voices?.Texts() ?? ["Search...", "Voice sources", "En", "Voice Name", "Note", "Volume"]) add(text, true);
            return;
        }
        add("Back", true);
        add("Voice sources", true);
        if (DevShown("Game voice characters...")) add("Game voice characters...", true);
        add("Voice pack", true);
        add("Download Voice Pack", true);
        if (VoicePackDone) add("Done", true);
        add("Idle", VoiceSourcesCutOff != "Voice pack");
        add("Game voice reference", true);
        add("Build index", true);
        foreach (var label in new[] { "Check the best clips with Whisper (slower, better)",
                     "Also detect voice-actor changes (suggestions for the maintainers, best with XTTS)" })
            if (DevShown(label)) add(label, true);
        add("Idle", VoiceSourcesAtEnd && VoiceSourcesCutOff != "Game voice reference");
    }
}
