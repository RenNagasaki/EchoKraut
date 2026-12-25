using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echokraut.Enums;
using Echotools.Logging.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echotools.Logging.Services;
using Echotools.UI;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;
using KamiToolKit.UI.Nodes.Layout;
using EKConfig = Echokraut.DataClasses.Configuration;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The main window "Echokraut" with the top tabs of <see cref="DeveloperModeView.MainTabs"/> (Home, Characters,
/// Voices, Engine, Settings, Developer). Home is the landing page (<c>NativeConfigWindow.Home.cs</c>), Settings an
/// overview with one page per section (<c>NativeConfigWindow.Settings.cs</c>); Engine is the Backend panel (engine
/// and mode switcher), Developer the log viewer. Openers name a tab through <see cref="OpenAt"/>.
/// </summary>
public sealed unsafe partial class NativeConfigWindow : NativeAddon
{
    private readonly EKConfig _config;
    private readonly IAudioPlaybackService _audioPlayback;
    private readonly IBackendService _backend;
    private readonly IGoogleDriveSyncService _googleDrive;
    private readonly IAlltalkInstanceService _alltalkInstance;
    private readonly IEchokrauTtsInstanceService _echokrauTtsInstance;
    private readonly ITtsVoiceSyncService _voiceSync;
    private readonly IAudioFileService _audioFiles;
    private readonly IJsonDataService _jsonData;
    private readonly IClientState _clientState;
    private readonly ILogService _log;
    private readonly INpcDataService _npcData;
    private readonly IVolumeService _volumeService;
    private readonly IGameObjectService _gameObjects;
    private readonly IVoiceTestService _voiceTest;

    // ── Top-level tab infrastructure ─────────────────────────────────────────
    // Panel index (DeveloperModeView): 5=Home, 6=Characters, 1=Voices, 4=Engine (Backend panel), 0=Settings,
    // 3=Developer (logs). The pronunciation list is a Settings drill-down page, not a tab.
    private ScrollingListNode? _backendPanel;

    // Top-level tab bar (Home / Characters / Voices / Engine / Settings / Developer). Promoted to a field because
    // None-mode (no live generation) hides the Voices tab and developer mode the Developer tab at runtime — we need
    // to Clear() + re-add tabs in correct order on those transitions, which can only happen if the tab bar
    // reference survives OnSetup.
    private TabBarNode? _topTabBar;
    // One snapshot of everything the top tabs depend on, so a flip of either rebuilds them once.
    private (bool LiveGen, bool Dev)? _topTabsSnapshot;

    // Positions cached from OnSetup for partial-class builders
    private Vector2 _topContentPos;
    private Vector2 _topContentSize;
    private Vector2 _innerContentPos;
    private Vector2 _innerContentSize;
    private float _contentWidth;

    // Visibility tracking for top-level sections
    private int _activeTopTab = DeveloperModeView.DefaultTab;
    // The tab the next OnSetup starts on (OpenAt on a closed window), so radio and panel agree from the first frame.
    private int? _pendingTopTab;

    /// <summary>The shown top tab (<see cref="DeveloperModeView"/> panel index).</summary>
    internal int ActiveTopTab => _activeTopTab;

    // ── Nodes that need per-frame enabled/disabled sync ───────────────────────

    // Reset Data — the wipe and the bulk clear run off the frame thread; OnUpdate finishes them.
    private volatile bool _wipeRunning;
    private volatile bool _wipeCompleted;
    private int _wipeDeletedCount;
    private TextButtonNode? _wipeAllButton;

    // One guard for the bulk clear (it deletes characters through the shared DbContext).
    private volatile bool _clearRunning;
    private volatile bool _clearCompleted;
    private int _clearedCount;
    private TextButtonNode? _clearButtonInProgress;
    private string _clearButtonLabel = "";

    private SliderNode? _globalVolumeSlider;
    private CheckboxNode? _hideUiCheck;
    private CheckboxNode? _showExtraOptionsCheck;
    private CheckboxNode? _removePunctuationCheck;

    // Player choices + retainer dialogue: live-only (no audio-file fallback), so they dim in None mode.
    private CheckboxNode? _voicePlayerCutsceneCheck;
    private CheckboxNode? _voicePlayerChoicesCheck;
    private CheckboxNode? _voiceRetainersCheck;
    private CheckboxNode? _voiceBattleQueuedCheck;

    // Chat TTS is pure live generation per incoming chat line: the master toggle dims in None mode.
    private CheckboxNode? _voiceChatCheck;

    private CheckboxNode? _voiceDialogueIn3DCheck;
    private CheckboxNode? _voiceChatIn3DCheck;

    private CheckboxNode? _voiceBubblesInCityCheck;
    private CheckboxNode? _voiceSourceCamCheck;

    // Auto-alias generation is live-only (each save triggers a backend call), so it dims in None mode.
    private CheckboxNode?  _autoAliasCheck;
    private TextInputNode? _localPathInput;
    private CheckboxNode?  _gdUploadCheck;
    private CheckboxNode?  _gdDownloadCheck;
    private CheckboxNode?  _gdDownloadPeriodicCheck;
    private TextInputNode? _gdShareLinkInput;
    private TextButtonNode? _gdDownloadNowButton;

    // Engine selector: deferred dropdown selection (same crash-safe pattern as DialogTalkController).
    // Shown only while it has a choice (EngineChoiceView); otherwise the plain engine line replaces it.
    private StringDropDownNode? _backendDropDown;
    private TTSBackends? _backendOptionsFor;
    private string? _pendingBackendSelection;
    private TextNode? _engineLine;
    private bool? _prevSelectorShown;
    private NativeConfirmWindow? _engineSwitchConfirm;

    // Set from the (background) connection-test continuation, processed on the main thread in
    // OnUpdate: after a successful reconnect we must remap voices + refresh selectables so mapped
    // NPCs pick up a non-stale selectable list (see TestConnection).
    private volatile bool _pendingRemapAfterConnect;
    private sealed record PendingRemoteTest(int Generation, bool IsEk, string Text);
    private PendingRemoteTest? _pendingRemoteTest;
    private int _setupGeneration;

    private TextButtonNode? _modeLocalBtn;
    private TextButtonNode? _modeRemoteBtn;
    private TextButtonNode? _modeNoneBtn;
    private HorizontalListNode? _modeSwitcherRow;
    private NativeAlltalkBuilder.LocalInstanceNodes? _atLocalNodes;
    private NativeAlltalkBuilder.RemoteInstanceNodes? _atRemoteNodes;
    private NodeBase[]? _atLocalContent;
    private NodeBase[]? _atRemoteContent;
    // EchokrauTTS engine blocks (shown when BackendSelection == EchokrauTTS).
    private NativeEchokrauTtsBuilder.LocalInstanceNodes? _ekLocalNodes;
    private NativeEchokrauTtsBuilder.RemoteInstanceNodes? _ekRemoteNodes;
    private NodeBase[]? _ekLocalContent;
    private NodeBase[]? _ekRemoteContent;
    private bool _prevShowEkLocal, _prevShowEkRemote;
    // Layout key of the shown EK local block (null = hidden); see UpdateEchokrauTtsSections.
    private string? _prevEkLocalLayoutKey;
    private string? _prevAtLocalRowsKey;
    // One header per block kind, shared by both engines; the local one carries the engine state on its right.
    private HorizontalListNode? _localHeaderRow;
    private TextNode? _localHeaderStatus;
    private TextNode? _remoteHeader;
    private (string Text, EngineStatusColor Color)? _localHeaderShown;
    private long _localHeaderDue;
    // Streaming (Settings > Dialogue) and Reload voices (Settings > Reset Data) used to live in the
    // Backend tab's "Service options" section; both dim in None mode and during a batch.
    private CheckboxNode? _atStreamingCheck;
    private TextButtonNode? _atReloadVoicesButton;
    // Audio Files Only: one line under the mode switcher that points to Settings > Storage and sharing.
    private TextNode? _noneModeHint;
    private bool? _prevShowNoneHint;
    private TextNode? _localUnsupportedHint;
    private bool _localUnsupportedHintFitted;
    private readonly IHostPlatformService _hostPlatform;

    // Track previous backend visibility state to recalculate layout only on change
    private bool _prevShowLocal;
    private bool _prevShowRemote;

    private readonly IDatabaseService _db;
    private readonly IBatchModeService _batchMode;
    private readonly IGameVoiceReferenceService _gameVoice;
    private readonly IVoiceClipManagerService _voiceClipManager;
    private readonly IVoicePackService _voicePack;
    private readonly IAudioPackageService _audioPackage;
    // True while a developer operation runs; the developer-mode checkbox refuses then.
    private readonly Func<bool> _devOperationRunning;

    // Opens the shared full-text popup (NativeTextViewWindow); framework thread only.
    private readonly Action<string, string> _showFullText;
    // Opens the game-voice characters window (button next to the game-voice toggle).
    private readonly Action _openGameVoiceCharacters;
    // Opens the engine storage window (button next to Start/Stop of the EchokrauTTS local section).
    private readonly Action _openEngineStorage;
    // Developer tab button; the window manager applies the live-generation and developer-mode guards.
    private readonly Action _toggleGameDataTools;
    // Home footer "What's new": the changelog window without the seen bookkeeping.
    private readonly Action _showWhatsNew;
    private readonly ICharacterEditService _characterEdit;
    private readonly IVoiceEditService _voiceEdit;
    private readonly IGameVoiceCharacterService _gameVoiceCharacters;
    private readonly IGameVoiceCharacterLookup _gameVoiceLookup;
    // The game-voice line's developer button: the window manager owns the game-voice character windows.
    private readonly Action<string> _openGameVoiceCharacter;
    private readonly Action<string> _showGameVoiceCharacterSearch;
    // The window manager's OpenCharacter (route + this window's OpenCharacterAt): Home "Edit this character".
    private readonly Action<CharacterTarget, MainWindowOpener> _openCharacter;
    // The window manager's OpenCharacterFor: the Talk toolbar path, run by the E2E toolbar action.
    private readonly Action<VoiceMessage?> _openCharacterFor;
    private readonly TimeProvider _time;
    private readonly DropDownRegistry _dropDowns;

    private bool _collisionListStale;

    public NativeConfigWindow(
        EKConfig config,
        IAudioPlaybackService audioPlayback,
        IBackendService backend,
        IGoogleDriveSyncService googleDrive,
        IAlltalkInstanceService alltalkInstance,
        IEchokrauTtsInstanceService echokrauTtsInstance,
        ITtsVoiceSyncService voiceSync,
        IAudioFileService audioFiles,
        IJsonDataService jsonData,
        IClientState clientState,
        ILogService log,
        INpcDataService npcData,
        IVolumeService volumeService,
        IGameObjectService gameObjects,
        IVoiceTestService voiceTest,
        IDatabaseService db,
        IBatchModeService batchMode,
        IGameVoiceReferenceService gameVoice,
        IVoiceClipManagerService voiceClipManager,
        Action<string, string> showFullText,
        Action openGameVoiceCharacters,
        Action openEngineStorage,
        IVoicePackService voicePack,
        IAudioPackageService audioPackage,
        Func<bool> devOperationRunning,
        Action toggleGameDataTools,
        Action showWhatsNew,
        ICharacterEditService characterEdit,
        IVoiceEditService voiceEdit,
        IGameVoiceCharacterService gameVoiceCharacters,
        IGameVoiceCharacterLookup gameVoiceLookup,
        Action<string> openGameVoiceCharacter,
        Action<string> showGameVoiceCharacterSearch,
        Action<CharacterTarget, MainWindowOpener> openCharacter,
        Action<VoiceMessage?> openCharacterFor,
        DropDownRegistry dropDowns,
        IHostPlatformService hostPlatform,
        TimeProvider? time = null)
    {
        _hostPlatform = hostPlatform ?? throw new ArgumentNullException(nameof(hostPlatform));
        _config = config;
        _audioPlayback = audioPlayback;
        _backend = backend;
        _googleDrive = googleDrive;
        _alltalkInstance = alltalkInstance;
        _echokrauTtsInstance = echokrauTtsInstance;
        _voiceSync = voiceSync;
        _audioFiles = audioFiles;
        _jsonData = jsonData;
        _clientState = clientState;
        _log = log;
        _npcData = npcData;
        _volumeService = volumeService;
        _gameObjects = gameObjects;
        _voiceTest = voiceTest;
        _db = db;
        _batchMode = batchMode;
        _gameVoice = gameVoice;
        _voiceClipManager = voiceClipManager;
        _showFullText = showFullText;
        _openGameVoiceCharacters = openGameVoiceCharacters;
        _openEngineStorage = openEngineStorage;
        _voicePack = voicePack;
        _audioPackage = audioPackage;
        _devOperationRunning = devOperationRunning;
        _toggleGameDataTools = toggleGameDataTools;
        _showWhatsNew = showWhatsNew;
        _characterEdit = characterEdit;
        _voiceEdit = voiceEdit;
        _gameVoiceCharacters = gameVoiceCharacters;
        _gameVoiceLookup = gameVoiceLookup;
        _openGameVoiceCharacter = openGameVoiceCharacter;
        _showGameVoiceCharacterSearch = showGameVoiceCharacterSearch;
        _openCharacter = openCharacter;
        _openCharacterFor = openCharacterFor;
        _dropDowns = dropDowns;
        _time = time ?? TimeProvider.System;
        _volumeDebounce = new KeyedDebounce<CharacterRow, float>(DebounceView.VolumeDelay, _time, CharacterListView.ByCharacterId);
        _voiceVolumeDebounce = new KeyedDebounce<string, float>(DebounceView.VolumeDelay, _time, StringComparer.OrdinalIgnoreCase);
        _voiceNoteDebounce = new KeyedDebounce<string, string>(DebounceView.SearchDelay, _time, StringComparer.OrdinalIgnoreCase);

        _backend.VoicesMapped += OnVoicesMapped;
        _audioPlayback.CurrentMessageChanged += OnCurrentMessageChanged;
        _log.LogUpdated += OnLogUpdated;
        _voicePack.ProgressChanged += OnVoicePackProgress;
        _audioPackage.ProgressChanged += OnPackageProgress;
        _voiceClipManager.VoiceClipUpdated += OnCharacterClipsChanged;
        _db.VoiceClipLogged += OnCharacterClipsChanged;
        _audioPlayback.CurrentMessageChanged += OnCharacterPlaybackChanged;
        _gameVoiceCharacters.Changed += OnGameVoiceCharactersChanged;
        _voiceEdit.VoiceChanged += OnVoiceEdited;
    }

    public override void Dispose()
    {
        _backend.VoicesMapped -= OnVoicesMapped;
        _audioPlayback.CurrentMessageChanged -= OnCurrentMessageChanged;
        _log.LogUpdated -= OnLogUpdated;
        _voicePack.ProgressChanged -= OnVoicePackProgress;
        _audioPackage.ProgressChanged -= OnPackageProgress;
        _voiceClipManager.VoiceClipUpdated -= OnCharacterClipsChanged;
        _db.VoiceClipLogged -= OnCharacterClipsChanged;
        _audioPlayback.CurrentMessageChanged -= OnCharacterPlaybackChanged;
        _gameVoiceCharacters.Changed -= OnGameVoiceCharactersChanged;
        _voiceEdit.VoiceChanged -= OnVoiceEdited;
        DisposeSampleButtons();
        DisposeCharacters();
        DisposeGameVoice();
        DisposeLongLineCache();
        DisposeVoicePack();
        DisposeAudioPackage();
        DisposeEngineSwitchConfirm();
        base.Dispose();
    }

    private void OnVoicesMapped()
    {
        _vsVoicesNeedRebuild = true;
    }

    /// <summary>Releases both "Play voice sample" controllers (their nodes belong to the window and go with it).</summary>
    private void DisposeSampleButtons()
    {
        _vpgSample?.Dispose();
        _vpgSample = null;
        _charSample?.Dispose();
        _charSample = null;
    }

    // ── Recycled lists (Voices tab, pronunciation page, Developer tab) ────────

    /// <summary>
    /// Forgets which lists were built: <c>OnSetup</c> creates them anew on every open, while the "build only on first
    /// view" flags live on the window object and would otherwise leave the reopened lists empty.
    /// </summary>
    private void ResetListBuildState()
    {
        ResetVoicesState();
        ResetPhoneticsListState();
        ResetLogsListState();
        ResetCharactersState();
    }

    partial void ResetPhoneticsListState();
    partial void ResetLogsListState();

    partial void AddPhoneticsSweep(E2eUi.E2eSweepSteps steps);
    partial void AddLogsSweep(E2eUi.E2eSweepSteps steps, int index);

    /// <summary>
    /// Re-reads the addon's collision nodes after a visibility change or a tab rebuild. A rebuilt tab bar disposes its
    /// buttons; until this runs the game's input handling still points at them and crashes on the next focus change.
    /// </summary>
    private void RefreshCollisionList(AtkUnitBase* addon)
    {
        if (!_collisionListStale) return;
        _collisionListStale = false;
        addon->UpdateCollisionNodeList(false);
    }

    /// <summary>
    /// Shows or hides a recycled list. <c>ListNode</c>'s root keeps <c>HasCollision</c> (mouse wheel) while hidden and
    /// then swallows the clicks of every tab below it, so the flag follows the visibility; <c>OnUpdate</c> refreshes
    /// the addon's collision list once afterwards.
    /// </summary>
    private void SetRecycledListVisible(NodeBase? list, bool visible)
    {
        if (list == null || list.IsVisible == visible) return;
        list.IsVisible = visible;
        if (visible) list.AddNodeFlags(NodeFlags.HasCollision);
        else list.RemoveNodeFlags(NodeFlags.HasCollision);
        _collisionListStale = true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Setup
    // ─────────────────────────────────────────────────────────────────────────

    protected override void OnSetup(AtkUnitBase* addon, Span<AtkValue> atkValueSpan)
    {
        _dropDowns.Forget(this);
        DisposeSampleButtons();
        // The window object outlives a close, its nodes do not: every list below is new and empty again.
        ResetListBuildState();
        var pos  = ContentStartPosition;
        var size = ContentSize;
        const float tabH = 32f;
        _activeTopTab = _pendingTopTab ?? DeveloperModeView.DefaultTab;
        _pendingTopTab = null;

        // ── Top-level tab bar ────────────────────────────────────────────────
        _topTabBar = new TabBarNode { Size = new Vector2(size.X, tabH), Position = pos };

        // Content area below the top tab bar, down to the window's bottom edge.
        _topContentPos  = pos  + new Vector2(0, tabH + 2);
        _topContentSize = size - new Vector2(0, tabH + 2);

        // Inner content area below the Developer tab's tool row and log source tabs.
        _innerContentPos  = _topContentPos  + new Vector2(0, DeveloperToolRowHeight + tabH + 2);
        _innerContentSize = _topContentSize - new Vector2(0, DeveloperToolRowHeight + tabH + 2);
        _contentWidth = size.X;

        // ── Home, Characters, Settings overview + section pages, Backend ─────
        BuildHome();
        BuildCharacters();
        BuildSettings();
        _setupGeneration++;
        _pendingRemoteTest = null;
        _backendPanel = BuildBackendPanel(_topContentPos, _topContentSize);
        // OnSetup re-runs on every (re)open with a fresh backend panel whose nodes are all visible, but
        // the per-frame visibility recalc is transition-gated on these instance fields, which survive
        // close/reopen. Reset them so the first post-open OnUpdate sees a transition and compacts the
        // layout; otherwise the active block stays pushed below the viewport by the hidden ones above it.
        _prevShowLocal = _prevShowRemote = _prevShowEkLocal = _prevShowEkRemote = false;
        _prevShowNoneHint = null;
        _localUnsupportedHintFitted = false;
        _prevSelectorShown = null;
        _prevEkLocalLayoutKey = null;
        _prevAtLocalRowsKey = null;
        _localHeaderShown = null;
        _localHeaderDue = 0;
        // The new nodes are all visible: the first OnUpdate applies the developer-mode visibility.
        _devControlsSnapshot = null;

        // ── Voices tab: list, voice page, voice sources page ─────────────────
        SetupVoiceSelection();
        SetupVoicePage();
        SetupVoiceSources();
        ApplyVoicesLevelVisibility();

        // ── Pronunciation page (Settings > Text) ─────────────────────────────
        SetupPhonetics();

        // ── Developer tab: tool row + logs ───────────────────────────────────
        SetupDeveloperTools();
        SetupLogs();

        // ── Top-level tabs ───────────────────────────────────────────────────
        // Initial population reflects the current InstanceType; OnUpdate re-runs this
        // whenever HasLiveGeneration flips so tabs follow mode changes live.
        _topTabsSnapshot = (_config.HasLiveGeneration, DeveloperModeView.ShowsDevControls(_config));
        BuildTopTabs(_topTabsSnapshot.Value.LiveGen, _topTabsSnapshot.Value.Dev);

        // ── Add all nodes to addon ───────────────────────────────────────────
        AddNode(_topTabBar);

        // Home, Characters, Settings + Backend nodes
        AddHomeNodes();
        AddCharactersNodes();
        AddSettingsNodes();
        AddNode(_backendPanel);

        // Voices tab nodes
        AddVoiceSelectionNodes();
        AddVoicePageNodes();
        AddVoiceSourcesNodes();

        // Pronunciation page nodes
        AddPhoneticsNodes();

        // Developer tab nodes
        AddDeveloperToolNodes();
        AddLogsNodes();
    }

    /// <summary>Closing the window stores the edits still waiting in a debounce and stops an own voice sample.</summary>
    protected override void OnHide(AtkUnitBase* addon)
    {
        FlushPageVolume();
        FlushVoiceEdits();
        _vpgSample?.StopIfOwn();
        _charSample?.StopIfOwn();
    }

    /// <summary>
    /// Opens the window at <paramref name="tab"/> (the next <c>OnSetup</c> starts there, and every open starts the
    /// Settings tab on its overview), or selects the tab when it is already open. Never closes: the command rule is
    /// the window manager's (<see cref="MainWindowRoute"/>). Framework thread.
    /// </summary>
    internal void OpenAt(int tab, bool resetSettingsPage)
    {
        if (!IsOpen)
        {
            _pendingTopTab = tab;
            Open();
            return;
        }
        if (resetSettingsPage) _settingsPage = null;
        SelectTop(tab);
    }

    /// <summary>
    /// (Re)populates the top-level tab bar from <see cref="DeveloperModeView.MainTabs"/>: Voices needs live generation,
    /// Developer needs developer mode. Order is preserved by Clear()+AddTab (AddTab always appends).
    /// </summary>
    private void BuildTopTabs(bool liveGen, bool dev)
    {
        if (_topTabBar == null) return;
        _topTabBar.Clear();
        _collisionListStale = true;

        foreach (var (index, labelKey) in DeveloperModeView.MainTabs(liveGen, dev))
        {
            var panel = index;
            _topTabBar.AddTab(Loc.S(labelKey), () => ShowTopPanel(panel));
        }

        SelectTop(_activeTopTab, liveGen, dev);
    }

    private void SelectTop(int index) =>
        SelectTop(index, _config.HasLiveGeneration, DeveloperModeView.ShowsDevControls(_config));

    /// <summary>
    /// Selects a top tab: radio visual + panel. A tab that is not there (a vanished active tab) falls back to
    /// <see cref="DeveloperModeView.DefaultTab"/>. <c>SelectTab</c> only updates the radio and does not fire OnClick,
    /// so the panel visibility goes through <see cref="ShowTopPanel"/>.
    /// </summary>
    private void SelectTop(int index, bool liveGen, bool dev)
    {
        var tabs = DeveloperModeView.MainTabs(liveGen, dev);
        var target = tabs.FirstOrDefault(t => t.Index == index);
        if (target.LabelKey == null) target = tabs.First(t => t.Index == DeveloperModeView.DefaultTab);
        _topTabBar?.SelectTab(Loc.S(target.LabelKey));
        ShowTopPanel(target.Index);
    }

    private void ShowTopPanel(int index)
    {
        if (index != _activeTopTab)
        {
            _dropDowns.CollapseOpen(this);
            StopSampleOfTab(_activeTopTab);
        }
        _activeTopTab = index;

        SetVisible(_settingsOverview, false);
        SetVisible(_settingsPageHeader, false);
        foreach (var page in _settingsPages.Values)
            SetVisible(page, false);
        ShowPhoneticsSection(false);
        SetVisible(_backendPanel, index == DeveloperModeView.BackendTab);
        _collisionListStale = true;
        if (index == DeveloperModeView.SettingsTab)
            ShowSettingsPage(_settingsPage);

        ShowHomeSection(index == DeveloperModeView.HomeTab);
        ShowCharactersSection(index == DeveloperModeView.CharactersTab);
        ShowVoiceSelectionSection(index == DeveloperModeView.VoicesTab);
        ShowDeveloperToolRow(index == DeveloperModeView.DeveloperTab);
        ShowLogsSection(index == DeveloperModeView.DeveloperTab);
    }

    /// <summary>A real top tab change leaves the page of the old tab: its own voice sample stops.</summary>
    private void StopSampleOfTab(int tab)
    {
        if (tab == DeveloperModeView.VoicesTab) _vpgSample?.StopIfOwn();
        else if (tab == DeveloperModeView.CharactersTab) _charSample?.StopIfOwn();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Per-frame update — sync enabled/disabled states and deferred selection
    // ─────────────────────────────────────────────────────────────────────────

    protected override void OnUpdate(AtkUnitBase* addon)
    {
        ScreenClampHelper.ClampToScreen(addon, Size);
        RefreshCollisionList(addon);

        if (_wipeCompleted)
        {
            _wipeCompleted = false;
            _wipeRunning = false;
            try
            {
                _npcData.ClearMappedCaches();
            }
            catch { }
            if (_wipeAllButton != null) _wipeAllButton.String = Loc.S("Wipe database & local audio");
            _log.Info(nameof(OnUpdate),
                $"Wiped database and {_wipeDeletedCount} local audio entries.",
                new EKEventId(0, TextSource.None));
        }

        if (_clearCompleted)
        {
            _clearCompleted = false;
            _clearRunning = false;
            try { _npcData.ClearMappedCaches(); } catch { }
            if (_clearButtonInProgress != null)
                _clearButtonInProgress.String = _clearButtonLabel;
            _clearButtonInProgress = null;
            _log.Info(nameof(OnUpdate), $"Cleared {_clearedCount} mapped characters.",
                new EKEventId(0, TextSource.None));
        }

        // Backend dropdown deferred selection (same crash-safe pattern as DialogTalkController)
        if (_pendingBackendSelection != null)
        {
            var sel = _pendingBackendSelection;
            _pendingBackendSelection = null;
            ProcessBackendSelection(sel);
        }

        // Deferred voice remap after a successful connection test (see TestConnection). Off the
        // frame thread: RefreshBackend → MapVoices → GetAvailableVoices is a *blocking* HTTP call
        // (5s timeout), which froze the game for that long whenever the backend went away between
        // the test and this remap. Safe to run in the background — the VoicesMapped
        // handler only sets a rebuild flag, and the actual node work happens in this OnUpdate.
        if (_pendingRemapAfterConnect)
        {
            _pendingRemapAfterConnect = false;
            Task.Run(() => _backend.RefreshBackend());
        }
        ApplyPendingRemoteTest();

        var enabled = _config.Enabled;
        Dim(_hideUiCheck,             enabled);
        Dim(_showExtraOptionsCheck,   enabled);
        Dim(_removePunctuationCheck,  enabled);

        Dim(_voiceDialogueIn3DCheck, _config.VoiceDialogue);

        Dim(_voiceBattleQueuedCheck, _config.VoiceBattleDialogue);

        // None-mode dim for live-only widgets — Battle dialogue + Bubble toggles deliberately
        // stay interactive even without a backend (Echokraut will play whatever pre-existing
        // audio the user has and silently skip the rest, so the toggles still control which
        // categories play). Player-choice routing, retainer dialogue, voice chat, and alias
        // auto-generation have no audio-file fallback path — they need a live backend.
        var liveGen = _config.HasLiveGeneration;
        Dim(_voicePlayerCutsceneCheck, liveGen);
        Dim(_voicePlayerChoicesCheck,  liveGen);
        Dim(_voiceRetainersCheck,      liveGen);
        Dim(_voiceChatCheck,           liveGen);
        Dim(_autoAliasCheck,           liveGen);

        // Chat sub-widgets cascade off both the master VoiceChat toggle AND liveGen so the
        // existing "dim when master off" behaviour also kicks in when the user is in None
        // mode (master itself is dimmed in that case).
        var voiceChat = _config.VoiceChat && liveGen;
        Dim(_voiceChatIn3DCheck, voiceChat);
        Dim(_chatApiKeyInput,    voiceChat);
        foreach (var channel in _chatChannelChecks)
            Dim(channel, voiceChat);

        Dim(_threeDRangeSlider, SettingsPageView.ThreeDRangeEnabled(_config, liveGen));

        Dim(_voiceBubblesInCityCheck, _config.VoiceBubble);
        Dim(_voiceSourceCamCheck,     _config.VoiceBubble);

        // Engine + instance-type: visibility and state. Mode (Local/Remote/None) follows the
        // ACTIVE engine; which engine's Local/Remote block is shown follows BackendSelection.
        var isAlltalk = _config.BackendSelection == TTSBackends.Alltalk;
        var isEk      = _config.BackendSelection == TTSBackends.EchokrauTTS;
        var instanceType = _config.ActiveInstanceType;
        var isLocal   = instanceType == AlltalkInstanceType.Local;
        var isRemote  = instanceType == AlltalkInstanceType.Remote;
        var isNone    = instanceType == AlltalkInstanceType.None;
        // Batch lock: harvest / voice pack download / import / export. While any such operation is in
        // flight, every backend-affecting widget is dimmed so the run isn't disturbed mid-flight.
        // Use-XYZ playback toggles stay interactive (per user spec).
        var batchActive = _batchMode.IsActive;
        var modeLocked = ModeLocked();

        // The voice pack download writes under the local save root: no moving target while a batch runs.
        Dim(_localPathInput,          (_config.SaveToLocal || _config.LoadFromLocalFirst) && !batchActive);
        Dim(_gdUploadCheck,           _config.SaveToLocal);
        Dim(_gdDownloadCheck,         !batchActive);
        Dim(_gdDownloadPeriodicCheck, _config.GoogleDriveDownload);
        Dim(_gdShareLinkInput,        _config.GoogleDriveDownload && !batchActive);
        Dim(_gdDownloadNowButton,     _config.GoogleDriveDownload);

        // Top tab bar follows live generation and developer mode. The rebuild is gated on a
        // transition so we don't dispose+recreate radio buttons every frame.
        var dev = DeveloperModeView.ShowsDevControls(_config);
        if (_topTabsSnapshot != (liveGen, dev))
        {
            if (!liveGen) ResetVoicesLevel();
            _topTabsSnapshot = (liveGen, dev);
            BuildTopTabs(liveGen, dev);
        }
        UpdateDeveloperMode(dev);
        UpdateSettingsPages(liveGen, dev);
        SyncSharedCheckboxes();

        // Logs sub-tab bar follows the same gate — Chat / Cutscene / Choice / Backend log
        // tabs are LiveOnly and disappear in None mode (no audio-file fallback / no backend
        // traffic to log). Source-indexed log writes continue in the background, so history
        // is preserved when the user switches back to a live backend.
        if (_logsTabsLiveGenSnapshot != liveGen)
        {
            _logsTabsLiveGenSnapshot = liveGen;
            BuildLogsTabs(liveGen);
        }
        RefreshCollisionList(addon);

        Dim(_gameDataToolsButton, liveGen);

        // Mode switcher: the selected mode is highlighted and stays enabled (its click is a no-op).
        // All three lock while an install is in progress (a mid-install switch would race on the
        // install folder) AND while a batch op runs: switching modes would change which backend the
        // op talks to mid-flight.
        ApplyChoiceState(_modeLocalBtn,  isLocal,
            HostPlatformRules.LocalModeEnabled(modeLocked, _hostPlatform.LocalHostingSupported));
        ApplyChoiceState(_modeRemoteBtn, isRemote, !modeLocked);
        ApplyChoiceState(_modeNoneBtn,   isNone,   !modeLocked);

        var selectorChanged = UpdateEngineSelector(batchActive);
        // Streaming dims when there's no backend to stream from (None mode) OR during batch.
        // Reload-Voices same: no backend to reload from in None, and would race a running batch.
        Dim(_atStreamingCheck,    liveGen && !batchActive);
        Dim(_atReloadVoicesButton, liveGen && !batchActive);

        var showLocal   = isAlltalk && isLocal;
        var showRemote  = isAlltalk && isRemote;
        var showEkLocal = isEk && isLocal;
        var showEkRemote = isEk && isRemote;
        SetVisible(_localHeaderRow, showLocal || showEkLocal);
        SetVisible(_remoteHeader, showRemote || showEkRemote);
        UpdateLocalHeaderStatus(liveGen, (showLocal || showEkLocal) && _activeTopTab == DeveloperModeView.BackendTab);

        var atRows = showLocal && _atLocalNodes != null ? _atLocalNodes.Rows(_config) : null;
        if (_atLocalContent != null && _atLocalNodes != null)
            foreach (var n in _atLocalContent)
                SetVisible(n, atRows != null && _atLocalNodes.IsShownFor(n, atRows, _config));
        if (showLocal) _atLocalNodes?.Update(_config, _alltalkInstance, batchActive);
        var atRowsKey = atRows == null ? null : string.Join(",", atRows);
        var atRowsChanged = atRowsKey != _prevAtLocalRowsKey;
        _prevAtLocalRowsKey = atRowsKey;

        if (_atRemoteContent != null)
            foreach (var n in _atRemoteContent) SetVisible(n, showRemote);
        // Lock remote URL editing + test-connection button during batch: the running backend would
        // see the URL flip mid-flight.
        if (showRemote && _atRemoteNodes != null)
        {
            Dim(_atRemoteNodes.BaseUrlInput,        !batchActive);
            Dim(_atRemoteNodes.TestConnectionButton,!batchActive);
        }

        // None mode is engine-independent: the hint shows whenever the active instance type is None.
        var noneHintChanged = UpdateNoneModeHint(isNone) | FitLocalUnsupportedHint();

        if (_prevShowEkLocal && !showEkLocal) _dropDowns.CollapseOpen(this);
        var ekLayoutChanged = UpdateEchokrauTtsSections(showEkLocal, showEkRemote, batchActive);

        // Recalculate backend panel layout when visibility changes
        if (ekLayoutChanged || atRowsChanged || noneHintChanged || selectorChanged
            || showLocal != _prevShowLocal || showRemote != _prevShowRemote
            || showEkLocal != _prevShowEkLocal || showEkRemote != _prevShowEkRemote)
        {
            _prevShowLocal = showLocal;
            _prevShowRemote = showRemote;
            _prevShowEkLocal = showEkLocal;
            _prevShowEkRemote = showEkRemote;
            _collisionListStale = true;
            _backendPanel?.RecalculateLayout();
        }

        // Partial class updates
        UpdateHome(liveGen);
        UpdateCharacters(addon, liveGen, dev);
        UpdateGameVoice();
        UpdateVoicePack();
        UpdateAudioPackage();
        UpdateLongLineCache();
        UpdateVoiceSelection(liveGen);
        UpdatePhonetics();
        UpdateLogs();
    }




    // ─────────────────────────────────────────────────────────────────────────
    // Reset Data
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Deletes a set of mapped characters off the frame thread.
    ///
    /// <para>⚠ The three former Clear buttons used to do the whole job inside the ATK click handler, i.e. on
    /// the game's main thread: per character a recursive <c>Directory.Delete</c>, a
    /// <c>FindCharacter</c> query and a <c>DeleteCharacter</c> — and the latter runs
    /// <c>SaveChanges()</c> <b>plus a cache update</b> (a full <c>RefreshCharacterCaches()</c> until
    /// 2026-12) whenever <c>BulkMode</c> is off. That was N cache rebuilds, N commits and N recursive directory
    /// deletes without ever yielding a frame. It went unnoticed while N was "NPCs you actually
    /// met"; once the dialog harvest fills the database with tens of thousands of characters it
    /// freezes and then kills the game.</para>
    ///
    /// <para>Two fixes, both needed: run it in a <see cref="Task"/> (so the frame thread keeps
    /// running) and hold <c>BulkMode</c> for the duration, which collapses the N cache rebuilds
    /// into the single <c>RefreshCaches</c> in the <c>finally</c>. The snapshot is taken on the
    /// calling thread because the mapped lists are the UI's own caches.</para>
    /// </summary>
    private void RunBulkClear(TextButtonNode button, string idleLabel, Func<List<NpcMapData>> snapshot)
    {
        List<NpcMapData> targets;
        try { targets = snapshot(); }
        catch (Exception ex)
        {
            _log.Error(nameof(RunBulkClear), $"Could not read the character list: {ex}", new EKEventId(0, TextSource.None));
            button.String = idleLabel;
            return;
        }

        if (targets.Count == 0) { button.String = idleLabel; return; }

        _clearRunning = true;
        _clearButtonInProgress = button;
        _clearButtonLabel = idleLabel;
        button.String = Loc.S("Clearing...");

        Task.Run(() =>
        {
            var removed = 0;
            try
            {
                _db.BulkMode = true;
                foreach (var entry in targets)
                {
                    try
                    {
                        _audioFiles.RemoveSavedNpcFiles(_config.LocalSaveLocation, entry.Name);
                        // DB-only: the mapped lists are plain List<> that OnUpdate enumerates, so
                        // they must not be mutated from here. They are rebuilt in one go by the
                        // ClearMappedCaches call on the frame thread once this finishes.
                        _npcData.RemoveCharacterFromDatabase(entry);
                        removed++;
                    }
                    catch (Exception ex)
                    {
                        // One bad row (locked folder, already-deleted character) must not abort
                        // the whole clear — the user asked for all of them to go.
                        _log.Warning(nameof(RunBulkClear), $"Could not remove '{entry.Name}': {ex.Message}",
                            new EKEventId(0, TextSource.None));
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Error(nameof(RunBulkClear), $"Clear failed: {ex}", new EKEventId(0, TextSource.None));
            }
            finally
            {
                try
                {
                    _db.BulkMode = false;
                    _db.FlushChanges();
                    _db.RefreshCaches();
                }
                catch (Exception ex)
                {
                    _log.Warning(nameof(RunBulkClear), $"Cache refresh after clear failed: {ex.Message}",
                        new EKEventId(0, TextSource.None));
                }
                _clearedCount = removed;
                _clearCompleted = true;
            }
        });
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Backend tab (top tab, panel index DeveloperModeView.BackendTab)
    // ─────────────────────────────────────────────────────────────────────────

    private ScrollingListNode BuildBackendPanel(Vector2 pos, Vector2 size)
    {
        var w    = size.X;
        var rowW = w - ScrollbarWidth;
        var list = Panel(pos, size);

        var current = _config.BackendSelection;
        _backendDropDown = new StringDropDownNode { Size = new Vector2(w, 24) };
        _dropDowns.Register(this, DropDownNames.Backend, _backendDropDown);
        ShowBackendOptions(current);

        // Capture in OnOptionSelected (fires before UpdateLabel crash); process next frame.
        _backendDropDown.OnOptionSelected = option => _pendingBackendSelection = option;

        _engineLine = Label($"{Loc.S("Engine")}: {EngineChoiceView.Label(TTSBackends.EchokrauTTS)}", rowW);

        // Mode switcher: 3 buttons styled like FTU Step 0's choices. Click switches InstanceType live;
        // OnUpdate then highlights the selected one and toggles which block (Local / Remote / None) is shown.
        //
        // Width = longest localized label + 36 chrome, applied uniformly. Earlier the
        // row was stretched to full panel width with `(w-8)/3` per button, which both
        // (a) wasted horizontal space on short labels and (b) when ScrollingListNode's
        // FitWidth pass forced the row to `panelWidth - 16` (scrollbar reserve), the
        // third button got pushed past the panel's clip rect — its right hitbox
        // landed outside the scrolling viewport, so clicks there were silently dropped
        // (visible bug: from None mode you could pick Local but then couldn't click
        // back on None — None had become the third button and was clipped). Sizing
        // exactly to content sidesteps both.
        var labels = new[] { Loc.S("Local TTS"), Loc.S("Remote Server"), Loc.S("Audio Files Only") };
        var sample = new TextButtonNode { Size = new Vector2(1, 28), String = labels[0] };
        var modeBtnW = labels.Max(s => sample.LabelNode.GetTextDrawSize(s).X) + 36;
        // Measuring only, never attached: without this every OnSetup leaked one node, which
        // KamiToolKit force-disposes at unload ("not disposed safely").
        sample.Dispose();
        _modeLocalBtn = ModeButton(Loc.S("Local TTS"), modeBtnW, () => OnModeClick(AlltalkInstanceType.Local));
        _modeRemoteBtn = ModeButton(Loc.S("Remote Server"), modeBtnW, () => OnModeClick(AlltalkInstanceType.Remote));
        _modeNoneBtn = ModeButton(Loc.S("Audio Files Only"), modeBtnW, () => OnModeClick(AlltalkInstanceType.None));
        _modeSwitcherRow = new HorizontalListNode { Size = new Vector2(w, 30), ItemSpacing = 4 };
        _modeSwitcherRow.AddNode(_modeLocalBtn);
        _modeSwitcherRow.AddNode(_modeRemoteBtn);
        _modeSwitcherRow.AddNode(_modeNoneBtn);

        // Height follows the text of the current language; UpdateNoneModeHint measures it once shown.
        _noneModeHint = Label(
            Loc.S(NoneModeHint),
            rowW);
        _noneModeHint.AddTextFlags(TextFlags.WordWrap | TextFlags.MultiLine);
        _noneModeHint.Size = new Vector2(rowW, 36);

        _localUnsupportedHint = Label(Loc.S(HostPlatformRules.LocalUnsupportedHint), rowW);
        _localUnsupportedHint.AddTextFlags(TextFlags.WordWrap | TextFlags.MultiLine);
        _localUnsupportedHint.Size = new Vector2(rowW, 36);
        _localUnsupportedHint.IsVisible = HostPlatformRules.ShowsLocalUnsupportedHint(_hostPlatform.LocalHostingSupported);

        list.AddNode(_backendDropDown);
        list.AddNode(_engineLine);
        list.AddNode(_modeSwitcherRow);
        list.AddNode(_localUnsupportedHint);
        list.AddNode(_noneModeHint);

        _localHeaderRow = BuildLocalHeaderRow(rowW);
        list.AddNode(_localHeaderRow);

        // AllTalk (legacy, only while it is the current engine) and EchokrauTTS share the header above.
        _atLocalNodes = NativeAlltalkBuilder.BuildLocalInstance(w, _config, _alltalkInstance);
        _atLocalContent = _atLocalNodes.AllNodes;
        foreach (var n in _atLocalContent) list.AddNode(n);

        _ekLocalNodes = NativeEchokrauTtsBuilder.BuildLocalInstance(_dropDowns, this, w, _config, _echokrauTtsInstance, _hostPlatform.GpuAvailable,
            openEngineStorage: _openEngineStorage);
        _ekLocalContent = _ekLocalNodes.AllNodes;
        foreach (var n in _ekLocalContent) list.AddNode(n);

        _remoteHeader = SectionHeader(Loc.S("Remote connection"), rowW);
        list.AddNode(_remoteHeader);

        _atRemoteNodes = NativeAlltalkBuilder.BuildRemoteInstance(w, _config, _backend);
        _atRemoteNodes.TestConnectionButton.OnClick = () => TestConnection();
        _atRemoteContent = _atRemoteNodes.AllNodes;
        foreach (var n in _atRemoteContent) list.AddNode(n);

        _ekRemoteNodes = NativeEchokrauTtsBuilder.BuildRemoteInstance(w, _config);
        _ekRemoteNodes.TestConnectionButton.OnClick = () => TestConnection();
        _ekRemoteContent = _ekRemoteNodes.AllNodes;
        foreach (var n in _ekRemoteContent) list.AddNode(n);

        return list;
    }

    private static TextNode SectionHeader(string text, float width)
    {
        var node = Label(text, width);
        node.FontSize = 14;
        node.Size = new Vector2(width, 22);
        return node;
    }

    /// <summary>
    /// "Local instance" with the engine state right-aligned in the rest of the row: the label is sized to its measured
    /// text, so a long state is cut with an ellipsis and never overlaps the label in any language.
    /// </summary>
    private HorizontalListNode BuildLocalHeaderRow(float width)
    {
        var text = Loc.S("Local instance");
        var label = SectionHeader(text, width);
        var labelW = MathF.Min(width, label.GetTextDrawSize(text).X + 8);
        label.Size = new Vector2(labelW, 22);

        _localHeaderStatus = Label(string.Empty, MathF.Max(1, width - labelW - 4));
        _localHeaderStatus.Size = new Vector2(MathF.Max(1, width - labelW - 4), 22);
        _localHeaderStatus.AlignmentType = AlignmentType.Right;
        _localHeaderStatus.AddTextFlags(TextFlags.Ellipsis);

        var row = new HorizontalListNode { Size = new Vector2(width, 22), ItemSpacing = 4 };
        row.AddNode(label);
        row.AddNode(_localHeaderStatus);
        return row;
    }

    /// <summary>
    /// The engine state of Home (<see cref="EngineStatusView"/>, with the cached reachability) on the local header:
    /// refreshed at Home's interval while the Engine tab shows a local block, the node written only on a change.
    /// </summary>
    private void UpdateLocalHeaderStatus(bool liveGen, bool localShown)
    {
        if (!localShown || _localHeaderStatus == null) return;
        var now = Environment.TickCount64;
        if (now < _localHeaderDue) return;
        _localHeaderDue = now + HomeStatusRefreshMs;
        var status = EngineStatusView.For(HomeStatusInput(liveGen));
        var shown = (status.StateText, status.Color);
        if (_localHeaderShown == shown) return;
        _localHeaderShown = shown;
        _localHeaderStatus.String = status.StateText;
        _localHeaderStatus.TextColor = EngineStatusView.Rgba(status.Color);
    }

    /// <summary>
    /// The engine selector while it has a choice, else the plain engine line; options follow the current engine,
    /// rebuilt only while the dropdown is collapsed. True when the panel needs a re-flow.
    /// </summary>
    private bool UpdateEngineSelector(bool batchActive)
    {
        var current = _config.BackendSelection;
        if (_backendDropDown is { IsCollapsed: true } && _backendOptionsFor != current) ShowBackendOptions(current);
        // Must not flip mid-batch.
        Dim(_backendDropDown, !batchActive);

        var shown = EngineChoiceView.SelectorShown(current);
        if (_prevSelectorShown == shown) return false;
        if (_prevSelectorShown == true && !shown) _dropDowns.CollapseOpen(this);
        _prevSelectorShown = shown;
        SetVisible(_backendDropDown, shown);
        SetVisible(_engineLine, !shown);
        return true;
    }

    private void ShowBackendOptions(TTSBackends current)
    {
        if (_backendDropDown == null) return;
        _backendOptionsFor = current;
        _backendDropDown.Options = EngineChoiceView.Offered(current).Select(EngineChoiceView.Label).ToList();
        var label = EngineChoiceView.Label(current);
        _backendDropDown.SelectedOption = label;
        _backendDropDown.LabelNode.String = label;
    }

    /// <summary>Shows the Audio Files Only line on a transition; true when the Backend panel needs a re-flow.</summary>
    private bool UpdateNoneModeHint(bool isNone)
    {
        if (_noneModeHint == null || _prevShowNoneHint == isNone) return false;
        _prevShowNoneHint = isNone;
        SetVisible(_noneModeHint, isNone);
        if (isNone) FitWrappedHeight(_noneModeHint);
        return true;
    }

    /// <summary>The hint never changes visibility (the host is fixed per load); it is measured once per setup.</summary>
    private bool FitLocalUnsupportedHint()
    {
        if (_localUnsupportedHint is not { IsVisible: true } || _localUnsupportedHintFitted) return false;
        _localUnsupportedHintFitted = true;
        return FitWrappedHeight(_localUnsupportedHint);
    }

    /// <summary>Sizes a wrapped label to its measured text height; true when the height changed.</summary>
    private static bool FitWrappedHeight(TextNode node)
    {
        var measured = node.GetTextDrawSize(false).Y;
        if (measured <= 0 || Math.Abs(measured + 6 - node.Size.Y) <= 0.5f) return false;
        node.Size = new Vector2(node.Size.X, measured + 6);
        return true;
    }

    /// <summary>Per-frame visibility + state for the EchokrauTTS Local/Remote blocks.</summary>
    /// <returns>True when the shown part of the local block changed (<see cref="NativeEchokrauTtsBuilder.LocalInstanceNodes.LayoutKey"/>:
    /// engine, Advanced fold, status and developer rows), so the caller re-flows the panel.</returns>
    private bool UpdateEchokrauTtsSections(bool showEkLocal, bool showEkRemote, bool batchActive)
    {
        if (_ekLocalContent != null && _ekLocalNodes != null)
            foreach (var n in _ekLocalContent)
                SetVisible(n, showEkLocal && _ekLocalNodes.IsShownFor(n, _config));
        if (showEkLocal) _ekLocalNodes?.Update(_config, _echokrauTtsInstance, batchActive);
        var layoutKey = showEkLocal ? _ekLocalNodes?.LayoutKey(_config) : null;
        var layoutChanged = layoutKey != _prevEkLocalLayoutKey;
        _prevEkLocalLayoutKey = layoutKey;

        if (_ekRemoteContent != null)
            foreach (var n in _ekRemoteContent) SetVisible(n, showEkRemote);
        if (showEkRemote && _ekRemoteNodes != null)
        {
            Dim(_ekRemoteNodes.BaseUrlInput,         !batchActive);
            Dim(_ekRemoteNodes.TestConnectionButton, !batchActive);
        }
        return layoutChanged;
    }

    /// <summary>A mode switch would race an install (install folder) or a batch op (backend it talks to).</summary>
    private bool ModeLocked() =>
        _batchMode.IsActive || (_config.BackendSelection == TTSBackends.EchokrauTTS && _echokrauTtsInstance.Installing);

    /// <summary>The mode buttons' handler: the selected mode has nothing to do, and a locked switcher refuses.</summary>
    private void OnModeClick(AlltalkInstanceType type)
    {
        if (!EngineChoiceView.ClickApplies(_config.ActiveInstanceType == type) || ModeLocked()) return;
        if (type == AlltalkInstanceType.Local && !_hostPlatform.LocalHostingSupported) return;
        SetActiveInstanceType(type);
    }

    /// <summary>
    /// Write the Local/Remote/None mode onto the currently-selected engine + save, through the switch
    /// the E2E run uses too: leaving Local stops the local instance first (on the thread pool, the
    /// buttons pick up the new mode in OnUpdate once it is written).
    /// </summary>
    private void SetActiveInstanceType(AlltalkInstanceType type) =>
        _ = _backend.SwitchInstanceTypeAsync(type, null, new EKEventId(0, TextSource.Backend));

    /// <summary>
    /// Build a mode-switcher button styled to look like a small radio. Its look (selected highlighted,
    /// all dimmed while locked) is applied per frame in OnUpdate through
    /// <see cref="NativeNodeFactory.ApplyChoiceState"/>, since InstanceType is the source of truth and may
    /// flip from the FTU window or another code path; it only writes on an actual change.
    ///
    /// Width is fixed at the caller-provided value — no auto-grow. The 3-button row is sized
    /// to fit the panel; auto-growing past it would push the third button outside the
    /// panel's clip region, which makes the right portion of its hitbox dead (you can see
    /// the button but clicks there don't register). Long localized labels are clipped at
    /// the button's right edge instead, which is preferable to broken click handling.
    /// </summary>
    private static TextButtonNode ModeButton(string label, float width, Action onClick)
    {
        var node = new TextButtonNode { Size = new Vector2(width, 28), String = label };
        node.OnClick = onClick;
        return node;
    }

    private void TestConnection()
    {
        // Route the result to whichever remote block is active: AllTalk and EchokrauTTS each have
        // their own result label but share this handler.
        var isEk = _config.BackendSelection == TTSBackends.EchokrauTTS;
        var resultLabel = isEk ? _ekRemoteNodes?.ConnectionResultLabel : _atRemoteNodes?.ConnectionResultLabel;
        if (resultLabel == null) return;
        resultLabel.String = RemoteTestText.Testing;
        var generation = _setupGeneration;

        _backend.CheckReady(new EKEventId(0, TextSource.None)).ContinueWith(t =>
        {
            var answered = t.IsCompletedSuccessfully;
            var (success, text) = RemoteTestText.FromAnswer(answered ? t.Result : null, t.Exception);
            Volatile.Write(ref _pendingRemoteTest, new PendingRemoteTest(generation, isEk, text));

            // If the backend was unreachable at startup, MapVoices never ran and every mapped NPC
            // still holds a stale/empty selectable list — so persisted voice keys can't resolve and
            // generation warns "No voice assigned". A successful (re)connect must remap voices +
            // refresh selectables; defer to the main thread (RefreshBackend touches the DB, the NPC
            // lists, and fires VoicesMapped/UI events).
            if (success)
                _pendingRemapAfterConnect = true;
        });
    }

    /// <summary>Writes the remote test text on the framework thread; a result from before the last <c>OnSetup</c> is dropped.</summary>
    private void ApplyPendingRemoteTest()
    {
        if (Interlocked.Exchange(ref _pendingRemoteTest, null) is not { } test || test.Generation != _setupGeneration) return;
        var label = test.IsEk ? _ekRemoteNodes?.ConnectionResultLabel : _atRemoteNodes?.ConnectionResultLabel;
        if (label != null) label.String = test.Text;
    }

    /// <summary>
    /// Applies an engine selector pick deferred from the ATK event context (safe in OnUpdate). The label goes back to
    /// the current engine: a not-offered or unchanged pick does nothing, a switch away from AllTalk asks first and the
    /// selector is hidden once it ran.
    /// </summary>
    private void ProcessBackendSelection(string option)
    {
        var current = _config.BackendSelection;
        if (_backendDropDown != null)
        {
            try
            {
                var label = EngineChoiceView.Label(current);
                _backendDropDown.SelectedOption = label;
                _backendDropDown.LabelNode.String = label;
                if (!_backendDropDown.IsCollapsed) _backendDropDown.Collapse(false);
            }
            catch { /* ReattachNode may crash; dropdown state will recover on next open */ }
        }

        foreach (var engine in EngineChoiceView.Offered(current))
            if (EngineChoiceView.Label(engine) == option)
                RequestEngine(engine);
    }

    /// <summary>An engine switch would race an install or a batch op.</summary>
    private bool EngineSwitchBlocked() => _batchMode.IsActive || _echokrauTtsInstance.Installing;

    /// <summary>
    /// The pick path of the engine selector (also the E2E action): refused for the current engine, a not-offered one
    /// or while a batch/install runs; a switch away from AllTalk opens the confirm instead of switching.
    /// </summary>
    private bool RequestEngine(TTSBackends target)
    {
        var current = _config.BackendSelection;
        if (target == current || !EngineChoiceView.IsOffered(target, current) || EngineSwitchBlocked()) return false;
        if (EngineChoiceView.NeedsConfirm(current, target))
        {
            OpenEngineSwitchConfirm(target);
            return true;
        }
        SwitchEngine(target);
        return true;
    }

    private void OpenEngineSwitchConfirm(TTSBackends target)
    {
        _engineSwitchConfirm?.Dispose();
        _engineSwitchConfirm = new NativeConfirmWindow(
            [Loc.S("Switch from AllTalk to EchokrauTTS?"),
             Loc.S("After the switch, AllTalk can no longer be selected as the engine.")],
            Loc.S("Switch"), Loc.S("Cancel"),
            () =>
            {
                // The world may have moved while the popup was open.
                var current = _config.BackendSelection;
                if (IsOpen && !EngineSwitchBlocked() && current == TTSBackends.Alltalk
                    && EngineChoiceView.IsOffered(target, current))
                    SwitchEngine(target);
            },
            () => { })
        {
            InternalName = EngineSwitchConfirmId,
            Title = Loc.S("Switch from AllTalk to EchokrauTTS?"),
            Size = new Vector2(520, 240),
        };
        _engineSwitchConfirm.Open();
    }

    /// <summary>
    /// SwitchEngine flushes the queue, copies voices old→new, persists the selection, and reconnects the backend.
    /// Off-thread because the reconnect blocks on the new engine's voice-list request (and the voice copy is file I/O).
    /// </summary>
    private void SwitchEngine(TTSBackends target) => Task.Run(() => _voiceSync.SwitchEngine(target));

    /// <summary>The engine switch popup while open; part of the dialogue-advance hit test.</summary>
    internal KamiToolKit.Core.Primitives.NativeAddon? EngineSwitchConfirmWindow => _engineSwitchConfirm;

    private void DisposeEngineSwitchConfirm()
    {
        _engineSwitchConfirm?.Close();
        _engineSwitchConfirm?.Dispose();
        _engineSwitchConfirm = null;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Node factory helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static ScrollingListNode Panel(Vector2 pos, Vector2 size) => new()
    {
        Position    = pos,
        Size        = size,
        FitWidth    = true,
        ItemSpacing = 4,
    };

    private static SliderNode Slider(float width, float initialValue, Action<float> onChange)
    {
        var node = new SliderNode
        {
            Size          = new Vector2(width, 20),
            Range         = 0..100,
            Value         = SettingsPageView.RangePercent(initialValue),
        };
        node.OnValueUpdate = v => onChange(v / 100.0f);
        return node;
    }
}
