using System;
using System.Collections.Generic;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Windows.Native;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>
/// The config window as the E2E sees it after the Settings merge: top tabs, the Settings overview (titles + summaries),
/// one page per section with Back / Previous / Next, each page's controls with its last one inside the clip only while
/// the page is scrolled to its end, the Backend tab, the Voices panels. The fault fields break one rule each.
/// Page contents are written out here (English), independent of the stage's tables.
/// </summary>
internal sealed class FakeConfigWindow
{
    public const string SettingsTab = "tab:settings";
    public const string VoicesTab = "tab:voices";
    public const string LogsTab = "tab:logs";
    public const string NoneModeLine =
        "No live generation. Echokraut plays the audio files from the folder set in Settings > Storage and sharing.";

    private readonly FakeWindows.Window _window;
    private readonly Configuration _config;
    private Dictionary<string, string> _summariesAtOpen = [];

    public string Tab = SettingsTab;
    public string? Page;
    public bool AtEnd;
    public bool EkLocalExpanded;
    public bool GameVoiceExpanded;
    public bool VoicePackExpanded;
    public bool VoicesPanelAtEnd;
    public bool VoicePackDone;
    public string PackageOutput = "No package operation run yet.";
    public readonly List<string> StepsRun = [];

    /// <summary>A dev control shown in both modes ("builder" = the EchokrauTTS local section's custom data).</summary>
    public (string Where, string Label)? AlwaysShown;
    public Func<bool>? LogsOffered;
    public bool GearAlways;
    /// <summary>The page whose last control is never inside the clip, the page that does not draw its last control.</summary>
    public string? CutOffPage;
    public string? MissingLastPage;
    public bool VoicesPanelCutOff;
    public bool HeaderOnOverview;
    /// <summary>Summaries written once when the window opens, never refreshed.</summary>
    public bool StaleSummaries;
    /// <summary>The chat row and page stay without live generation.</summary>
    public bool ChatAlways;
    public bool NoneLineMissing;
    public Func<string?, int, bool, string> Neighbor = SettingsPageView.Neighbor;

    public FakeConfigWindow(FakeWindows.Window window, Configuration config)
    {
        _window = window;
        _config = config;
        foreach (var (id, _) in SettingsPageView.Sections(true))
        {
            var page = id;
            Step(NativeConfigWindow.SettingsPageStep(page), () => { Tab = SettingsTab; Page = page; AtEnd = false; });
        }
        Step(SettingsTab, () => Tab = SettingsTab);
        Step(NativeConfigWindow.SettingsNextStep, () => ShowNeighbor(1));
        Step(NativeConfigWindow.SettingsPrevStep, () => ShowNeighbor(-1));
        Step(NativeConfigWindow.SettingsBackStep, () => { Page = null; AtEnd = false; });
        Step(NativeConfigWindow.ScrollSettingsEndStep, () => AtEnd = true);
        Step(NativeConfigWindow.ScrollSettingsStartStep, () => AtEnd = false);
        Step(NativeConfigWindow.BackendTabStep, () => Tab = NativeConfigWindow.BackendTabStep);
        Step("section:ek-local:toggle", () => EkLocalExpanded = !EkLocalExpanded);
        Step(NativeConfigWindow.ScrollEndStep, () => { });
        Step(NativeConfigWindow.ScrollStartStep, () => { });
        Step(VoicesTab, () => Tab = VoicesTab);
        Step(NativeConfigWindow.GameVoiceToggleStep, () => GameVoiceExpanded = !GameVoiceExpanded);
        Step(NativeConfigWindow.VoicePackToggleStep, () => VoicePackExpanded = !VoicePackExpanded);
        Step(NativeConfigWindow.ScrollVoicesPanelEndStep, () => VoicesPanelAtEnd = true);
        Step(NativeConfigWindow.ScrollVoicesPanelStartStep, () => VoicesPanelAtEnd = false);
        Step(LogsTab, () => Tab = LogsTab);
        window.OnOpen = () =>
        {
            Tab = SettingsTab;
            Page = null;
            AtEnd = false;
            _summariesAtOpen = Sections(true).ToDictionary(s => s.Id, s => SettingsPageView.Summary(s.Id, _config, LiveGen));
        };
        window.Offers = Offers;
        window.Items = Items;
    }

    private bool Dev => _config.DeveloperMode;
    private bool LiveGen => _config.HasLiveGeneration;

    private void Step(string name, Action run) => _window.Steps[name] = () => { StepsRun.Add(name); run(); };

    private IReadOnlyList<(string Id, string LabelKey)> Sections(bool liveGen) => SettingsPageView.Sections(liveGen || ChatAlways);

    private bool Offers(string step)
    {
        if (step == LogsTab) return (LogsOffered ?? (() => Dev))();
        if (step == NativeConfigWindow.GameDataToolsGearStep) return Dev || GearAlways;
        if (step is NativeConfigWindow.SettingsNextStep or NativeConfigWindow.SettingsPrevStep or NativeConfigWindow.SettingsBackStep)
            return ShownPage() != null;
        if (step == NativeConfigWindow.SettingsPageStep(SettingsPageView.Chat)) return LiveGen || ChatAlways;
        return true;
    }

    private void ShowNeighbor(int direction)
    {
        Tab = SettingsTab;
        Page = Neighbor(ShownPage(), direction, LiveGen || ChatAlways);
        AtEnd = false;
    }

    /// <summary>The page shown; a page whose section is gone shows the overview (as the window does on the next frame).</summary>
    private string? ShownPage() => Page != null && Sections(LiveGen).Any(s => s.Id == Page) ? Page : null;

    private bool DevShown(string label) => Dev || AlwaysShown?.Label == label;

    private List<OwnedWindowText> Items()
    {
        var texts = new List<(string Text, bool InClip)>();
        void Add(string text, bool inClip = true) => texts.Add((text, inClip));
        if (Tab == SettingsTab) AddSettings(Add);
        else if (Tab == NativeConfigWindow.BackendTabStep) AddBackend(Add);
        else if (Tab == VoicesTab) AddVoices(Add);
        return texts.Select((t, i) => new OwnedWindowText(t.Text, 300, 50, false, 0, i * 20, InClip: t.InClip)).ToList();
    }

    private void AddSettings(Action<string, bool> add)
    {
        var page = ShownPage();
        if (page == null)
        {
            add("Enabled", true);
            if (HeaderOnOverview) add("Back", true);
            foreach (var (id, label) in Sections(LiveGen))
            {
                add(label, true);
                add(StaleSummaries && _summariesAtOpen.TryGetValue(id, out var old) ? old : SettingsPageView.Summary(id, _config, LiveGen), true);
            }
            return;
        }
        add("Back", true);
        add(SettingsPageView.LabelKeyOf(page), true);
        add("Previous", true);
        add("Next", true);
        var controls = PageControls(page);
        if (MissingLastPage == page) controls.RemoveAt(controls.Count - 1);
        for (var i = 0; i < controls.Count; i++)
            add(controls[i], i < controls.Count - 1 || AtEnd && CutOffPage != page);
    }

    private List<string> PageControls(string page)
    {
        List<string> list = page switch
        {
            SettingsPageView.Dialogue => ["Voice dialogue", "Streaming generation (play audio before full text is generated)"],
            SettingsPageView.Bubbles => ["Voice NPC bubbles", "Use camera as 3D sound source"],
            SettingsPageView.Chat => ["Voice chat", "Voice linkshells", "Voice cross-world linkshells"],
            SettingsPageView.ThreeD => ["Voice dialogue in 3D space", .. LiveGen ? ["Voice chat in 3D space"] : Array.Empty<string>(), "Audible range"],
            SettingsPageView.Text => ["Remove stutters", "Remove punctuation (may reduce speech hallucinations)"],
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
            SettingsPageView.Developer => ["Developer mode", "Shows maintainer tools: Game Data Tools, Logs, custom engine data."],
            SettingsPageView.Help => ["Available commands", "Join discord server"],
            _ => [],
        };
        return list;
    }

    private void AddBackend(Action<string, bool> add)
    {
        add("Local TTS", true);
        if (!LiveGen && !NoneLineMissing) add(NoneModeLine, true);
        add($"{(EkLocalExpanded ? "[-]" : "[+]")} EchokrauTTS local instance", true);
        if (!EkLocalExpanded) return;
        foreach (var text in new[] { "Reinstall", "Running", "Stop", "Engines and disk space..." }) add(text, true);
        if (Dev || AlwaysShown?.Where == "builder") add("Install only custom data", true);
    }

    private void AddVoices(Action<string, bool> add)
    {
        add($"{(GameVoiceExpanded ? "[-]" : "[+]")} Game voice reference", true);
        if (GameVoiceExpanded)
            foreach (var label in new[] { "Check the best clips with Whisper (slower, better)",
                         "Also detect voice-actor changes (suggestions for the maintainers, best with XTTS)" })
                if (DevShown(label)) add(label, true);
        if (DevShown("Game voice characters...")) add("Game voice characters...", true);
        add($"{(VoicePackExpanded ? "[-]" : "[+]")} Voice pack", true);
        if (VoicePackExpanded && VoicePackDone) add("Done", true);
        if (VoicePackExpanded || GameVoiceExpanded) add("Idle", VoicesPanelAtEnd && !VoicesPanelCutOff);
    }
}
