using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Windows.Native;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>
/// The main window's Characters tab as the E2E sees it: the list (Show, Quests, search, rows sorted by name, footer
/// counter) and the character page (header, position, previous/next wrapping over the rows of the moment it opened,
/// Back to the same first row, one quest-type group of clips, read-only fields, the set actions, the developer
/// game-voice button). Every step selects the tab and the level it needs first, like the real window. The fault fields
/// break one rule each. Texts are English, written out here.
/// </summary>
internal sealed class FakeCharactersTab
{
    public sealed class Fields
    {
        public string Voice = "Voice A";
        public string Race = nameof(NpcRaces.Hyur);
        public string Gender = nameof(Genders.Male);
        public int Volume = 100;
        public bool Enabled = true;
    }

    private readonly FakeWindows _windows;
    private readonly FakeWindows.Window _window;
    private readonly Action _selectTab;
    private readonly Func<bool> _dev;

    public readonly FakeWindows.FakeList List;
    public readonly FakeWindows.FakeList Clips;
    public List<string> Npcs = [];
    /// <summary>When set, the mapped NPCs are read from it (a part that seeds its own) instead of <see cref="Npcs"/>.</summary>
    public Func<IReadOnlyList<string>>? NpcSource;
    private IReadOnlyList<string> MappedNpcs => NpcSource?.Invoke() ?? Npcs;
    public List<string> Players = [];
    /// <summary>Clips of a character (all in one Main Scenario group); 0 = no group.</summary>
    public Func<string, int> ClipsOf = name => name == E2eListSeed.CharacterName(1) ? E2eListSeed.DetailClips : 0;
    /// <summary>Whether a character has clips of a quest type (the Quests filter); default: the seed's split.</summary>
    public Func<string, int, bool> HasQuestType = SeededQuestType;
    public readonly Dictionary<string, Fields> Characters = new();
    public IReadOnlyList<string> VoiceLabels = ["(none)", "Voice A", "Voice B"];
    public string GameVoiceLine = "Game voice: off";
    public string GameVoiceButtonText = "Create game voice character";
    /// <summary>The developer game-voice button's click; false = refused (no resolve result yet).</summary>
    public Func<string, bool> GameVoiceClick = _ => true;
    /// <summary>Every immediate write of the page: (character, control, value).</summary>
    public readonly List<(string Name, string Control, string Value)> Writes = [];
    /// <summary>Per page change by previous/next: how many volume writes there had been.</summary>
    public readonly List<int> VolumeWritesAtPageChange = [];
    /// <summary>Stores a volume (percent) for a character, as the page's debounce does.</summary>
    public Action<string, int>? StoreVolume;

    public bool KeepsFiltersOnReopen;
    public bool BackToTop;
    public bool NoWrap;
    public bool ToggleDoesNothing;
    public bool CounterCutOff;
    public bool DeleteCutOff;
    public bool DevButtonAlways;
    public bool GameVoiceActionAlways;
    public bool ToolbarIgnoresUnknown;
    /// <summary>The page's sample button is enabled with live generation even when no voice is assigned.</summary>
    public bool SampleIgnoresVoice;
    /// <summary>Who gets a volume dragged on the first name when the page changes to the second; default the first.</summary>
    public Func<string, string, IReadOnlyList<string>> DragStoresFor = (dragged, _) => [dragged];
    /// <summary>What a dragged character's page shows afterwards; default the dragged value.</summary>
    public Func<int, int> DragShows = percent => percent;
    public Func<bool> LiveGen = () => true;
    public Func<int, string>? PopupText;

    public bool ShowPlayers;
    public int QuestIndex;
    public string Search = "";
    public string? PageName;
    public bool Collapsed;
    public bool Advanced;
    private List<string> _pageRows = [];

    public FakeCharactersTab(FakeWindows windows, FakeWindows.Window window, Action selectTab, Func<bool> dev)
    {
        _windows = windows;
        _window = window;
        _selectTab = selectTab;
        _dev = dev;
        List = window.List(NativeConfigWindow.CharactersListName, 0, 12);
        List.CountOf = () => Filtered().Count;
        Clips = window.List(NativeConfigWindow.CharacterClipsListName, 0, 14);
        Clips.CountOf = ClipRowCount;
        window.Steps[$"list:{NativeConfigWindow.CharactersListName}:end"] = () => { ShowList(); List.ScrollTo(int.MaxValue); };
        window.Steps[$"list:{NativeConfigWindow.CharactersListName}:start"] = () => { ShowList(); List.ScrollTo(0); };
        window.Steps[$"list:{NativeConfigWindow.CharacterClipsListName}:end"] = () => { ShowPage(); Clips.ScrollTo(int.MaxValue); };
        window.Steps[$"list:{NativeConfigWindow.CharacterClipsListName}:start"] = () => { ShowPage(); Clips.ScrollTo(0); };
        window.Steps[$"dropdown:{NativeConfigWindow.CharactersShowDropDown}:open"] = ShowList;
        window.Steps[$"dropdown:{NativeConfigWindow.CharactersShowDropDown}:close"] = () => { };
        window.Steps[$"dropdown:{NativeConfigWindow.CharactersQuestsDropDown}:open"] = ShowList;
        window.Steps[$"dropdown:{NativeConfigWindow.CharactersQuestsDropDown}:close"] = () => { };
        window.Guarded[NativeConfigWindow.CharacterPageStep] = ShowPage;
        window.Guarded[NativeConfigWindow.CharacterBackStep] = Back;
        window.Guarded[NativeConfigWindow.CharacterPreviousStep] = () => Neighbor(-1);
        window.Guarded[NativeConfigWindow.CharacterNextStep] = () => Neighbor(1);
        window.Guarded[NativeConfigWindow.CharacterToggleFirstGroupStep] = Toggle;
        window.Guarded[NativeConfigWindow.CharacterAdvancedStep] = ToggleAdvanced;
        window.Guarded[NativeConfigWindow.CharacterClipsOpenFirstStep] = OpenFirstClip;

        window.Commands["pick"] = Pick;
        window.Commands["type"] = arg =>
        {
            var prefix = NativeConfigWindow.CharactersSearchControl + "=";
            if (!arg.StartsWith(prefix, StringComparison.Ordinal)) return false;
            ShowList();
            Search = arg[prefix.Length..];
            Filter();
            return true;
        };

        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.CharactersShowControl, OwnedWindowControlKind.Pick,
            CharacterListView.ShowLabelKeys, CharacterListView.ShowLabelKeys[ShowPlayers ? 1 : 0], 0, 1, -1));
        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.CharactersQuestsControl, OwnedWindowControlKind.Pick,
            CharacterListView.QuestFilters.Select(f => f.LabelKey).ToList(), CharacterListView.QuestFilters[QuestIndex].LabelKey,
            0, CharacterListView.QuestFilters.Count - 1, -1));
        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.CharactersSearchControl, OwnedWindowControlKind.Input, [], Search, 0, 0, 0));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.CharacterVoiceControl, f => f.Voice));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.CharacterRaceControl, f => f.Race));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.CharacterGenderControl, f => f.Gender));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.CharacterVolumeControl, f => f.Volume.ToString(CultureInfo.InvariantCulture)));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.CharacterEnabledControl, f => f.Enabled ? "on" : "off"));
        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.CharacterSampleControl, OwnedWindowControlKind.Button, [],
            "Play voice sample", 0, 1, PageName != null && LiveGen() && (SampleIgnoresVoice || Of(PageName).Voice != "(none)") ? 1 : 0));

        window.Commands[OwnedWindowActions.EditCharacterPrefix] = name => MappedNpcs.Contains(name) && OpenPage(name, false);
        window.Commands[OwnedWindowActions.ToolbarCharacterPrefix] = Toolbar;
        window.Commands[OwnedWindowActions.CharacterSetVoicePrefix] = label => VoiceLabels.Contains(label) && Write(label, (f, v) => f.Voice = v, "voice");
        window.Commands[OwnedWindowActions.CharacterSetRacePrefix] = race =>
            Enum.TryParse<NpcRaces>(race, out _) && Write(race, (f, v) => f.Race = v, "race");
        window.Commands[OwnedWindowActions.CharacterSetGenderPrefix] = gender =>
            Enum.TryParse<Genders>(gender, out _) && Write(gender, (f, v) => f.Gender = v, "gender");
        window.Commands[OwnedWindowActions.CharacterSetVolumePrefix] = arg => Percent(arg) is { } percent && WriteVolume(PageName, percent, percent);
        window.Commands[OwnedWindowActions.CharacterDragVolumeNextPrefix] = DragVolumeAndNext;
        window.Actions[OwnedWindowActions.CharacterGameVoice] = () => PageName != null && (_dev() || GameVoiceActionAlways) && GameVoiceClick(PageName);

        var previousOpen = window.OnOpen;
        window.OnOpen = () =>
        {
            previousOpen?.Invoke();
            Reset();
        };
    }

    private bool Pick(string arg)
    {
        var colon = arg.LastIndexOf(':');
        if (colon < 0 || !int.TryParse(arg[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)) return false;
        switch (arg[..colon])
        {
            case NativeConfigWindow.CharactersShowControl when index >= 0 && index < CharacterListView.ShowLabelKeys.Count:
                ShowList();
                ShowPlayers = index == 1;
                break;
            case NativeConfigWindow.CharactersQuestsControl when index >= 0 && index < CharacterListView.QuestFilters.Count:
                ShowList();
                QuestIndex = index;
                break;
            default:
                return false;
        }
        Filter();
        return true;
    }

    public Fields Of(string name)
    {
        if (!Characters.TryGetValue(name, out var fields)) Characters[name] = fields = new Fields();
        return fields;
    }

    /// <summary>A reopened window starts on the list with empty filters (<c>OnSetup</c>).</summary>
    public void Reset()
    {
        PageName = null;
        Collapsed = false;
        Advanced = false;
        List.First = 0;
        Clips.First = 0;
        if (KeepsFiltersOnReopen) return;
        ShowPlayers = false;
        QuestIndex = 0;
        Search = "";
    }

    public List<string> Filtered()
    {
        var questType = CharacterListView.QuestFilters[QuestIndex].QuestType;
        var term = Search.Trim();
        return (ShowPlayers ? Players : MappedNpcs)
            .Where(n => questType == null || HasQuestType(n, questType.Value))
            .Where(n => term.Length == 0 || n.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool SeededQuestType(string name, int questType)
    {
        for (var i = 1; i <= E2eListSeed.Characters; i++)
            if (E2eListSeed.CharacterName(i) == name)
                return (int)E2eListSeed.SeedTypes[(i - 1) % E2eListSeed.SeedTypes.Length] == questType;
        return false;
    }

    private int ClipRowCount()
    {
        if (PageName == null) return 0;
        var clips = ClipsOf(PageName);
        return clips == 0 ? 0 : Collapsed ? 1 : 1 + clips;
    }

    private void Filter()
    {
        List.ScrollTo(0);
    }

    private void ShowList()
    {
        _selectTab();
        PageName = null;
    }

    private bool ShowPage()
    {
        _selectTab();
        if (PageName != null) return true;
        var rows = Filtered();
        return rows.Count > 0 && OpenPage(rows[0], ShowPlayers, rows);
    }

    private bool OpenPage(string name, bool player, List<string>? rows = null)
    {
        _selectTab();
        if (rows == null)
        {
            ShowPlayers = player;
            QuestIndex = 0;
            Search = "";
            rows = Filtered();
        }
        if (PageName != name)
        {
            Collapsed = false;
            Clips.First = 0;
        }
        PageName = name;
        _pageRows = rows;
        return true;
    }

    private bool Back()
    {
        if (!ShowPage()) return false;
        PageName = null;
        if (BackToTop) List.First = 0;
        return true;
    }

    private bool Neighbor(int delta)
    {
        if (!ShowPage()) return false;
        var index = _pageRows.IndexOf(PageName!);
        var next = NoWrap ? Math.Clamp(index + delta, 0, _pageRows.Count - 1) : ((index + delta) % _pageRows.Count + _pageRows.Count) % _pageRows.Count;
        VolumeWritesAtPageChange.Add(Writes.Count(w => w.Control == "volume"));
        OpenPage(_pageRows[next], ShowPlayers, _pageRows);
        return true;
    }

    private static int? Percent(string arg) =>
        int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent) && percent is >= 0 and <= 200 ? percent : null;

    /// <summary>The value is pending while the page changes and is stored after it, like the window's debounce.</summary>
    private bool DragVolumeAndNext(string arg)
    {
        if (PageName is not { } dragged || Percent(arg) is not { } percent) return false;
        Neighbor(1);
        foreach (var name in DragStoresFor(dragged, PageName)) WriteVolume(name, percent, DragShows(percent));
        return true;
    }

    private bool WriteVolume(string? name, int percent, int shown)
    {
        if (name == null) return false;
        Of(name).Volume = shown;
        Writes.Add((name, "volume", percent.ToString(CultureInfo.InvariantCulture)));
        StoreVolume?.Invoke(name, percent);
        return true;
    }

    private bool Toggle()
    {
        if (!ShowPage() || ClipsOf(PageName!) == 0) return false;
        if (!ToggleDoesNothing) Collapsed = !Collapsed;
        Clips.ScrollTo(Clips.First);
        return true;
    }

    private bool ToggleAdvanced()
    {
        if (!ShowPage()) return false;
        Advanced = !Advanced;
        return true;
    }

    private bool OpenFirstClip()
    {
        if (!ShowPage() || Collapsed || ClipsOf(PageName!) == 0) return false;
        var clip = Math.Max(1, Clips.First);
        _windows.ShowFullText($"{PageName} - Main Scenario", PopupText?.Invoke(clip) ?? E2eListSeed.ClipText(PageName!, clip));
        return true;
    }

    private bool Toolbar(string name)
    {
        if (MappedNpcs.Contains(name)) return OpenPage(name, false);
        if (Players.Contains(name)) return OpenPage(name, true);
        _selectTab();
        PageName = null;
        if (ToolbarIgnoresUnknown) return true;
        ShowPlayers = false;
        QuestIndex = 0;
        Search = name;
        Filter();
        return true;
    }

    private bool Write(string value, Action<Fields, string> set, string control)
    {
        if (PageName == null) return false;
        set(Of(PageName), value);
        Writes.Add((PageName, control, value));
        return true;
    }

    private OwnedWindowControl ReadOnly(string name, Func<Fields, string> shown) =>
        new(name, OwnedWindowControlKind.Button, [], PageName == null ? null : shown(Of(PageName)), 0, 1, PageName == null ? 0 : 1);

    /// <summary>What the tab draws at its level: (text, inside the panel clip).</summary>
    public List<(string Text, bool InClip)> Texts()
    {
        var texts = new List<(string, bool)>();
        if (PageName is not { } name)
        {
            texts.AddRange(new[] { "Search name or voice...", "Show", "Quests", "Name", "Race - gender", "Voice", "Clips" }.Select(t => (t, true)));
            texts.AddRange(Filtered().Skip(List.First).Take(List.Visible).Select(n => (n, true)));
            var total = Filtered().Sum(ClipsOf);
            texts.Add(("Generate all missing", true));
            texts.Add((string.Format(CultureInfo.InvariantCulture, "{0} / {1} clips", 0, total), !CounterCutOff));
            return texts;
        }
        var fields = Of(name);
        var clips = ClipsOf(name);
        texts.Add(("Back", true));
        texts.Add(($"{name} - {fields.Race} - {fields.Gender} - {(ShowPlayers ? "Player" : "NPC")}", true));
        texts.Add(($"{_pageRows.IndexOf(name) + 1} / {_pageRows.Count}", true));
        texts.Add(("Voice", true));
        texts.Add(("Voice this character", true));
        texts.Add((GameVoiceLine, true));
        if (_dev() || DevButtonAlways) texts.Add((GameVoiceButtonText, true));
        texts.Add(($"{(Advanced ? "[-]" : "[+]")} Advanced", true));
        texts.Add(($"Voice clips - 0 / {clips}", true));
        texts.Add(("Generate missing", true));
        texts.Add(("Delete saved", !DeleteCutOff));
        var rows = clips == 0 ? [] : Collapsed
            ? new List<string> { $"[+] Main Scenario  0 / {clips}" }
            : [$"[-] Main Scenario  0 / {clips}", .. Enumerable.Range(1, clips).Select(c => E2eListSeed.ClipText(name, c))];
        texts.AddRange(rows.Skip(Clips.First).Take(Clips.Visible).Select(r => (r, true)));
        return texts;
    }

    /// <summary>The texts as a window without its own tab row draws them.</summary>
    public List<OwnedWindowText> Items() =>
        Texts().Select((t, i) => new OwnedWindowText(t.Text, 300, 50, false, 0, 40 + i * 20, InClip: t.InClip)).ToList();
}
