using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Windows.E2eUi;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;
using KamiToolKit.UI.Nodes.Layout;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The Voices top tab, level 1: search (name or note), the "Voice sources" button, the static header and the recycled
/// voice list. Enabled and volume are edited in the row and stored through <see cref="Services.IVoiceEditService"/>
/// (volume after the window's trailing debounce); "Configure" opens the voice page
/// (<c>NativeConfigWindow.VoicePage.cs</c>), the button the voice sources page (<c>NativeConfigWindow.VoiceSources.cs</c>),
/// both in the same window. The tab keeps its level while the window stays open.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private enum VoicesLevel { List, Voice, Sources }

    private TextInputNode? _vsUnifiedSearch;
    private TextButtonNode? _vsSourcesButton;
    private string _vsUnifiedFilter = "";
    private string _vsBuiltFilter = "";

    private HorizontalListNode? _vsVoiceHeader;
    private HorizontalLineNode? _vsVoiceHeaderSep;
    private ListNode<EchokrautVoice, VoiceListRowNode>? _vsVoiceList;
    private RecycledListScrollView<EchokrautVoice, VoiceListRowNode>? _vsVoiceListView;

    private bool _vsVoicesNeedRebuild;
    private bool _vsVoicesBuilt;
    private VoicesLevel _voicesLevel;
    private bool _vsSectionShown;
    private int? _vsRestoreRow;
    private string? _vsPendingOpenKey;
    private bool _vsSourcesRequested;
    // Set by IVoiceEditService.VoiceChanged on any thread; the frame update refreshes list and page.
    private volatile bool _voicesEdited;
    private int? _vsRevision;

    // Volume (list row and voice page) and note wait for the end of the drag / typing; flushed before every change
    // of the shown voice.
    private readonly KeyedDebounce<string, float> _voiceVolumeDebounce;
    private readonly KeyedDebounce<string, string> _voiceNoteDebounce;
    private (string Key, int Percent)? _voicePendingVolume;

    // Scroll panels reserve 16 px for the scrollbar.
    private const float ScrollbarWidth = 16f;

    private void SetupVoiceSelection()
    {
        var w = _contentWidth;
        var x = _topContentPos.X;
        var y = _topContentPos.Y;

        var measure = new TextButtonNode { Size = new Vector2(80, 24), String = Loc.S("Configure") };
        VoiceListRowNode.ConfigureWidth = Math.Max(80f, measure.LabelNode.GetTextDrawSize(Loc.S("Configure")).X + 36);
        measure.Dispose();

        _vsSourcesButton = Button(Loc.S("Voice sources"), 140, OnVoiceSourcesClick);
        _vsSourcesButton.Position = new Vector2(x + w - _vsSourcesButton.Width, y + 2);
        _vsUnifiedSearch = Input(Loc.S("Search..."), w - _vsSourcesButton.Width - 8, 80, _vsUnifiedFilter, OnVoiceSearchInput);
        _vsUnifiedSearch.Position = new Vector2(x, y);

        var headerY = y + 30;
        var listY = headerY + 20 + 4 + 2;
        var listH = _topContentPos.Y + _topContentSize.Y - listY;

        // ListNode rows are Width - 16 wide (scrollbar 8 + gap 8); the header columns match them.
        var rowW = w - 16;
        _vsVoiceHeader = new HorizontalListNode { Size = new Vector2(rowW, 20), ItemSpacing = VoiceListRowNode.Gap, Position = new Vector2(x, headerY) };
        _vsVoiceHeader.AddNode(HeaderLabel(Loc.S("En"), VoiceListRowNode.EnabledWidth));
        _vsVoiceHeader.AddNode(HeaderLabel(Loc.S("Voice Name"), VoiceListRowNode.NameWidth));
        _vsVoiceHeader.AddNode(HeaderLabel(Loc.S("Note"), VoiceListRowNode.NoteWidth));
        _vsVoiceHeader.AddNode(HeaderLabel(Loc.S("Volume"), VoiceListRowNode.VolumeWidth(rowW)));
        _vsVoiceHeader.AddNode(HeaderLabel("", VoiceListRowNode.ConfigureWidth));

        _vsVoiceHeaderSep = Separator(w);
        _vsVoiceHeaderSep.Position = new Vector2(x, headerY + 20);

        // Everything before Size: setting Size creates the rows, which take EnableSelection and
        // NodeReferenceData at creation.
        _vsVoiceList = new ListNode<EchokrautVoice, VoiceListRowNode>
        {
            EnableSelection = false,
            AutoResetScroll = false,
            ItemSpacing = 0,
            NodeReferenceData = VoiceRowContext(),
            PlaceholderStringTextId = 0,
            PlaceholderString = Loc.S("No voices configured."),
            Size = new Vector2(w, listH),
            Position = new Vector2(x, listY),
        };
        _vsVoiceListView ??= new RecycledListScrollView<EchokrautVoice, VoiceListRowNode>(() => _vsVoiceList);
    }

    private VoiceListRowContext VoiceRowContext() => new(
        NarratorKey(_npcData.GetEchokrautVoices()),
        Loc.S("Narrator"),
        OnVoiceRowEnabled,
        OnVoiceRowVolume,
        PendingVolumePercent,
        OnVoiceRowConfigure);

    private string NarratorKey(IList<EchokrautVoice> voices)
        => NarratorVoicePolicy.Resolve(voices, _config.NarratorVoice)?.BackendVoice ?? "";

    private IEnumerable<NodeBase> VoiceListNodes()
    {
        NodeBase?[] nodes = [_vsUnifiedSearch, _vsSourcesButton, _vsVoiceHeader, _vsVoiceHeaderSep];
        return nodes.OfType<NodeBase>();
    }

    private void AddVoiceSelectionNodes()
    {
        foreach (var node in VoiceListNodes()) AddNode(node);
        AddNode(_vsVoiceList!);
    }

    /// <summary>OnSetup builds new nodes: the tab starts on the list with the search empty, every mirror forgotten.</summary>
    private void ResetVoicesState()
    {
        _vsVoicesBuilt = false;
        _vsUnifiedFilter = "";
        _vsBuiltFilter = "";
        _voicesLevel = VoicesLevel.List;
        _vsSectionShown = false;
        _vsRestoreRow = null;
        _vsPendingOpenKey = null;
        _vsSourcesRequested = false;
        _vsRevision = null;
        ResetVoicePageState();
        ResetVoiceSourcesState();
    }

    // ── Visibility and levels ────────────────────────────────────────────────

    private void ShowVoiceSelectionSection(bool visible)
    {
        if (_vsSectionShown == visible) return;
        _vsSectionShown = visible;
        if (!visible) FlushVoiceEdits();
        ApplyVoicesLevelVisibility();
    }

    /// <summary>Shows the nodes of the current level only; the recycled list goes through SetRecycledListVisible.</summary>
    private void ApplyVoicesLevelVisibility()
    {
        var list = _vsSectionShown && _voicesLevel == VoicesLevel.List;
        foreach (var node in VoiceListNodes()) SetVisible(node, list);
        SetRecycledListVisible(_vsVoiceList, list);
        ApplyVoicePageVisibility(_vsSectionShown && _voicesLevel == VoicesLevel.Voice);
        ApplyVoiceSourcesVisibility(VoiceSourcesShown);
        _collisionListStale = true;
        if (list && !_vsVoicesBuilt) _vsVoicesNeedRebuild = true;
    }

    private bool VoiceSourcesShown => _vsSectionShown && _voicesLevel == VoicesLevel.Sources;

    /// <summary>Back to the list (Back, voice gone, tab gone); pending edits are stored and an own sample stops first.</summary>
    private void ShowVoicesList()
    {
        FlushVoiceEdits();
        _vpgSample?.StopIfOwn();
        if (_voicesLevel == VoicesLevel.List) return;
        _voicesLevel = VoicesLevel.List;
        ApplyVoicesLevelVisibility();
        _vsVoicesNeedRebuild = true;
    }

    private void OpenVoiceSources()
    {
        FlushVoiceEdits();
        _vpgSample?.StopIfOwn();
        if (_voicesLevel == VoicesLevel.Sources) return;
        if (_voicesLevel == VoicesLevel.List) _vsRestoreRow = _vsVoiceListView?.FirstVisible;
        _voicesLevel = VoicesLevel.Sources;
        ApplyVoicesLevelVisibility();
        _vpPanel?.RecalculateLayout();
        _gvPanel?.RecalculateLayout();
    }

    /// <summary>The Voices tab vanished (no live generation): the next time it shows, it starts on the list.</summary>
    private void ResetVoicesLevel()
    {
        if (_voicesLevel != VoicesLevel.List) ShowVoicesList();
    }

    // ── Input handlers (store only where ATK nodes would change) ────────────

    private void OnVoiceSearchInput(string text)
    {
        _vsUnifiedFilter = text;
        _vsVoicesNeedRebuild = true;
        // Typing happens on the list; the E2E search control may type while another level is shown.
        if (_activeTopTab != DeveloperModeView.VoicesTab) SelectTop(DeveloperModeView.VoicesTab);
        if (_voicesLevel != VoicesLevel.List) ShowVoicesList();
    }

    private void OnVoiceSourcesClick() => _vsSourcesRequested = true;

    private void OnVoiceRowConfigure(string key) => _vsPendingOpenKey = key;

    private void OnVoiceRowEnabled(string key, bool enabled) => _voiceEdit.SetEnabled(key, enabled);

    private void OnVoiceRowVolume(string key, int percent) => SetPendingVolume(key, percent);

    private void SetPendingVolume(string key, int percent)
    {
        _voicePendingVolume = (key, percent);
        if (_voiceVolumeDebounce.Set(key, VoiceListView.FromSlider(percent)) is { } other)
            _voiceEdit.SetVolume(other.Key, other.Value);
    }

    private int? PendingVolumePercent(string key)
        => _voicePendingVolume is { } pending && _voiceVolumeDebounce.IsPendingFor(key)
           && string.Equals(pending.Key, key, StringComparison.OrdinalIgnoreCase)
            ? pending.Percent
            : null;

    private void OnVoiceEdited(string key) => _voicesEdited = true;

    private void WriteDueVoiceEdits()
    {
        if (_voiceVolumeDebounce.Due() is { } volume) _voiceEdit.SetVolume(volume.Key, volume.Value);
        if (_voiceNoteDebounce.Due() is { } note) _voiceEdit.SetNote(note.Key, note.Value);
    }

    /// <summary>Stores a pending volume or note for the voice it was edited on (before the shown voice changes).</summary>
    private void FlushVoiceEdits()
    {
        if (_voiceVolumeDebounce.Flush() is { } volume) _voiceEdit.SetVolume(volume.Key, volume.Value);
        if (_voiceNoteDebounce.Flush() is { } note) _voiceEdit.SetNote(note.Key, note.Value);
    }

    // ── Per frame ────────────────────────────────────────────────────────────

    private void UpdateVoiceSelection(bool liveGen)
    {
        WriteDueVoiceEdits();
        var revision = _npcData.VoicesRevision;
        if (_voicesEdited || _vsRevision != revision)
        {
            _voicesEdited = false;
            _vsRevision = revision;
            if (_vsVoicesBuilt) _vsVoicesNeedRebuild = true;
            MarkVoicePageStale();
        }
        if (_activeTopTab != DeveloperModeView.VoicesTab) return;

        if (_vsSourcesRequested)
        {
            _vsSourcesRequested = false;
            OpenVoiceSources();
        }
        if (_vsPendingOpenKey is { } key)
        {
            _vsPendingOpenKey = null;
            if (_voicesLevel == VoicesLevel.List) OpenVoicePage(key, ShownVoiceKeys());
        }

        UpdateVoiceSources();
        switch (_voicesLevel)
        {
            case VoicesLevel.List:
                BuildVoicesIfPending();
                RecycledListHover.Update(_vsVoiceList);
                break;
            case VoicesLevel.Voice:
                UpdateVoicePage(liveGen);
                break;
        }
    }

    /// <summary>The keys of the list as it is shown now (the voice page's previous/next snapshot).</summary>
    private List<string> ShownVoiceKeys()
        => (_vsVoicesBuilt && _vsVoiceList != null
                ? _vsVoiceList.Options
                : VoiceListView.Filter(_npcData.GetEchokrautVoices(), _vsUnifiedFilter))
            .Select(v => v.BackendVoice).ToList();

    private void BuildVoicesIfPending()
    {
        if (!_vsVoicesNeedRebuild) return;
        _vsVoicesNeedRebuild = false;
        _vsVoicesBuilt = true;
        StartVoicesBuild();
    }

    /// <summary>One Options set and one scroll through the scrollbar path; a new search goes to the top, else the row is kept.</summary>
    private void StartVoicesBuild()
    {
        var list = _vsVoiceList;
        var view = _vsVoiceListView;
        if (list == null || view == null) return;

        var searchChanged = !string.Equals(_vsUnifiedFilter, _vsBuiltFilter, StringComparison.Ordinal);
        _vsBuiltFilter = _vsUnifiedFilter;

        list.NodeReferenceData = VoiceRowContext();
        list.PlaceholderString = Loc.S("No voices configured.");
        // Read before Options: after a shrink no row is visible any more and this would be -1.
        var first = _vsRestoreRow ?? view.FirstVisible;
        _vsRestoreRow = null;
        list.Options = VoiceListView.Filter(_npcData.GetEchokrautVoices(), _vsUnifiedFilter);
        // The Options setter does not refresh collision; ScrollTo runs the list's own scroll handler, which does.
        view.ScrollTo(searchChanged || first < 0 ? 0 : first);
    }
}
