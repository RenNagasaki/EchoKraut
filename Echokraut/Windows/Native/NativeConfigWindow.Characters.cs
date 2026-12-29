using Echokraut.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;
using KamiToolKit.UI.Nodes.Layout;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The Characters top tab, level 1: search, Show (NPCs/players) and Quests filters, the recycled character list and
/// the footer "Generate all missing" with its progress bar. Rows are loaded off the frame thread
/// (<see cref="Services.IVoiceClipManagerService.LoadCharacterRows"/>), the newest load is applied in <c>OnUpdate</c>;
/// a row click opens the character page (<c>NativeConfigWindow.CharacterPage.cs</c>). The batch state is the window's
/// one <see cref="CharacterBatchRunner"/>, shared with the page.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private const float CharRowHeight = 28f;
    private const float CharShowDropDownWidth = 140f;
    private const float CharQuestsDropDownWidth = 200f;
    private const float CharFooterHeight = 28f;

    private TextInputNode? _charSearch;
    private TextNode? _charShowLabel;
    private StringDropDownNode? _charShowDropDown;
    private TextNode? _charQuestsLabel;
    private StringDropDownNode? _charQuestsDropDown;
    private HorizontalListNode? _charHeader;
    private HorizontalLineNode? _charHeaderSep;
    private ListNode<CharacterRow, CharacterListRowNode>? _charList;
    private RecycledListScrollView<CharacterRow, CharacterListRowNode>? _charListView;
    private TextButtonNode? _charGenerateButton;
    private const float ProgressLabelGap = 8f;
    private StatusProgressBar? _charProgress;

    // Show survives a close, search and quest filter start empty again (ResetCharactersState); OnSetup builds the controls from them.
    private bool _charShowPlayers;
    private int? _charQuestType;
    private string _charSearchText = "";
    private DateTimeOffset? _charSearchSince;
    private readonly PendingPick _charPendingShow = new();
    private readonly PendingPick _charPendingQuests = new();

    private CharacterLoad<IReadOnlyList<CharacterRow>>? _charLoad;
    private bool _charLoadToTop;
    private IReadOnlyList<CharacterRow> _charRows = [];
    private List<CharacterRow> _charFiltered = [];
    private IReadOnlyDictionary<int, string> _charRaceGender = new Dictionary<int, string>();
    private bool _charBuilt;
    private bool _charSectionShown;
    private bool _charOnPage;
    private volatile bool _charClipsDirty;
    private DateTimeOffset? _charRefreshSince;
    private (int Npcs, int Players)? _charMappedCounts;
    private CharacterRow? _charPendingRow;

    // An opener from outside (window manager): applied in OnUpdate, survives the OnSetup of a closed window.
    private CharacterTarget? _charPendingTarget;
    private CharacterTarget? _charTargetAwaitingLoad;

    private CharacterBatchRunner? _batch;
    private volatile string? _genResultText;
    private string? _charButtonText;
    private (float Fraction, string Count, string Action)? _charProgressShown;
    private readonly BatchProgressBarState _charBar = new();

    private NativeConfirmWindow? _charConfirmWindow;

    /// <summary>Internal name of the character page's "Delete saved" confirmation (closing it = Cancel).</summary>
    public const string CharactersConfirmId = "EKCharactersConfirm";

    /// <summary>The "Delete saved" popup, exposed so <c>NativeWindowManager.OwnedWindows</c> covers it.</summary>
    internal KamiToolKit.Core.Primitives.NativeAddon? CharactersConfirmWindow => _charConfirmWindow;

    private CharacterBatchRunner Batch => _batch ??= new CharacterBatchRunner(GenerateBatch, OnCharacterLoadError);

    private Task<BulkGenerationSummary> GenerateBatch(IReadOnlyList<VoiceClipEntity> clips, Action<int, int> progress,
        CancellationToken ct) => _voiceClipManager.GenerateAllUnsaved(clips, progress, ct);

    private void OnCharacterLoadError(Exception ex) =>
        _log.Warning(nameof(OnCharacterLoadError), ex.Message, new EKEventId(0, TextSource.None));

    // ── Setup ────────────────────────────────────────────────────────────────

    private void BuildCharacters()
    {
        var x = _topContentPos.X;
        var y = _topContentPos.Y;
        var w = _contentWidth;
        var bottom = _topContentPos.Y + _topContentSize.Y;

        var showLabelW = LabelWidth(Loc.S("Show"));
        var questsLabelW = LabelWidth(Loc.S("Quests"));
        var searchW = w - showLabelW - CharShowDropDownWidth - questsLabelW - CharQuestsDropDownWidth - 4 * 8;
        _charSearch = Input(Loc.S("Search name or voice..."), searchW, 80, _charSearchText, OnCharacterSearchInput);
        _charSearch.Position = new Vector2(x, y);
        var cx = x + searchW + 8;
        _charShowLabel = Label(Loc.S("Show"), showLabelW);
        _charShowLabel.Position = new Vector2(cx, y + 5);
        cx += showLabelW + 8;
        var showOptions = CharacterListView.ShowLabelKeys.Select(k => Loc.S(k)).ToList();
        _charShowDropDown = new StringDropDownNode
        {
            Size = new Vector2(CharShowDropDownWidth, 24),
            Position = new Vector2(cx, y + 2),
            Options = showOptions,
        };
        _dropDowns.Register(this, DropDownNames.CharactersShow, _charShowDropDown);
        SetDropDownSilent(_charShowDropDown, showOptions[_charShowPlayers ? 1 : 0]);
        _charShowDropDown.OnOptionSelected = _charPendingShow.Store;
        cx += CharShowDropDownWidth + 8;
        _charQuestsLabel = Label(Loc.S("Quests"), questsLabelW);
        _charQuestsLabel.Position = new Vector2(cx, y + 5);
        cx += questsLabelW + 8;
        _charQuestsDropDown = new StringDropDownNode
        {
            Size = new Vector2(CharQuestsDropDownWidth, 24),
            Position = new Vector2(cx, y + 2),
            MaxListOptions = 8,
            Options = CharacterListView.QuestFilters.Select(f => Loc.S(f.LabelKey)).ToList(),
        };
        _dropDowns.Register(this, DropDownNames.CharactersQuests, _charQuestsDropDown);
        SetDropDownSilent(_charQuestsDropDown, Loc.S(CharacterListView.QuestFilterKey(_charQuestType)));
        _charQuestsDropDown.OnOptionSelected = _charPendingQuests.Store;

        var headerY = y + CharRowHeight + 6;
        var rowW = w - 16;
        _charHeader = new HorizontalListNode
        {
            Size = new Vector2(rowW, 20),
            ItemSpacing = CharacterListRowNode.Gap,
            Position = new Vector2(x, headerY),
        };
        _charHeader.AddNode(HeaderLabel(Loc.S("Name"), CharacterListRowNode.NameWidth));
        _charHeader.AddNode(HeaderLabel(Loc.S("Race - gender"), CharacterListRowNode.RaceGenderWidth));
        _charHeader.AddNode(HeaderLabel(Loc.S("Voice"), CharacterListRowNode.VoiceWidth(rowW)));
        _charHeader.AddNode(HeaderLabel(Loc.S("Clips"), CharacterListRowNode.ClipsWidth));
        _charHeaderSep = Separator(w);
        _charHeaderSep.Position = new Vector2(x, headerY + 20);

        var listY = headerY + 26;
        var footerY = bottom - CharFooterHeight;
        // Everything before Size: setting Size creates the rows, which take EnableSelection and NodeReferenceData.
        _charList = new ListNode<CharacterRow, CharacterListRowNode>
        {
            EnableSelection = true,
            AutoResetScroll = false,
            ItemSpacing = 0,
            NodeReferenceData = new CharacterListRowContext(_charRaceGender),
            PlaceholderStringTextId = 0,
            PlaceholderString = Loc.S(CharacterListView.NoCharactersLabel),
            Size = new Vector2(w, footerY - 4 - listY),
            Position = new Vector2(x, listY),
        };
        _charList.OnOptionSelected = OnCharacterRowSelected;
        _charListView ??= new RecycledListScrollView<CharacterRow, CharacterListRowNode>(() => _charList);

        _charButtonText = null;
        _charGenerateButton = Button(Loc.S("Generate all missing"), 170, OnCharactersGenerateAllClick);
        _charGenerateButton.Position = new Vector2(x, footerY);
        var barX = _charGenerateButton.Width + 8;
        _charProgress = new StatusProgressBar
        {
            Position = new Vector2(x + barX, footerY - 2),
            Size = new Vector2(w - barX - 18, CharFooterHeight),
        };
        _charProgressShown = null;

        BuildCharacterPage();
        ApplyCharacterLevelVisibility();
    }

    private static float LabelWidth(string text)
    {
        var measure = Label(text, 200);
        var width = measure.GetTextDrawSize(text).X + 6;
        // Measuring only, never attached: KamiToolKit force-disposes unattached nodes at unload.
        measure.Dispose();
        return Math.Max(30f, width);
    }

    /// <summary>List nodes first, page nodes next, the dropdowns last so their open lists draw over the rest.</summary>
    private void AddCharactersNodes()
    {
        foreach (var node in CharacterListNodes()) AddNode(node);
        AddNode(_charList!);
        AddCharacterPageNodes();
        AddNode(_charShowDropDown!);
        AddNode(_charQuestsDropDown!);
    }

    private IEnumerable<NodeBase> CharacterListNodes()
    {
        if (_charSearch != null) yield return _charSearch;
        if (_charShowLabel != null) yield return _charShowLabel;
        if (_charQuestsLabel != null) yield return _charQuestsLabel;
        if (_charHeader != null) yield return _charHeader;
        if (_charHeaderSep != null) yield return _charHeaderSep;
        if (_charGenerateButton != null) yield return _charGenerateButton;
        if (_charProgress != null) yield return _charProgress;
    }

    /// <summary>OnSetup creates new nodes: start on the list, build it on first view, page groups collapsed by default.</summary>
    private void ResetCharactersState()
    {
        _charBuilt = false;
        _charSectionShown = false;
        _charOnPage = false;
        _charPendingRow = null;
        _charRefreshSince = null;
        _charMappedCounts = null;
        _charSearchSince = null;
        _charSearchText = "";
        _charQuestType = null;
        _charPendingShow.Clear();
        _charPendingQuests.Clear();
        _charLoad?.Cancel();
        ResetCharacterPageState();
    }

    private void DisposeCharacters()
    {
        _charLoad?.Dispose();
        _batch?.Stop();
        DisposeCharacterPage();
        CloseConfirm(ref _charConfirmWindow);
    }

    // ── Visibility ───────────────────────────────────────────────────────────

    private void ShowCharactersSection(bool visible)
    {
        if (_charSectionShown == visible) return;
        _charSectionShown = visible;
        if (!visible) FlushPageVolume();
        ApplyCharacterLevelVisibility();
        if (!visible) return;
        if (!_charBuilt) RequestCharacterBuild(toTop: true);
        else MarkCharactersDirty();
        if (_charOnPage) MarkPageDirty();
    }

    /// <summary>Shows the nodes of the current level only; both recycled lists go through SetRecycledListVisible.</summary>
    private void ApplyCharacterLevelVisibility()
    {
        var list = _charSectionShown && !_charOnPage;
        foreach (var node in CharacterListNodes()) SetVisible(node, list);
        SetVisible(_charShowDropDown, list);
        SetVisible(_charQuestsDropDown, list);
        SetRecycledListVisible(_charList, list);
        ApplyCharacterPageVisibility(_charSectionShown && _charOnPage);
        _charButtonText = null;
        _charProgressShown = null;
        _collisionListStale = true;
    }

    /// <summary>A dropdown value set without its callback (the KTK pattern: option + label).</summary>
    private static void SetDropDownSilent(StringDropDownNode? node, string label)
    {
        if (node == null) return;
        node.SelectedOption = label;
        node.LabelNode.String = label;
    }

    /// <summary>Goes back to the list (Back, character gone, outside opener); a pending volume is stored first.</summary>
    private void ShowCharactersList()
    {
        FlushPageVolume();
        _charSample?.StopIfOwn();
        if (!_charOnPage) return;
        _dropDowns.CollapseOpen(this);
        _charOnPage = false;
        ApplyCharacterLevelVisibility();
        MarkCharactersDirty();
    }

    // ── Events (any thread: flags only) ──────────────────────────────────────

    private void OnCharacterClipsChanged()
    {
        _charClipsDirty = true;
        _pageClipsDirty = true;
    }

    private void MarkCharactersDirty() => _charClipsDirty = true;

    // ── Openers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The window manager's character opener: opens or switches to the Characters tab; <c>OnUpdate</c> resets the
    /// list filter for the target and opens its page once the rows are loaded (the list when it is not mapped or not
    /// in them). Framework thread.
    /// </summary>
    internal void OpenCharacterAt(CharacterTarget target, int tab)
    {
        // The target resets the list filters and switches the level next frame.
        _dropDowns.CollapseOpen(this);
        _charPendingTarget = target;
        OpenAt(tab, false);
    }

    private void ApplyCharacterTarget(CharacterTarget target)
    {
        FlushPageVolume();
        var filter = CharacterListView.FilterFor(target);
        _charShowPlayers = filter.Players;
        _charQuestType = filter.QuestType;
        _charSearchText = filter.Search;
        _charSearchSince = null;
        _charPendingShow.Clear();
        _charPendingQuests.Clear();
        _charSearch?.SetValueSilent(filter.Search);
        SetDropDownSilent(_charShowDropDown, Loc.S(CharacterListView.ShowLabelKeys[filter.Players ? 1 : 0]));
        SetDropDownSilent(_charQuestsDropDown, Loc.S(CharacterListView.QuestFilterKey(filter.QuestType)));
        ShowCharactersList();
        _charTargetAwaitingLoad = target.Npc != null ? target : null;
        RequestCharacterBuild(toTop: true);
    }

    // ── Input handlers (store only, OnUpdate applies) ────────────────────────

    private void OnCharacterSearchInput(string text)
    {
        _charSearchText = text;
        _charSearchSince = _time.GetUtcNow();
    }

    private void OnCharacterRowSelected(CharacterRow row) => _charPendingRow = row;

    private void OnCharactersGenerateAllClick()
    {
        if (Batch.Running)
        {
            Batch.Stop();
            return;
        }
        if (!_config.HasLiveGeneration || _voiceClipManager.IsGenerating) return;
        var rows = _charFiltered.ToList();
        var questType = _charQuestType;
        _genResultText = null;
        Batch.Start(ct => _voiceClipManager.MissingClips(rows, questType, ct));
    }

    // ── Per frame ────────────────────────────────────────────────────────────

    private void UpdateCharacters(AtkUnitBase* addon, bool liveGen, bool dev)
    {
        if (Batch.TakeEnded(out var summary))
        {
            _genResultText = summary != null ? VoiceClipGenerationText.Summary(summary) : null;
            MarkCharactersDirty();
            MarkPageDirty();
        }
        var batchRunning = Batch.Running;
        _charBar.Track(batchRunning, Batch.Progress);
        _pageBar.Track(batchRunning, Batch.Progress);
        WriteDueVolume();
        if (_activeTopTab != DeveloperModeView.CharactersTab) return;

        if (_charPendingTarget is { } target)
        {
            _charPendingTarget = null;
            ApplyCharacterTarget(target);
        }
        ApplyCharacterFilterPicks();
        UpdateCharacterRows();

        if (_charOnPage) UpdateCharacterPage(liveGen, dev);
        else UpdateCharacterListFooter(liveGen);
    }

    private void ApplyCharacterFilterPicks()
    {
        if (_charPendingShow.Take() is { } show)
        {
            var players = show == Loc.S(CharacterListView.PlayersLabel);
            SetDropDownSilent(_charShowDropDown, show);
            if (players != _charShowPlayers)
            {
                _charShowPlayers = players;
                RequestCharacterBuild(toTop: true);
            }
        }
        if (_charPendingQuests.Take() is { } quests)
        {
            SetDropDownSilent(_charQuestsDropDown, quests);
            var questType = QuestTypeForLabel(quests);
            if (questType != _charQuestType)
            {
                _charQuestType = questType;
                RequestCharacterBuild(toTop: true);
            }
        }
    }

    private static int? QuestTypeForLabel(string label)
    {
        foreach (var (questType, key) in CharacterListView.QuestFilters)
            if (Loc.S(key) == label) return questType;
        return null;
    }

    private void UpdateCharacterRows()
    {
        var now = _time.GetUtcNow();
        if (DebounceView.IsDue(_charSearchSince, now, DebounceView.SearchDelay))
        {
            _charSearchSince = null;
            ApplyCharacterFilter(toTop: true);
        }

        var mapped = (_npcData.MappedNpcs.Count, _npcData.MappedPlayers.Count);
        if (_charMappedCounts != mapped)
        {
            if (_charMappedCounts != null) _charClipsDirty = true;
            _charMappedCounts = mapped;
        }
        if (_charClipsDirty)
        {
            _charClipsDirty = false;
            _charRefreshSince ??= now;
        }
        if (DebounceView.IsDue(_charRefreshSince, now, DebounceView.RefreshDelay))
        {
            _charRefreshSince = null;
            RequestCharacterBuild(toTop: false);
        }

        if (_charLoad != null && _charLoad.TryTake(out var rows)) ApplyCharacterRows(rows);

        if (_charPendingRow is { } row)
        {
            _charPendingRow = null;
            OpenCharacterPage(row, _charFiltered);
        }
    }

    private void RequestCharacterBuild(bool toTop)
    {
        _charBuilt = true;
        _charRefreshSince = null;
        // A refresh keeps the position unless a filter change already asked for the top.
        _charLoadToTop = toTop || (_charLoad?.Running == true && _charLoadToTop);
        var query = new CharacterRowQuery(_charShowPlayers, _charQuestType, _clientState.ClientLanguage);
        _charLoad ??= new CharacterLoad<IReadOnlyList<CharacterRow>>(OnCharacterLoadError);
        _charLoad.Start(ct => _voiceClipManager.LoadCharacterRows(query, ct));
    }

    private void ApplyCharacterRows(IReadOnlyList<CharacterRow> rows)
    {
        _charRows = rows;
        _charBar.RowsReloaded(Batch.Running);
        var mapped = _charShowPlayers ? _npcData.MappedPlayers : _npcData.MappedNpcs;
        _charRaceGender = CharacterListView.RaceGenderTexts(rows, mapped);
        ApplyCharacterFilter(_charLoadToTop);
        _charLoadToTop = false;

        if (_charTargetAwaitingLoad is not { } target) return;
        _charTargetAwaitingLoad = null;
        if (CharacterListView.RowFor(_charFiltered, target) is { } row)
            OpenCharacterPage(row, _charFiltered);
    }

    /// <summary>One Options set and one scroll through the scrollbar path (the setter does not refresh collision).</summary>
    private void ApplyCharacterFilter(bool toTop)
    {
        _charFiltered = CharacterListView.Filter(_charRows, _charSearchText);
        if (_charList == null || _charListView == null) return;
        _charList.NodeReferenceData = new CharacterListRowContext(_charRaceGender);
        // Read before Options: after a shrink no row is visible any more and this would be -1.
        var first = _charListView.FirstVisible;
        _charList.Options = _charFiltered;
        _charListView.ScrollTo(toTop || first < 0 ? 0 : first);
        _charProgressShown = null;
    }

    private void UpdateCharacterListFooter(bool liveGen)
    {
        var running = Batch.Running;
        var label = Loc.S(running ? "Stop" : "Generate all missing");
        if (_charButtonText != label && _charGenerateButton != null)
        {
            _charButtonText = label;
            _charGenerateButton.String = label;
        }
        Dim(_charGenerateButton, CharacterPageView.CanUseGenerateButton(liveGen, running));

        var (saved, total) = CharacterListView.Totals(_charFiltered);
        ApplyProgress(_charProgress, ref _charProgressShown, _charBar.Shown(saved, total, CharacterListView.TotalsText(_charFiltered)));
        RecycledListHover.Update(_charList);
    }

    /// <summary>Progress bar texts as the old Voice Clip Manager showed them; written only when they change.</summary>
    private void ApplyProgress(StatusProgressBar? bar, ref (float Fraction, string Count, string Action)? shown,
        (int Done, int Total, string Text) progress)
    {
        if (bar == null) return;
        var fraction = progress.Total > 0 ? (float)progress.Done / progress.Total : 0f;
        var state = (fraction, progress.Text, ProgressActionText());
        if (shown == state) return;
        shown = state;
        bar.SetProgress(fraction, progress.Text);
        bar.ActionText = state.Item3;
        // Both labels span the bar: the action text ends before the right-aligned count.
        bar.ActionLabel.AddTextFlags(TextFlags.Ellipsis);
        var countWidth = bar.CountLabel.GetTextDrawSize(progress.Text).X;
        bar.ActionLabel.Size = new Vector2(Math.Max(0f, bar.Width - countWidth - ProgressLabelGap), bar.ActionLabel.Height);
    }

    private string ProgressActionText()
    {
        if (Batch.Running || _voiceClipManager.IsGenerating)
            return _voiceClipManager.IsWaitingForLive
                ? VoiceClipGenerationText.WaitingForLiveText
                : Loc.S("Generating voice clips...");
        return _genResultText ?? Loc.S("Generation progress");
    }
}
