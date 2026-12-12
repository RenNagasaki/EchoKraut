using System;
using System.Globalization;
using System.Numerics;
using System.Threading;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.UI.Nodes;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;
using KamiToolKit.UI.Nodes.Layout;
using EKConfig = Echokraut.DataClasses.Configuration;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The Home top tab, the landing page of the main window: engine status with Start/Stop, Playback and What is voiced
/// side by side, the last spoken line and the footer (version, What's new, Discord, command hint). Status texts come
/// from <see cref="EngineStatusView"/>, the last-line rules from <see cref="HomeView"/>.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private const long HomeStatusRefreshMs = 500;
    private const float StatusDotSize = 10f;

    private ScrollingListNode? _homePanel;
    private ColorImageNode? _homeStatusDot;
    private TextNode? _homeStatusTitle;
    private TextNode? _homeStatusDetail;
    private HorizontalListNode? _homeStatusButtons;
    private TextButtonNode? _homeStartStopButton;
    private CheckboxNode? _homeEnabledCheck;
    private CheckboxNode? _homeDialogueCheck;
    private CheckboxNode? _homeBattleCheck;
    private CheckboxNode? _homeBubbleCheck;
    private CheckboxNode? _homeChatCheck;
    private TextNode? _homeLastTitle;
    private TextNode? _homeLastText;
    private TextButtonNode? _homeEditButton;

    private EngineStatus? _homeStatus;
    private EngineStatus? _homeStatusShown;
    private long _homeStatusDue;
    private long _homeReachabilityKickDue;
    private (int Npcs, int Players) _homeMappedCounts;

    // CurrentMessageChanged fires on any thread and also while the window is closed: stored here, rendered in OnUpdate.
    private readonly object _lastLineLock = new();
    private VoiceMessage? _lastLine;
    private int _lastLineVersion;
    private int _renderedLastLineVersion = -1;

    private ConfigCheckboxSync _checkboxSync = new();

    private void BuildHome()
    {
        var w = _contentWidth;
        var rowW = w - ScrollbarWidth;
        var columnW = (rowW - 8) / 2;
        _homePanel = Panel(_topContentPos, _topContentSize);
        // Hidden until ShowTopPanel shows it, so the first show re-flows it.
        _homePanel.IsVisible = false;
        _homeStatus = null;
        _homeStatusShown = null;
        _homeStatusDue = 0;
        _renderedLastLineVersion = -1;
        _checkboxSync = new ConfigCheckboxSync();

        _homeStatusDot = new ColorImageNode { Size = new Vector2(StatusDotSize, StatusDotSize) };
        _homeStatusTitle = HeaderLabel("", rowW - StatusDotSize - 8);
        _homeStatusTitle.Size = new Vector2(rowW - StatusDotSize - 8, 20);
        _homeStatusTitle.FontSize = 14;
        var titleRow = new HorizontalListNode { Size = new Vector2(rowW, 22), ItemSpacing = 8 };
        titleRow.AddNode(_homeStatusDot);
        titleRow.AddNode(_homeStatusTitle);
        _homePanel.AddNode(titleRow);

        _homeStatusDetail = HeaderLabel("", rowW);
        _homePanel.AddNode(_homeStatusDetail);

        _homeStartStopButton = Button(Loc.S("Start"), 100, OnHomeStartStopClick);
        var engineSettings = Button(Loc.S(HomeView.EngineSettingsLabel), 140, () => SelectTop(DeveloperModeView.BackendTab));
        _homeStatusButtons = new HorizontalListNode { Size = new Vector2(rowW, 26), ItemSpacing = 4 };
        _homeStatusButtons.AddNode(_homeStartStopButton);
        _homeStatusButtons.AddNode(engineSettings);
        _homePanel.AddNode(_homeStatusButtons);
        _homePanel.AddNode(Separator(rowW));

        BuildHomeVoicing(rowW, columnW);
        _homePanel.AddNode(Separator(rowW));

        _homePanel.AddNode(Label(Loc.S(HomeView.LastLineLabel), rowW));
        _homeLastTitle = HeaderLabel("", rowW);
        _homeLastText = HeaderLabel("", rowW);
        _homeEditButton = Button(Loc.S(HomeView.EditCharacterLabel), 160, OnHomeEditCharacterClick);
        _homePanel.AddNode(_homeLastTitle);
        _homePanel.AddNode(_homeLastText);
        _homePanel.AddNode(_homeEditButton);
        _homePanel.AddNode(Separator(rowW));

        var version = Label(string.Format(CultureInfo.InvariantCulture, Loc.S(HomeView.VersionFormat), Plugin.PluginVersion), 160);
        version.Size = new Vector2(version.GetTextDrawSize(version.String).X + 8, 24);
        var footer = new HorizontalListNode { Size = new Vector2(rowW, 26), ItemSpacing = 8 };
        footer.AddNode(version);
        footer.AddNode(Button(Loc.S(HomeView.WhatsNewLabel), 120, _showWhatsNew));
        footer.AddNode(Button(Loc.S(HomeView.DiscordLabel), 100, () => CMDHelper.OpenUrl(Constants.DISCORDURL)));
        _homePanel.AddNode(footer);
        _homePanel.AddNode(Label(Loc.S(HomeView.CommandHint), rowW));

        RenderLastLine();
    }

    /// <summary>Playback (Enabled, global volume) and What is voiced (four toggles, Details in Settings), side by side.</summary>
    private void BuildHomeVoicing(float rowW, float columnW)
    {
        _homeEnabledCheck = Check(Loc.S("Enabled"), columnW, _config.Enabled, SetEnabled);
        _globalVolumeSlider = new SliderNode
        {
            Size = new Vector2(Math.Min(columnW, 240), 20),
            Range = 0..200,
            Value = (int)(_config.GlobalVolume * 100),
        };
        _globalVolumeSlider.OnValueUpdate = v =>
        {
            _config.GlobalVolume = v / 100.0f;
            _config.Save();
        };
        _homeDialogueCheck = Check(Loc.S("Dialogue"), columnW, _config.VoiceDialogue, SetVoiceDialogue);
        _homeBattleCheck = Check(Loc.S(HomeView.BattleDialogueLabel), columnW, _config.VoiceBattleDialogue, SetVoiceBattleDialogue);
        _homeBubbleCheck = Check(Loc.S("NPC Bubbles"), columnW, _config.VoiceBubble, SetVoiceBubble);
        _homeChatCheck = Check(Loc.S("Chat"), columnW, _config.VoiceChat, SetVoiceChat);
        var details = Button(Loc.S(HomeView.DetailsInSettingsLabel), 160, ShowSettingsOverview);

        (NodeBase? Left, NodeBase Right)[] rows =
        [
            (Label(Loc.S(HomeView.PlaybackLabel), columnW), Label(Loc.S(HomeView.WhatIsVoicedLabel), columnW)),
            (_homeEnabledCheck, _homeDialogueCheck),
            (_globalVolumeSlider, _homeBattleCheck),
            (null, _homeBubbleCheck),
            (null, _homeChatCheck),
            (null, details),
        ];
        foreach (var (left, right) in rows)
        {
            var row = new HorizontalListNode { Size = new Vector2(rowW, 26), ItemSpacing = 8 };
            row.AddNode(left ?? Spacer(columnW, 24));
            row.AddNode(right);
            _homePanel!.AddNode(row);
        }
    }

    private void AddHomeNodes() => AddNode(_homePanel!);

    private void ShowHomeSection(bool visible)
    {
        if (_homePanel == null || _homePanel.IsVisible == visible) return;
        _homePanel.IsVisible = visible;
        if (visible) _homePanel.RecalculateLayout();
    }

    private void ShowSettingsOverview()
    {
        _settingsPage = null;
        SelectTop(DeveloperModeView.SettingsTab);
    }

    private void SetEnabled(bool on) { _config.Enabled = on; _config.Save(); }
    private void SetVoiceDialogue(bool on) { _config.VoiceDialogue = on; _config.Save(); }
    private void SetVoiceBattleDialogue(bool on) { _config.VoiceBattleDialogue = on; _config.Save(); }
    private void SetVoiceBubble(bool on) { _config.VoiceBubble = on; _config.Save(); }
    private void SetVoiceChat(bool on) { _config.VoiceChat = on; _config.Save(); }

    /// <summary>Puts every checkbox of a config bool that Home, the Settings pages and <c>/ekt*</c> share in step, once per change.</summary>
    private void SyncSharedCheckboxes()
    {
        SyncChecks(nameof(EKConfig.Enabled), _config.Enabled, _homeEnabledCheck);
        SyncChecks(nameof(EKConfig.VoiceDialogue), _config.VoiceDialogue, _homeDialogueCheck, _settingsDialogueCheck);
        SyncChecks(nameof(EKConfig.VoiceBattleDialogue), _config.VoiceBattleDialogue, _homeBattleCheck, _settingsBattleCheck);
        SyncChecks(nameof(EKConfig.VoiceBubble), _config.VoiceBubble, _homeBubbleCheck, _settingsBubbleCheck);
        SyncChecks(nameof(EKConfig.VoiceChat), _config.VoiceChat, _homeChatCheck, _voiceChatCheck);
        SyncChecks(nameof(EKConfig.VoicePlayerChoicesCutscene), _config.VoicePlayerChoicesCutscene, _voicePlayerCutsceneCheck);
        SyncChecks(nameof(EKConfig.VoicePlayerChoices), _config.VoicePlayerChoices, _voicePlayerChoicesCheck);
    }

    private void SyncChecks(string key, bool value, CheckboxNode? first, CheckboxNode? second = null)
    {
        if (!_checkboxSync.NeedsWrite(key, value)) return;
        first?.SetValueSilent(value);
        second?.SetValueSilent(value);
    }

    /// <summary>Per frame: dimming, the throttled status, a new last line.</summary>
    private void UpdateHome(bool liveGen)
    {
        Dim(_globalVolumeSlider, _config.Enabled);
        Dim(_homeChatCheck, liveGen);
        if (_activeTopTab != DeveloperModeView.HomeTab) return;

        if (Volatile.Read(ref _lastLineVersion) != _renderedLastLineVersion) RenderLastLine();

        var mapped = (_npcData.MappedNpcs.Count, _npcData.MappedPlayers.Count);
        if (mapped != _homeMappedCounts)
        {
            _homeMappedCounts = mapped;
            Dim(_homeEditButton, ResolveLastLineNpc(CurrentLastLine()) != null);
        }

        var now = Environment.TickCount64;
        if (now < _homeStatusDue) return;
        _homeStatusDue = now + HomeStatusRefreshMs;
        _homeStatus = EngineStatusView.For(HomeStatusInput(liveGen));
        ApplyHomeStatus(_homeStatus);
    }

    private EngineStatusInput HomeStatusInput(bool liveGen)
    {
        var batchActive = _batchMode.IsActive;
        var reachable = liveGen ? EngineStartStop.CachedReachability(_backend, ref _homeReachabilityKickDue) : null;
        if (_config.BackendSelection != TTSBackends.EchokrauTTS)
            return EngineStartStop.AlltalkInput(_config, _alltalkInstance, _atLocalNodes?.HasInstall(_config) == true,
                batchActive, reachable);

        var engineId = _config.EchokrauTts.TtsBackendArg;
        var model = TtsEngineAvailability.Find(_echokrauTtsInstance.AvailableEngines, engineId)?.Name ?? engineId;
        var latest = _echokrauTtsInstance.UpdateState == WrapperUpdateState.UpdateAvailable
            ? _echokrauTtsInstance.LatestWrapperVersion
            : null;
        var wrapper = WrapperUpdatePolicy.BuildVersionLabel(_config.EchokrauTts.InstalledWrapperVersion, latest,
            Loc.S("Wrapper"), Loc.S("latest"));
        return EngineStartStop.EchokrauTtsInput(_config, _echokrauTtsInstance, batchActive, reachable,
            _config.EchokrauTts.InstanceType == AlltalkInstanceType.Local ? model : null, wrapper);
    }

    /// <summary>Writes only what changed since the last shown status; the button row re-flows when Start/Stop shows or hides.</summary>
    private void ApplyHomeStatus(EngineStatus status)
    {
        var shown = _homeStatusShown;
        _homeStatusShown = status;
        if (shown?.Color != status.Color && _homeStatusDot != null)
            _homeStatusDot.Color = EngineStatusView.Rgba(status.Color);
        if (shown?.TitleLine != status.TitleLine && _homeStatusTitle != null)
            _homeStatusTitle.String = status.TitleLine;
        if (shown?.DetailLine != status.DetailLine && _homeStatusDetail != null)
            _homeStatusDetail.String = status.DetailLine;
        if (shown?.StartStopLabel != status.StartStopLabel && _homeStartStopButton != null)
            _homeStartStopButton.String = status.StartStopLabel;
        Dim(_homeStartStopButton, status.StartStopEnabled);
        if (shown?.ShowsStartStop == status.ShowsStartStop || _homeStartStopButton == null) return;
        _homeStartStopButton.IsVisible = status.ShowsStartStop;
        _homeStatusButtons?.UpdateLayout();
        _collisionListStale = true;
    }

    private void OnHomeStartStopClick()
    {
        if (EngineStartStop.Toggle(_homeStatus, _config.BackendSelection, _alltalkInstance, _echokrauTtsInstance))
            _homeStatusDue = 0;
    }

    private void OnCurrentMessageChanged(VoiceMessage? message)
    {
        if (!HomeView.ShouldReplaceLastLine(message)) return;
        lock (_lastLineLock)
        {
            _lastLine = message;
            _lastLineVersion++;
        }
    }

    private VoiceMessage? CurrentLastLine()
    {
        lock (_lastLineLock) return _lastLine;
    }

    private void RenderLastLine()
    {
        VoiceMessage? message;
        lock (_lastLineLock)
        {
            message = _lastLine;
            _renderedLastLineVersion = _lastLineVersion;
        }
        if (_homeLastTitle != null)
            _homeLastTitle.String = message == null ? Loc.S(HomeView.EmptyText) : HomeView.LastLineTitle(message);
        if (_homeLastText != null)
            _homeLastText.String = message == null ? "" : HomeView.LastLineText(message);
        Dim(_homeEditButton, ResolveLastLineNpc(message) != null);
    }

    private NpcMapData? ResolveLastLineNpc(VoiceMessage? message) =>
        CharacterTarget.Resolve(message, _npcData.MappedNpcs, _npcData.MappedPlayers).Npc;

    private void OnHomeEditCharacterClick()
    {
        var target = CharacterTarget.Resolve(CurrentLastLine(), _npcData.MappedNpcs, _npcData.MappedPlayers);
        if (target.Npc != null) _openCharacter(target, MainWindowOpener.HomeEditCharacter);
    }
}
