using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Helper.Functional.GameVoice;
using Echokraut.Localization;
using Echokraut.Services;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.UI;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;
using KamiToolKit.UI.Nodes.Layout;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The Characters tab, level 2: one character's page. Every change is stored at once through
/// <see cref="ICharacterEditService"/> (dropdown picks are stored by the callback and applied in <c>OnUpdate</c>; the
/// volume goes through <see cref="KeyedDebounce{TKey, TValue}"/> and is flushed before the shown character changes). The page
/// re-resolves the canonical <see cref="NpcMapData"/> by identity whenever the mapped list changed, so code-driven
/// changes show; a character that is gone returns the tab to the list. Clip groups come from
/// <see cref="IVoiceClipManagerService.LoadClipGroups"/> off the frame thread.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private const float PageLeftWidth = 320f;
    private const float PageColumnGap = 16f;
    private const float PageNavButtonWidth = 32f;
    private const float PagePositionWidth = 90f;
    private const float PageGameVoiceButtonSlot = 36f;

    private TextButtonNode? _pageBackButton;
    private TextButtonNode? _pagePrevButton;
    private TextButtonNode? _pageNextButton;
    private TextNode? _pageHeaderText;
    private TextNode? _pagePositionText;
    private TextNode? _pageVoiceLabel;
    private StringDropDownNode? _pageVoiceDropDown;
    private TextNode? _pageVolumeLabel;
    private SliderNode? _pageVolumeSlider;
    private TextNode? _pageVolumeText;
    private CheckboxNode? _pageEnabledCheck;
    private VoiceSampleButton? _charSample;
    private TextNode? _pageGameVoiceLabel;
    private TextButtonNode? _pageGameVoiceButton;
    private TextButtonNode? _pageAdvancedToggle;
    private TextNode? _pageRaceLabel;
    private StringDropDownNode? _pageRaceDropDown;
    private TextNode? _pageGenderLabel;
    private StringDropDownNode? _pageGenderDropDown;
    private TextNode? _pageCountText;
    private TextButtonNode? _pageGenerateButton;
    private TextButtonNode? _pageDeleteButton;
    private StatusProgressBar? _pageProgress;
    private HorizontalListNode? _pageClipHeader;
    private HorizontalLineNode? _pageClipHeaderSep;
    private ListNode<PageRow, CharacterClipRowNode>? _pageClipList;
    private RecycledListScrollView<PageRow, CharacterClipRowNode>? _pageClipListView;
    private float _pageLeftTop;

    private CharacterRow? _pageRow;
    private IReadOnlyList<CharacterRow> _pageRows = [];
    private IReadOnlyList<NpcMapData>? _pageNpcSource;
    private NpcMapData? _pageNpc;

    private CharacterVoiceOptions? _pageVoiceOptions;
    private (int Id, int Revision, Genders Gender, NpcRaces Race, string Voice, BodyType Body)? _pageVoiceKey;
    private IdentityOptions<NpcRaces>? _pageRaceOptions;
    private IdentityOptions<Genders>? _pageGenderOptions;
    private (int Id, NpcRaces Race, Genders Gender)? _pageIdentityKey;
    private bool? _pageShownEnabled;
    private int? _pageShownVolume;
    private readonly PendingPick _pagePendingVoice = new();
    private readonly PendingPick _pagePendingRace = new();
    private readonly PendingPick _pagePendingGender = new();
    private readonly KeyedDebounce<CharacterRow, float> _volumeDebounce;

    private bool _pageAdvanced;
    private (bool Dev, bool Advanced)? _pageLayout;
    private int? _pageNavDelta;
    private bool _pageBackRequested;
    private int? _pageToggleGroup;
    private Action? _pageClipAction;

    private CharacterLoad<IReadOnlyList<ClipGroup>>? _pageGroupsLoad;
    private IReadOnlyList<ClipGroup> _pageGroups = [];
    private HashSet<int>? _pageCollapsed;
    private volatile bool _pageClipsDirty;
    private DateTimeOffset? _pageRefreshSince;
    private readonly ConcurrentDictionary<int, ClipFacts> _pageFacts = new();
    private volatile int _pagePlayingId;

    private CharacterLoad<IReadOnlyList<VoiceClipEntity>>? _pageSavedLoad;
    private CharacterRow? _pageDeleteFor;
    private IReadOnlyList<VoiceClipEntity>? _pageDeleteClips;

    private sealed record PageGameVoice(int CharacterId, GameVoiceSpeakerResolution Resolution, GameVoiceNpcEditPlan Plan);
    private CharacterLoad<PageGameVoice>? _pageGameVoiceLoad;
    private PageGameVoice? _pageGameVoice;
    private volatile bool _pageGameVoiceRequested;
    private volatile string? _pageGameVoiceStatus;
    private volatile string? _pageGameVoicePendingOpen;

    private string? _pageHeaderShown;
    private string? _pagePositionShown;
    private string? _pageCountShown;
    private string? _pageGenerateShown;
    private string? _pageGameVoiceTextShown;
    private string? _pageGameVoiceButtonShown;
    private (float Fraction, string Count, string Action)? _pageProgressShown;

    /// <summary>The shown character's page, or null on the list (E2E reads and refuses through it).</summary>
    internal CharacterRow? ShownCharacter => _charOnPage ? _pageRow : null;

    // ── Setup ────────────────────────────────────────────────────────────────

    private void BuildCharacterPage()
    {
        var x = _topContentPos.X;
        var y = _topContentPos.Y;
        var w = _contentWidth;
        var bottom = _topContentPos.Y + _topContentSize.Y;

        _pageBackButton = Button(Loc.S("Back"), 80, OnPageBackClick);
        _pageBackButton.Position = new Vector2(x, y);
        var cx = x + _pageBackButton.Width + 8;
        _pagePrevButton = new TextButtonNode
        {
            Size = new Vector2(PageNavButtonWidth, 24), Position = new Vector2(cx, y), String = "<",
            TextTooltip = Loc.S("Previous character"), OnClick = OnPagePreviousClick,
        };
        cx += PageNavButtonWidth + 8;
        var headerW = x + w - PagePositionWidth - 8 - PageNavButtonWidth - 8 - cx;
        _pageHeaderText = Label(" ", headerW);
        _pageHeaderText.AddTextFlags(TextFlags.Ellipsis);
        _pageHeaderText.Position = new Vector2(cx, y + 3);
        cx += headerW + 8;
        _pageNextButton = new TextButtonNode
        {
            Size = new Vector2(PageNavButtonWidth, 24), Position = new Vector2(cx, y), String = ">",
            TextTooltip = Loc.S("Next character"), OnClick = OnPageNextClick,
        };
        _pagePositionText = Label(" ", PagePositionWidth);
        _pagePositionText.AlignmentType = AlignmentType.Right;
        _pagePositionText.Position = new Vector2(x + w - PagePositionWidth, y + 3);

        BuildCharacterPageLeft(x, y + 36);
        BuildCharacterPageRight(x + PageLeftWidth + PageColumnGap, y + 36, w - PageLeftWidth - PageColumnGap, bottom);
    }

    private void BuildCharacterPageLeft(float x, float y)
    {
        _pageLeftTop = y;
        _pageVoiceLabel = Label(Loc.S("Voice"), PageLeftWidth);
        _pageVoiceLabel.Position = new Vector2(x, y);
        _charSample = new VoiceSampleButton(new VoiceSampleController(_voiceTest, _npcData, ShownCharacterVoiceKey), 120);
        var dropDownW = PageLeftWidth - _charSample.Node.Width - 4;
        _charSample.Node.Position = new Vector2(x + dropDownW + 4, y + 20);
        _pageVoiceDropDown = new StringDropDownNode
        {
            Size = new Vector2(dropDownW, 24), Position = new Vector2(x, y + 20), MaxListOptions = 8, Options = [],
        };
        _dropDowns.Register(this, DropDownNames.PageVoice, _pageVoiceDropDown);
        _pageVoiceDropDown.OnOptionSelected = OnPageVoicePicked;

        _pageVolumeLabel = Label(Loc.S("Volume"), PageLeftWidth);
        _pageVolumeLabel.Position = new Vector2(x, y + 52);
        // Range before OnValueUpdate: setting it later fires the handler with the clamped value.
        _pageVolumeSlider = new SliderNode { Size = new Vector2(PageLeftWidth - 60, 20), Position = new Vector2(x, y + 72), Range = 0..200 };
        _pageVolumeSlider.OnValueUpdate = OnPageVolumeChanged;
        _pageVolumeText = Label(" ", 54);
        _pageVolumeText.Position = new Vector2(x + PageLeftWidth - 54, y + 72);

        _pageEnabledCheck = WithLabelColor(Check(Loc.S("Voice this character"), PageLeftWidth, true, OnPageEnabledChecked));
        _pageEnabledCheck.Position = new Vector2(x, y + 100);

        _pageGameVoiceLabel = Label(" ", PageLeftWidth);
        _pageGameVoiceLabel.AddTextFlags(TextFlags.WordWrap | TextFlags.MultiLine);
        _pageGameVoiceLabel.Size = new Vector2(PageLeftWidth, 36);
        _pageGameVoiceLabel.Position = new Vector2(x, y + 132);
        _pageGameVoiceButton = new TextButtonNode
        {
            Size = new Vector2(PageLeftWidth, 28), Position = new Vector2(x, y + 172),
            String = GameVoiceCharacterListView.NpcEditButtonText(null), OnClick = OnPageGameVoiceClick,
        };

        _pageAdvancedToggle = new TextButtonNode
        {
            Size = new Vector2(PageLeftWidth, 24), Position = new Vector2(x, y + 172),
            String = AdvancedToggleText(), OnClick = OnPageAdvancedClick,
        };
        _pageRaceLabel = Label(Loc.S("Race"), 80);
        _pageRaceDropDown = new StringDropDownNode { Size = new Vector2(PageLeftWidth - 84, 24), MaxListOptions = 8, Options = [] };
        _dropDowns.Register(this, DropDownNames.PageRace, _pageRaceDropDown);
        _pageRaceDropDown.OnOptionSelected = OnPageRacePicked;
        _pageGenderLabel = Label(Loc.S("Gender"), 80);
        _pageGenderDropDown = new StringDropDownNode { Size = new Vector2(PageLeftWidth - 84, 24), MaxListOptions = 8, Options = [] };
        _dropDowns.Register(this, DropDownNames.PageGender, _pageGenderDropDown);
        _pageGenderDropDown.OnOptionSelected = OnPageGenderPicked;
    }

    private void BuildCharacterPageRight(float x, float y, float w, float bottom)
    {
        _pageCountText = Label(" ", w);
        _pageCountText.Position = new Vector2(x, y);
        _pageGenerateShown = null;
        _pageGenerateButton = Button(Loc.S("Generate missing"), 150, OnPageGenerateClick);
        _pageGenerateButton.Position = new Vector2(x, y + 24);
        _pageDeleteButton = Button(Loc.S("Delete saved"), 130, OnPageDeleteClick);
        _pageDeleteButton.Position = new Vector2(x + _pageGenerateButton.Width + 8, y + 24);
        _pageProgress = new StatusProgressBar { Position = new Vector2(x, y + 54), Size = new Vector2(w - 18, 28) };

        CharacterClipRowNode.SourceWidth = MeasureSourceWidth();
        var rowW = w - 16;
        var headerY = y + 88;
        _pageClipHeader = new HorizontalListNode
        {
            Position = new Vector2(x, headerY), Size = new Vector2(rowW, 20), ItemSpacing = CharacterClipRowNode.Gap,
        };
        _pageClipHeader.AddNode(Spacer(CharacterClipRowNode.PlayColumnWidth, 20));
        _pageClipHeader.AddNode(HeaderLabel(Loc.S("Source"), CharacterClipRowNode.SourceWidth));
        _pageClipHeader.AddNode(HeaderLabel(Loc.S("Text"), CharacterClipRowNode.TextWidth(rowW)));
        _pageClipHeader.AddNode(HeaderLabel(Loc.S("Timestamp"), CharacterClipRowNode.TimestampWidth));
        _pageClipHeaderSep = Separator(w);
        _pageClipHeaderSep.Position = new Vector2(x, headerY + 20);

        var listY = headerY + 26;
        _pageClipList = new ListNode<PageRow, CharacterClipRowNode>
        {
            EnableSelection = false,
            AutoResetScroll = false,
            ItemSpacing = 0,
            NodeReferenceData = ClipRowContext(),
            PlaceholderStringTextId = 0,
            PlaceholderString = Loc.S("No voice clips found."),
            Size = new Vector2(w, bottom - listY),
            Position = new Vector2(x, listY),
        };
        _pageClipListView ??= new RecycledListScrollView<PageRow, CharacterClipRowNode>(() => _pageClipList);
    }

    private static float MeasureSourceWidth()
    {
        var measure = new TextNode { FontType = FontType.Axis, FontSize = 12 };
        var width = 70f;
        foreach (var source in new[] { TextSource.AddonTalk, TextSource.AddonBattleTalk, TextSource.AddonBubble, TextSource.Chat })
            width = Math.Max(width, measure.GetTextDrawSize(source.ToString()).X + 8);
        // Measuring only, never attached.
        measure.Dispose();
        return width;
    }

    private CharacterClipRowContext ClipRowContext() => new(
        OnPageClipPlay,
        OnPageClipGenerate,
        OnPageClipFullText,
        OnPageGroupToggle,
        PageFacts,
        PagePlayingId,
        LiveGeneration,
        ClipGenerating,
        PageGroupText,
        Loc.S("Game voice"));

    private bool LiveGeneration() => _config.HasLiveGeneration;

    private bool ClipGenerating() => _voiceClipManager.IsGenerating;

    private int? PagePlayingId() => _pagePlayingId == 0 ? null : _pagePlayingId;

    private ClipFacts PageFacts(PageRow row)
        => row.Clip != null && _pageFacts.TryGetValue(row.Clip.Id, out var facts) ? facts : row.Facts;

    private string PageGroupText(PageRow header) => CharacterPageView.GroupText(header, _pageRow?.IsPlayer == true);

    private IEnumerable<NodeBase> CharacterPageNodes()
    {
        NodeBase?[] nodes =
        [
            _pageBackButton, _pagePrevButton, _pageHeaderText, _pageNextButton, _pagePositionText,
            _pageVoiceLabel, _charSample?.Node, _pageVolumeLabel, _pageVolumeSlider, _pageVolumeText, _pageEnabledCheck,
            _pageGameVoiceLabel, _pageAdvancedToggle, _pageCountText, _pageGenerateButton, _pageDeleteButton,
            _pageProgress, _pageClipHeader, _pageClipHeaderSep,
        ];
        return nodes.OfType<NodeBase>();
    }

    private void AddCharacterPageNodes()
    {
        foreach (var node in CharacterPageNodes()) AddNode(node);
        AddNode(_pageGameVoiceButton!);
        AddNode(_pageRaceLabel!);
        AddNode(_pageGenderLabel!);
        AddNode(_pageClipList!);
        AddNode(_pageGenderDropDown!);
        AddNode(_pageRaceDropDown!);
        AddNode(_pageVoiceDropDown!);
    }

    private void ResetCharacterPageState()
    {
        _pageRow = null;
        _pageRows = [];
        _pageNpcSource = null;
        _pageNpc = null;
        _pageCollapsed = null;
        _pageGroups = [];
        _pageAdvanced = false;
        _pageLayout = null;
        _pageNavDelta = null;
        _pageBackRequested = false;
        _pageToggleGroup = null;
        _pageClipAction = null;
        _pageDeleteFor = null;
        _pageGroupsLoad?.Cancel();
        _pageSavedLoad?.Cancel();
        _pageGameVoiceLoad?.Cancel();
        ResetPageMirror();
    }

    /// <summary>Forgets what the page controls show, so the next frame fills them again (new character, new nodes).</summary>
    private void ResetPageMirror()
    {
        _pageVoiceKey = null;
        _pageIdentityKey = null;
        _pageShownEnabled = null;
        _pageShownVolume = null;
        _pagePendingVoice.Clear();
        _pagePendingRace.Clear();
        _pagePendingGender.Clear();
        ResetPageTexts();
    }

    private void ResetPageTexts()
    {
        _pageHeaderShown = null;
        _pagePositionShown = null;
        _pageCountShown = null;
        _pageGenerateShown = null;
        _pageGameVoiceTextShown = null;
        _pageGameVoiceButtonShown = null;
        _pageProgressShown = null;
    }

    private void DisposeCharacterPage()
    {
        _pageGroupsLoad?.Dispose();
        _pageSavedLoad?.Dispose();
        _pageGameVoiceLoad?.Dispose();
    }

    // ── Visibility and layout ────────────────────────────────────────────────

    private void ApplyCharacterPageVisibility(bool visible)
    {
        foreach (var node in CharacterPageNodes()) SetVisible(node, visible);
        SetVisible(_pageVoiceDropDown, visible);
        SetRecycledListVisible(_pageClipList, visible);
        _pageLayout = null;
        if (!visible)
        {
            SetVisible(_pageGameVoiceButton, false);
            SetVisible(_pageRaceLabel, false);
            SetVisible(_pageRaceDropDown, false);
            SetVisible(_pageGenderLabel, false);
            SetVisible(_pageGenderDropDown, false);
        }
        ResetPageTexts();
    }

    /// <summary>The game-voice button (developer mode) and the Advanced section move the rows below them.</summary>
    private void LayoutPageLeft(bool dev)
    {
        if (_pageLayout == (dev, _pageAdvanced)) return;
        if (_pageLayout is { Advanced: true } && !_pageAdvanced) _dropDowns.CollapseOpen(this);
        _pageLayout = (dev, _pageAdvanced);
        var x = _topContentPos.X;
        var y = _pageLeftTop + 172;
        SetVisible(_pageGameVoiceButton, dev);
        if (dev) y += PageGameVoiceButtonSlot;
        if (_pageAdvancedToggle != null)
        {
            _pageAdvancedToggle.Position = new Vector2(x, y);
            _pageAdvancedToggle.String = AdvancedToggleText();
        }
        PlaceIdentityRow(_pageRaceLabel, _pageRaceDropDown, x, y + 30);
        PlaceIdentityRow(_pageGenderLabel, _pageGenderDropDown, x, y + 60);
        _collisionListStale = true;
    }

    private void PlaceIdentityRow(TextNode? label, StringDropDownNode? dropDown, float x, float y)
    {
        if (label != null) label.Position = new Vector2(x, y + 3);
        if (dropDown != null) dropDown.Position = new Vector2(x + 84, y);
        SetVisible(label, _pageAdvanced);
        SetVisible(dropDown, _pageAdvanced);
    }

    private string AdvancedToggleText() => $"{(_pageAdvanced ? "[-]" : "[+]")} {Loc.S("Advanced")}";

    // ── Open, navigate ───────────────────────────────────────────────────────

    /// <summary>Shows <paramref name="row"/>; previous/next walk <paramref name="rows"/> as it is now. False when the character is gone.</summary>
    private bool OpenCharacterPage(CharacterRow row, IReadOnlyList<CharacterRow> rows)
    {
        FlushPageVolume();
        if (CharacterListView.Canonical(row, MappedFor(row)) == null) return false;
        var sameCharacter = _pageRow?.CharacterId == row.CharacterId;
        if (!sameCharacter || !_charOnPage) _dropDowns.CollapseOpen(this);
        if (!sameCharacter) _charSample?.StopIfOwn();
        _pageRow = row;
        _pageRows = rows.ToList();
        _pageNpcSource = null;
        _pageNpc = null;
        ResetPageMirror();
        if (!sameCharacter)
        {
            _pageCollapsed = null;
            _pageGroups = [];
            _pageFacts.Clear();
            _pageGameVoice = null;
            _pageGameVoiceStatus = null;
            _pageDeleteFor = null;
            _pageSavedLoad?.Cancel();
            if (_pageClipList != null) _pageClipList.Options = [];
        }
        StartPageGroupsLoad();
        StartPageGameVoiceResolve();
        if (!_charOnPage)
        {
            _charOnPage = true;
            ApplyCharacterLevelVisibility();
        }
        return true;
    }

    /// <summary>The backend key of the shown character's assigned voice; null for "(none)" or without a shown page.</summary>
    private string? ShownCharacterVoiceKey() => ShownCharacter != null && PageNpc()?.voice is { Length: > 0 } voice ? voice : null;

    private IReadOnlyList<NpcMapData> MappedFor(CharacterRow row) => row.IsPlayer ? _npcData.MappedPlayers : _npcData.MappedNpcs;

    /// <summary>The canonical entry of the shown character; re-resolved only when the mapped list was replaced (copy-on-write).</summary>
    private NpcMapData? PageNpc()
    {
        if (_pageRow is not { } row) return null;
        var source = MappedFor(row);
        if (ReferenceEquals(source, _pageNpcSource)) return _pageNpc;
        _pageNpcSource = source;
        _pageNpc = CharacterListView.Canonical(row, source);
        return _pageNpc;
    }

    private void ShowPageNeighbor(int delta)
    {
        if (_pageRow is not { } row) return;
        if (CharacterListView.Neighbor(_pageRows, row.CharacterId, delta) is not { } next) return;
        if (!OpenCharacterPage(next, _pageRows)) ShowCharactersList();
    }

    private void OnPageBackClick() => _pageBackRequested = true;

    private void OnPagePreviousClick() => _pageNavDelta = -1;

    private void OnPageNextClick() => _pageNavDelta = 1;

    private void OnPageAdvancedClick() => _pageAdvanced = !_pageAdvanced;

    private void OnPageGroupToggle(int questType) => _pageToggleGroup = questType;

    // ── Pending picks and immediate writes ───────────────────────────────────

    private void OnPageVoicePicked(string label) => _pagePendingVoice.Store(label);

    private void OnPageRacePicked(string label) => _pagePendingRace.Store(label);

    private void OnPageGenderPicked(string label) => _pagePendingGender.Store(label);

    private void OnPageEnabledChecked(bool enabled)
    {
        if (_pageRow is not { } row) return;
        _pageShownEnabled = enabled;
        AfterPageWrite(_characterEdit.SetEnabled(row, enabled));
    }

    private void OnPageVolumeChanged(int percent)
    {
        if (_pageRow is not { } row) return;
        _pageShownVolume = percent;
        if (_pageVolumeText != null) _pageVolumeText.String = CharacterPageView.VolumeText(percent);
        if (_volumeDebounce.Set(row, percent / 100f) is { } other) WriteVolume(other);
    }

    private void WriteDueVolume()
    {
        if (_volumeDebounce.Due() is { } due) WriteVolume(due);
    }

    /// <summary>Stores a pending volume for the character it was dragged on (before the shown character changes).</summary>
    private void FlushPageVolume()
    {
        if (_volumeDebounce.Flush() is { } pending) WriteVolume(pending);
    }

    private void WriteVolume((CharacterRow Row, float Value) pending)
    {
        var stored = _characterEdit.SetVolume(pending.Row, pending.Value);
        if (_pageRow?.CharacterId != pending.Row.CharacterId) return;
        _pageNpcSource = null;
        if (stored == null) _pageBackRequested = true;
    }

    /// <summary>Applies the dropdown picks the callbacks stored; without live generation they are dropped (the fields are dimmed).</summary>
    private void ApplyPagePicks(NpcMapData npc, bool liveGen)
    {
        if (_pageRow is not { } row) return;
        var voice = _pagePendingVoice.Take();
        var race = _pagePendingRace.Take();
        var gender = _pagePendingGender.Take();
        if (voice == null && race == null && gender == null) return;
        if (!liveGen)
        {
            _pageVoiceKey = null;
            _pageIdentityKey = null;
            return;
        }
        if (voice != null && _pageVoiceOptions?.KeyFor(voice) is { } key)
            AfterPageWrite(_characterEdit.SetVoice(row, key));
        if (race == null && gender == null) return;
        var pickedRace = _pageRaceOptions?.ValueFor(race) ?? npc.EffectiveRace;
        var pickedGender = _pageGenderOptions?.ValueFor(gender) ?? npc.EffectiveGender;
        AfterPageWrite(_characterEdit.SetIdentity(row, pickedRace, pickedGender));
    }

    /// <summary>After a write: re-resolve the stored entry next frame, refresh the list and Home's line; null = gone.</summary>
    private void AfterPageWrite(NpcMapData? stored)
    {
        _pageNpcSource = null;
        _pageVoiceKey = null;
        _pageIdentityKey = null;
        _renderedLastLineVersion = -1;
        MarkCharactersDirty();
        if (stored == null) _pageBackRequested = true;
    }

    // ── Per frame ────────────────────────────────────────────────────────────

    private void UpdateCharacterPage(bool liveGen, bool dev)
    {
        if (_pageBackRequested)
        {
            _pageBackRequested = false;
            ShowCharactersList();
            return;
        }
        if (_pageNavDelta is { } delta)
        {
            _pageNavDelta = null;
            ShowPageNeighbor(delta);
            if (!_charOnPage) return;
        }
        if (_pageRow is not { } row || PageNpc() is not { } npc)
        {
            ShowCharactersList();
            return;
        }

        LayoutPageLeft(dev);
        ApplyPagePicks(npc, liveGen);
        MirrorPage(row, npc, liveGen);
        UpdatePageGroups();
        UpdatePageGameVoice(row);
        RunPageClipAction();
        OpenPendingDeleteConfirm(row);
        UpdatePageButtons(liveGen);
        _charSample?.Update(liveGen);
        UpdatePageRows();
        RecycledListHover.Update(_pageClipList);
    }

    /// <summary>Fills the page controls silently from the canonical entry, each only when its value changed.</summary>
    private void MirrorPage(CharacterRow row, NpcMapData npc, bool liveGen)
    {
        SetText(_pageHeaderText, ref _pageHeaderShown, CharacterPageView.HeaderText(row, npc));
        SetText(_pagePositionText, ref _pagePositionShown,
            CharacterListView.PositionText(CharacterListView.IndexOf(_pageRows, row.CharacterId), _pageRows.Count));

        var voiceKey = (row.CharacterId, _npcData.VoicesRevision, npc.EffectiveGender, npc.EffectiveRace, npc.voice ?? "", npc.BodyType);
        if (_pageVoiceKey != voiceKey && _pageVoiceDropDown is { IsCollapsed: true } voiceDropDown)
        {
            _pageVoiceKey = voiceKey;
            _pageVoiceOptions = CharacterPageView.VoiceOptions(_npcData.GetEchokrautVoices(), npc);
            voiceDropDown.Options = _pageVoiceOptions.Labels;
            SetDropDownSilent(voiceDropDown, _pageVoiceOptions.Selected);
        }

        var identityKey = (row.CharacterId, npc.EffectiveRace, npc.EffectiveGender);
        if (_pageIdentityKey != identityKey && _pageRaceDropDown is { IsCollapsed: true } raceDropDown
            && _pageGenderDropDown is { IsCollapsed: true } genderDropDown)
        {
            if (_pageIdentityKey?.Id != row.CharacterId)
            {
                _pageRaceOptions = CharacterPageView.IdentityOptions(npc.Race);
                _pageGenderOptions = CharacterPageView.IdentityOptions(npc.Gender);
                raceDropDown.Options = _pageRaceOptions.Labels;
                genderDropDown.Options = _pageGenderOptions.Labels;
            }
            _pageIdentityKey = identityKey;
            SetDropDownSilent(raceDropDown, _pageRaceOptions!.LabelFor(npc.EffectiveRace));
            SetDropDownSilent(genderDropDown, _pageGenderOptions!.LabelFor(npc.EffectiveGender));
        }

        if (_pageShownEnabled != npc.IsEnabled)
        {
            _pageShownEnabled = npc.IsEnabled;
            _pageEnabledCheck?.SetValueSilent(npc.IsEnabled);
        }
        var volume = CharacterPageView.VolumePercent(npc.Volume);
        if (!_volumeDebounce.HasPending && _pageShownVolume != volume)
        {
            _pageShownVolume = volume;
            _pageVolumeSlider?.SetValueSilent(volume);
            if (_pageVolumeText != null) _pageVolumeText.String = CharacterPageView.VolumeText(volume);
        }

        Dim(_pageVoiceDropDown, liveGen);
        Dim(_pageRaceDropDown, liveGen);
        Dim(_pageGenderDropDown, liveGen);
    }

    private static void SetText(TextNode? node, ref string? shown, string text)
    {
        if (node == null || shown == text) return;
        shown = text;
        node.String = text;
    }

    private void UpdatePageButtons(bool liveGen)
    {
        var running = Batch.Running;
        var saved = 0;
        var total = 0;
        foreach (var group in _pageGroups)
        {
            saved += group.Saved;
            total += group.Clips.Count;
        }
        SetText(_pageCountText, ref _pageCountShown, CharacterPageView.CountText(saved, total));
        var label = Loc.S(running ? "Stop" : "Generate missing");
        if (_pageGenerateShown != label && _pageGenerateButton != null)
        {
            _pageGenerateShown = label;
            _pageGenerateButton.String = label;
        }
        Dim(_pageGenerateButton, CharacterPageView.CanUseGenerateButton(liveGen, running));
        Dim(_pageDeleteButton, CharacterPageView.CanDeleteSaved(running || _voiceClipManager.IsGenerating, saved));
        ApplyProgress(_pageProgress, ref _pageProgressShown, saved, total,
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{saved}/{total}"));
    }

    private void UpdatePageRows()
    {
        if (_pageClipList == null) return;
        foreach (var node in _pageClipList.OptionNodes)
            if (node.IsVisible && node.ApplyState())
                _collisionListStale = true;
    }

    // ── Clip groups ──────────────────────────────────────────────────────────

    private void MarkPageDirty() => _pageClipsDirty = true;

    private void StartPageGroupsLoad()
    {
        if (_pageRow is not { } row) return;
        _pageRefreshSince = null;
        _pageClipsDirty = false;
        _pageGroupsLoad ??= new CharacterLoad<IReadOnlyList<ClipGroup>>(OnCharacterLoadError);
        _pageGroupsLoad.Start(ct => _voiceClipManager.LoadClipGroups(row, ct));
    }

    private void UpdatePageGroups()
    {
        var now = _time.GetUtcNow();
        if (_pageClipsDirty)
        {
            _pageClipsDirty = false;
            _pageRefreshSince ??= now;
        }
        if (DebounceView.IsDue(_pageRefreshSince, now, DebounceView.RefreshDelay)) StartPageGroupsLoad();

        if (_pageToggleGroup is { } questType)
        {
            _pageToggleGroup = null;
            TogglePageGroup(questType);
        }

        if (_pageGroupsLoad == null || !_pageGroupsLoad.TryTake(out var groups)) return;
        _pageGroups = groups;
        var first = _pageCollapsed == null ? 0 : _pageClipListView?.FirstVisible ?? 0;
        _pageCollapsed ??= CharacterPageView.DefaultCollapsed(groups);
        _pageFacts.Clear();
        ApplyPageRows(Math.Max(0, first));
    }

    private void TogglePageGroup(int questType)
    {
        if (_pageCollapsed == null) return;
        if (!_pageCollapsed.Remove(questType)) _pageCollapsed.Add(questType);
        var rows = CharacterPageView.Flatten(_pageGroups, _pageCollapsed);
        ApplyPageRows(Math.Max(0, rows.FindIndex(r => r.IsHeader && r.QuestType == questType)));
    }

    /// <summary>One Options set and one scroll back to <paramref name="firstRow"/> (clamped by the scroll view).</summary>
    private void ApplyPageRows(int firstRow)
    {
        if (_pageClipList == null || _pageClipListView == null || _pageCollapsed == null) return;
        _pageClipList.NodeReferenceData = ClipRowContext();
        _pageClipList.Options = CharacterPageView.Flatten(_pageGroups, _pageCollapsed);
        _pageClipListView.ScrollTo(firstRow);
    }

    // ── Clip actions (deferred to OnUpdate: no node work inside an ATK event) ─

    private void OnPageClipPlay(VoiceClipEntity clip) => _pageClipAction = () => PlayPageClip(clip);

    private void OnPageClipGenerate(VoiceClipEntity clip)
    {
        if (_voiceClipManager.IsGenerating || !_config.HasLiveGeneration) return;
        _pageClipAction = () => RegeneratePageClip(clip);
    }

    private void OnPageClipFullText(VoiceClipEntity clip) => _showFullText(_pageRow?.Name ?? "", clip.OriginalText);

    private void RunPageClipAction()
    {
        if (_pageClipAction is not { } action) return;
        _pageClipAction = null;
        action();
    }

    private void PlayPageClip(VoiceClipEntity clip)
    {
        if (_pagePlayingId == clip.Id)
        {
            _voiceClipManager.StopPlayback();
            _pagePlayingId = 0;
            return;
        }
        var hasAudio = _voiceClipManager.HasLocalAudio(clip);
        if (!hasAudio && (_voiceClipManager.IsGenerating || !_config.HasLiveGeneration)) return;
        _pagePlayingId = clip.Id;
        if (hasAudio)
        {
            _voiceClipManager.PlayVoiceClip(clip);
            return;
        }
        _genResultText = null;
        _voiceClipManager.GenerateForVoiceClip(clip).ContinueWith(OnPlayClipGenerated, clip, TaskScheduler.Default);
    }

    private void RegeneratePageClip(VoiceClipEntity clip)
    {
        _audioPlayback.ClearQueue(TextSource.VoiceTest);
        _pagePlayingId = 0;
        if (_voiceClipManager.HasLocalAudio(clip)) _voiceClipManager.DeleteAudioForVoiceClip(clip);
        _pageFacts[clip.Id] = default;
        _genResultText = null;
        _voiceClipManager.GenerateForVoiceClip(clip).ContinueWith(OnClipRegenerated, clip, TaskScheduler.Default);
    }

    private void OnPlayClipGenerated(Task<VoiceClipGenerationResult> task, object? state)
    {
        var clip = (VoiceClipEntity)state!;
        var result = ClipResult(task, clip);
        if (result == VoiceClipGenerationResult.Generated) _voiceClipManager.PlayVoiceClip(clip);
        else _pagePlayingId = 0;
    }

    private void OnClipRegenerated(Task<VoiceClipGenerationResult> task, object? state) =>
        ClipResult(task, (VoiceClipEntity)state!);

    /// <summary>Single-clip result for the progress bar, the clip's facts probed again, the groups refreshed. Thread pool.</summary>
    private VoiceClipGenerationResult ClipResult(Task<VoiceClipGenerationResult> task, VoiceClipEntity clip)
    {
        var result = task.IsCompletedSuccessfully ? task.Result : VoiceClipGenerationResult.BackendFailed;
        _genResultText = VoiceClipGenerationText.Single(result, clip.Character?.Name ?? _pageRow?.Name ?? "");
        var hasAudio = _voiceClipManager.HasLocalAudio(clip);
        _pageFacts[clip.Id] = new ClipFacts(hasAudio, hasAudio && _voiceClipManager.IsGameVoiceClip(clip));
        _pageClipsDirty = true;
        _charClipsDirty = true;
        return result;
    }

    private void OnCharacterPlaybackChanged(VoiceMessage? message)
    {
        if (message == null) _pagePlayingId = 0;
    }

    // ── Batch and delete ─────────────────────────────────────────────────────

    private void OnPageGenerateClick()
    {
        if (Batch.Running)
        {
            Batch.Stop();
            return;
        }
        if (_pageRow is not { } row || !_config.HasLiveGeneration || _voiceClipManager.IsGenerating) return;
        _genResultText = null;
        CharacterRow[] rows = [row];
        Batch.Start(ct => _voiceClipManager.MissingClips(rows, null, ct));
    }

    private void OnPageDeleteClick()
    {
        if (_pageRow is not { } row || Batch.Running || _voiceClipManager.IsGenerating) return;
        _pageDeleteFor = row;
        _pageSavedLoad ??= new CharacterLoad<IReadOnlyList<VoiceClipEntity>>(OnCharacterLoadError);
        _pageSavedLoad.Start(ct => _voiceClipManager.SavedClips(row, ct));
    }

    private void OpenPendingDeleteConfirm(CharacterRow row)
    {
        if (_pageSavedLoad == null || !_pageSavedLoad.TryTake(out var clips)) return;
        var target = _pageDeleteFor;
        _pageDeleteFor = null;
        if (target?.CharacterId != row.CharacterId || clips.Count == 0) return;
        _pageDeleteClips = clips;
        _charConfirmWindow?.Dispose();
        var question = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            Loc.S("Delete {0} saved clips of {1}?"), clips.Count, row.Name);
        _charConfirmWindow = new NativeConfirmWindow([question], Loc.S("Delete"), Loc.S("Cancel"),
            OnDeleteSavedConfirmed, OnDeleteSavedCancelled)
        {
            InternalName = CharactersConfirmId,
            Title = Loc.S("Delete saved"),
            Size = new Vector2(460, 240),
        };
        _charConfirmWindow.Open();
    }

    private void OnDeleteSavedConfirmed()
    {
        if (_pageDeleteClips is not { } clips) return;
        _pageDeleteClips = null;
        _audioPlayback.ClearQueue(TextSource.VoiceTest);
        _pagePlayingId = 0;
        Task.Run(() => DeleteSavedClips(clips));
    }

    private void OnDeleteSavedCancelled() => _pageDeleteClips = null;

    private void DeleteSavedClips(IReadOnlyList<VoiceClipEntity> clips)
    {
        try
        {
            _voiceClipManager.DeleteAllSaved(clips);
        }
        catch (Exception ex)
        {
            _log.Error(nameof(DeleteSavedClips), ex.ToString(), new EKEventId(0, TextSource.None));
        }
        finally
        {
            foreach (var clip in clips) _pageFacts[clip.Id] = default;
            _pageClipsDirty = true;
            _charClipsDirty = true;
        }
    }

    // ── Game voice (NPC Edit's resolve / plan / create, unchanged in behaviour) ─

    private void OnGameVoiceCharactersChanged() => _pageGameVoiceRequested = true;

    /// <summary>
    /// Resolves the character like a spoken line without text would be (its instance ids) and plans the button. DB and
    /// lookup calls only, off the frame thread; nothing reads game audio.
    /// </summary>
    private void StartPageGameVoiceResolve()
    {
        _pageGameVoiceRequested = false;
        if (_pageRow is not { } row) return;
        _pageGameVoiceLoad ??= new CharacterLoad<PageGameVoice>(OnCharacterLoadError);
        _pageGameVoiceLoad.Start(ct => Task.Run(() => ResolvePageGameVoice(row), ct));
    }

    private PageGameVoice ResolvePageGameVoice(CharacterRow row)
    {
        var instanceIds = _db.GetInstancesForCharacter(row.CharacterId)
            .Where(i => i.NpcBaseId > 0).Select(i => (uint)i.NpcBaseId).ToList();
        // GetResult, not await: C# forbids await in this unsafe class; this runs on a pool thread.
        var resolution = _gameVoiceLookup.ResolveAsync(new GameVoiceSpeaker(row.CharacterId, row.Name, 0, row.Language), default)
            .GetAwaiter().GetResult();
        var npcs = instanceIds.Count > 0 ? _gameVoiceLookup.SearchNpcs(row.Name, row.Language, 500) : Array.Empty<GameVoiceNpcInfo>();
        var uniqueIds = GameVoiceCharacterListView.UniqueEnglishNameIds(instanceIds, npcs);
        var plan = GameVoiceCharacterListView.PlanNpcEdit(row.Name, GameVoiceCharacterResolver.LanguageCode(row.Language), resolution,
            _gameVoiceCharacters.Current, uniqueIds, _gameVoiceLookup.LastLineContext(row.Language));
        return new PageGameVoice(row.CharacterId, resolution, plan);
    }

    private void UpdatePageGameVoice(CharacterRow row)
    {
        if (_pageGameVoiceRequested && _pageGameVoiceLoad?.Running != true) StartPageGameVoiceResolve();
        var fresh = false;
        if (_pageGameVoiceLoad != null && _pageGameVoiceLoad.TryTake(out var result) && result.CharacterId == row.CharacterId)
        {
            _pageGameVoice = result;
            fresh = true;
        }
        if (_pageGameVoiceStatus is { } status)
        {
            _pageGameVoiceStatus = null;
            SetText(_pageGameVoiceLabel, ref _pageGameVoiceTextShown, status);
        }
        else if (fresh || _pageGameVoiceTextShown == null)
        {
            SetText(_pageGameVoiceLabel, ref _pageGameVoiceTextShown,
                GameVoiceCharacterListView.ResolutionText(_pageGameVoice?.Resolution, _gameVoiceCharacters.Current));
        }
        var buttonText = GameVoiceCharacterListView.NpcEditButtonText(_pageGameVoice?.Plan);
        if (_pageGameVoiceButtonShown != buttonText && _pageGameVoiceButton != null)
        {
            _pageGameVoiceButtonShown = buttonText;
            _pageGameVoiceButton.String = buttonText;
        }
        if (_pageGameVoicePendingOpen is { } id)
        {
            _pageGameVoicePendingOpen = null;
            _openGameVoiceCharacter(id);
        }
    }

    /// <summary>The developer button: open the game-voice character, show the conflict, or create one. False when refused.</summary>
    private bool RunPageGameVoiceButton()
    {
        if (!DeveloperModeView.ShowsDevControls(_config) || ShownCharacter is not { } row
            || _pageGameVoice is not { } current || current.CharacterId != row.CharacterId) return false;
        var plan = current.Plan;
        switch (plan.Action)
        {
            case GameVoiceNpcEditAction.Open when plan.CharacterId != null:
                _openGameVoiceCharacter(plan.CharacterId);
                return true;
            case GameVoiceNpcEditAction.ShowConflict:
                _showGameVoiceCharacterSearch(row.Name);
                return true;
            case GameVoiceNpcEditAction.Create:
                CreatePageGameVoiceCharacter(plan);
                return true;
            default:
                return false;
        }
    }

    private void OnPageGameVoiceClick() => RunPageGameVoiceButton();

    /// <summary>Create + the plan's ops, one after another off the frame thread; the new character opens.</summary>
    private void CreatePageGameVoiceCharacter(GameVoiceNpcEditPlan plan)
    {
        _pageGameVoice = null;
        Task.Run(() => ApplyGameVoiceCreation(plan));
    }

    private void ApplyGameVoiceCreation(GameVoiceNpcEditPlan plan)
    {
        try
        {
            var (id, error) = GameVoiceCharacterCreation.Apply(_gameVoiceCharacters, plan);
            if (error != GameVoiceCharacterOpError.None) _pageGameVoiceStatus = GameVoiceCharacterListView.OpErrorText(error);
            if (id != null) _pageGameVoicePendingOpen = id;
        }
        catch (Exception ex)
        {
            _log.Error(nameof(ApplyGameVoiceCreation), ex.ToString(), new EKEventId(0, TextSource.None));
            _pageGameVoiceStatus = Loc.S("Failed - details in the Dalamud log (/xllog).");
        }
        finally
        {
            _pageGameVoiceRequested = true;
        }
    }
}
