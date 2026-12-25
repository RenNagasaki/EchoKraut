using Echokraut.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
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
using NodeKind = Echokraut.Helper.Functional.SettingsPageView.NodeKind;
namespace Echokraut.Windows.Native;

/// <summary>
/// The Settings top tab: an overview (one row per section with its summary) and one page per section with Back and
/// wrapping previous/next, plus drill-down pages below a section (the pronunciation list below Text: Back returns to
/// the section, no previous/next; rules: <see cref="SettingsPageView"/>). Every page change goes through
/// <see cref="ShowSettingsPage"/>, every condition change of a page node through
/// <see cref="ApplySettingsNodeConditions"/>; both mark the collision list stale and re-flow the panel once.
/// </summary>
public sealed unsafe partial class NativeConfigWindow : E2eUi.IE2eSecretRoots
{
    private const string OverviewKey = "";
    private const float PageHeaderHeight = 28f;
    private const float PageHeaderGap = 4f;
    private const float CheckboxChrome = 28f;
    private const long SummaryRefreshMs = 1000;

    private ScrollingListNode? _settingsOverview;
    private HorizontalListNode? _settingsPageHeader;
    private TextNode? _settingsPageTitle;
    private TextButtonNode? _settingsPreviousButton;
    private TextButtonNode? _settingsNextButton;
    private readonly Dictionary<string, ScrollingListNode> _settingsPages = [];
    private readonly List<(string Page, NodeKind Kind, NodeBase Node)> _settingsNodes = [];
    private readonly Dictionary<string, TextNode> _summaryLabels = [];
    private readonly Dictionary<string, string> _summaryTexts = [];
    private long _summaryRefreshDue;

    // null = overview. Kept while the window stays open, also while another top tab is active.
    private string? _settingsPage;
    private (bool LiveGen, bool Dev)? _settingsConditionsSnapshot;

    // Checkboxes whose config bool Home and the /ekt* commands change too (SyncSharedCheckboxes).
    private CheckboxNode? _settingsDialogueCheck;
    private CheckboxNode? _settingsBattleCheck;
    private CheckboxNode? _settingsBubbleCheck;

    private TextInputNode? _chatApiKeyInput;
    private readonly List<CheckboxNode> _chatChannelChecks = [];

    private SliderNode? _threeDRangeSlider;

    private TextButtonNode? _reloadRemoteButton;
    private string[] _resetTargetLabels = [];
    private StringDropDownNode? _resetTargetDropDown;
    private SettingsPageView.ResetTarget _resetTarget;
    private int _pendingResetTarget = -1;
    private TextButtonNode? _resetMappingButton;
    private readonly ResetConfirm _resetConfirm = new(TimeProvider.System);
    private readonly ResetConfirm _wipeConfirm = new(TimeProvider.System);

    IReadOnlySet<nint> E2eUi.IE2eSecretRoots.SecretRoots() =>
        _chatApiKeyInput == null ? new HashSet<nint>() : new HashSet<nint> { (nint)(AtkResNode*)_chatApiKeyInput };

    /// <summary>Builds the overview, the page header and one page per section; all start hidden but the overview.</summary>
    private void BuildSettings()
    {
        _settingsPages.Clear();
        _settingsNodes.Clear();
        _summaryLabels.Clear();
        _summaryTexts.Clear();
        _chatChannelChecks.Clear();
        _settingsPage = null;
        _settingsConditionsSnapshot = null;

        var w = _contentWidth;
        BuildSettingsOverview(w);
        BuildSettingsPageHeader(w);

        var pagePos = _topContentPos + new Vector2(0, PageHeaderHeight + PageHeaderGap);
        var pageSize = _topContentSize - new Vector2(0, PageHeaderHeight + PageHeaderGap);
        foreach (var (id, _) in SettingsPageView.OverviewSections(true))
        {
            var page = Panel(pagePos, pageSize);
            page.IsVisible = false;
            _settingsPages[id] = page;
        }

        BuildDialoguePage(w);
        BuildBubblesPage(w);
        BuildChatPage(w);
        BuildThreeDPage(w);
        BuildTextPage(w);
        BuildStoragePage(w);
        BuildResetPage(w);
        BuildDeveloperPage(w);
    }

    private void AddSettingsNodes()
    {
        if (_settingsOverview != null) AddNode(_settingsOverview);
        if (_settingsPageHeader != null) AddNode(_settingsPageHeader);
        foreach (var page in _settingsPages.Values) AddNode(page);
    }

    private ScrollingListNode? SettingsPanel(string page) =>
        page == OverviewKey ? _settingsOverview : _settingsPages.GetValueOrDefault(page);

    private ScrollingListNode? ShownSettingsPanel() => SettingsPanel(_settingsPage ?? OverviewKey);

    /// <summary>Adds a node to a page (or the overview) and registers it with the condition it is shown under.</summary>
    private void AddSettingsNode(string page, NodeBase node, NodeKind kind = NodeKind.Always)
    {
        SettingsPanel(page)?.AddNode(node);
        _settingsNodes.Add((page, kind, node));
    }

    /// <summary>
    /// Stores the page (null = overview) and, while the Settings tab is active, shows it: overview or header + page,
    /// fresh summaries on the overview, the page title in the header; previous/next only on a section page.
    /// </summary>
    private void ShowSettingsPage(string? id)
    {
        var changed = id != _settingsPage;
        _settingsPage = id;
        if (_activeTopTab != DeveloperModeView.SettingsTab) return;
        if (changed) _dropDowns.CollapseOpen(this);

        SetVisible(_settingsOverview, id == null);
        SetVisible(_settingsPageHeader, id != null);
        foreach (var (pageId, page) in _settingsPages)
            SetVisible(page, pageId == id);
        ShowPhoneticsSection(id == SettingsPageView.Pronunciation);

        if (id == null)
            RefreshSummaries();
        else
            ShowSettingsPageHeader(id);

        _collisionListStale = true;
        ShownSettingsPanel()?.RecalculateLayout();
    }

    private void ShowSettingsPageHeader(string id)
    {
        if (_settingsPageTitle != null) _settingsPageTitle.String = Loc.S(SettingsPageView.TitleKeyOf(id));
        var drillDown = SettingsPageView.IsDrillDown(id);
        if (_settingsPreviousButton?.IsVisible != !drillDown || _settingsNextButton?.IsVisible != !drillDown)
        {
            SetVisible(_settingsPreviousButton, !drillDown);
            SetVisible(_settingsNextButton, !drillDown);
            _settingsPageHeader?.UpdateLayout();
        }
    }

    private void ShowSettingsNeighbor(int direction) =>
        ShowSettingsPage(SettingsPageView.OverviewNeighbor(_settingsPage, direction, _config.HasLiveGeneration));

    private void ShowSettingsBack() => ShowSettingsPage(SettingsPageView.BackTarget(_settingsPage));

    /// <summary>Shows each registered node when its condition holds; re-flows every panel that changed, once.</summary>
    private void ApplySettingsNodeConditions()
    {
        var dev = DeveloperModeView.ShowsDevControls(_config);
        var liveGen = _config.HasLiveGeneration;
        var changed = new HashSet<string>();
        foreach (var (page, kind, node) in _settingsNodes)
        {
            var shown = SettingsPageView.NodeShown(kind, dev, liveGen);
            if (node.IsVisible == shown) continue;
            node.IsVisible = shown;
            changed.Add(page);
        }
        if (changed.Count == 0) return;
        _collisionListStale = true;
        foreach (var page in changed)
            SettingsPanel(page)?.RecalculateLayout();
    }

    /// <summary>Writes the summary of every present section; a label only when its text changed, its visibility after the text.</summary>
    private void RefreshSummaries()
    {
        _summaryRefreshDue = Environment.TickCount64 + SummaryRefreshMs;
        var liveGen = _config.HasLiveGeneration;
        var present = SettingsPageView.OverviewSections(liveGen).Select(s => s.Id).ToHashSet();
        foreach (var id in present)
        {
            if (!_summaryLabels.TryGetValue(id, out var label)) continue;
            var text = OneLineText.Of(SettingsPageView.Summary(id, _config, liveGen));
            if (_summaryTexts.TryGetValue(id, out var shown) && shown == text) continue;
            _summaryTexts[id] = text;
            label.String = text;
        }
        foreach (var (id, label) in _summaryLabels)
            SetVisible(label, present.Contains(id));
    }

    /// <summary>Per frame: conditions on a (liveGen, dev) transition, the throttled summaries, the reset pick and confirm expiry.</summary>
    private void UpdateSettingsPages(bool liveGen, bool dev)
    {
        if (_settingsConditionsSnapshot != (liveGen, dev))
        {
            _settingsConditionsSnapshot = (liveGen, dev);
            ApplySettingsNodeConditions();
            ShowSettingsPage(SettingsPageView.PageAfterModeChange(_settingsPage, liveGen));
        }

        if (_activeTopTab == DeveloperModeView.SettingsTab && _settingsPage == null
            && Environment.TickCount64 >= _summaryRefreshDue)
            RefreshSummaries();

        if (_pendingResetTarget >= 0)
        {
            _resetTarget = (SettingsPageView.ResetTarget)_pendingResetTarget;
            _pendingResetTarget = -1;
            _resetConfirm.Disarm();
            if (!_clearRunning && _resetMappingButton != null) _resetMappingButton.String = Loc.S("Reset mapping");
        }

        if (_resetConfirm.ExpireIfDue() && !_clearRunning && _resetMappingButton != null)
            _resetMappingButton.String = Loc.S("Reset mapping");
        if (_wipeConfirm.ExpireIfDue() && !_wipeRunning && _wipeAllButton != null)
            _wipeAllButton.String = Loc.S("Wipe database & local audio");
    }

    // ── Overview and header ──────────────────────────────────────────────────

    private void BuildSettingsOverview(float w)
    {
        _settingsOverview = Panel(_topContentPos, _topContentSize);
        var rowW = w - ScrollbarWidth;

        var sections = SettingsPageView.OverviewSections(true);
        var buttons = sections
            .Select(s => { var id = s.Id; return Button(Loc.S(s.LabelKey), 140, () => ShowSettingsPage(id)); })
            .ToList();
        var buttonW = buttons.Max(b => b.Width);
        const float gap = 8f;
        for (var i = 0; i < sections.Count; i++)
        {
            var id = sections[i].Id;
            buttons[i].Size = new Vector2(buttonW, 24);
            var summary = HeaderLabel("", rowW - buttonW - gap);
            summary.Size = new Vector2(rowW - buttonW - gap, 24);
            _summaryLabels[id] = summary;
            var row = new HorizontalListNode { Size = new Vector2(rowW, 28), ItemSpacing = gap };
            row.AddNode(buttons[i]);
            row.AddNode(summary);
            AddSettingsNode(OverviewKey, row, id == SettingsPageView.Chat ? NodeKind.LiveGenOnly : NodeKind.Always);
        }
    }

    private void BuildSettingsPageHeader(float w)
    {
        const float gap = 4f;
        var back = Button(Loc.S("Back"), 80, ShowSettingsBack);
        var previous = _settingsPreviousButton = Button(Loc.S("Previous"), 90, () => ShowSettingsNeighbor(-1));
        var next = _settingsNextButton = Button(Loc.S("Next"), 90, () => ShowSettingsNeighbor(1));
        var titleW = Math.Max(40f, w - back.Width - previous.Width - next.Width - 3 * gap);
        _settingsPageTitle = HeaderLabel("", titleW);
        _settingsPageTitle.Size = new Vector2(titleW, 24);
        _settingsPageTitle.FontSize = 14;

        _settingsPageHeader = new HorizontalListNode
        {
            Position = _topContentPos,
            Size = new Vector2(w, PageHeaderHeight),
            ItemSpacing = gap,
            IsVisible = false,
        };
        _settingsPageHeader.AddNode(back);
        _settingsPageHeader.AddNode(_settingsPageTitle);
        _settingsPageHeader.AddNode(previous);
        _settingsPageHeader.AddNode(next);
    }

    // ── Section pages ────────────────────────────────────────────────────────

    private void BuildDialoguePage(float w)
    {
        const string page = SettingsPageView.Dialogue;
        _settingsDialogueCheck = Check(Loc.S("Voice dialogue"), w, _config.VoiceDialogue, SetVoiceDialogue);
        _settingsBattleCheck = Check(Loc.S("Voice battle dialogue"), w, _config.VoiceBattleDialogue, SetVoiceBattleDialogue);
        AddSettingsNode(page, _settingsDialogueCheck);
        AddSettingsNode(page, _settingsBattleCheck);
        AddSettingsNode(page, Check(Loc.S("Cancel voice on text advance"), w, _config.CancelSpeechOnTextAdvance,
            v => { _config.CancelSpeechOnTextAdvance = v; _config.Save(); }));
        AddSettingsNode(page, Check(Loc.S("Auto-advance dialogue after speech completes"), w,
            _config.AutoAdvanceTextAfterSpeechCompleted,
            v => { _config.AutoAdvanceTextAfterSpeechCompleted = v; _config.Save(); }));

        _voicePlayerCutsceneCheck = Check(Loc.S("Voice player choices in cutscenes"), w, _config.VoicePlayerChoicesCutscene,
            v => { _config.VoicePlayerChoicesCutscene = v; _config.Save(); });
        _voicePlayerChoicesCheck = Check(Loc.S("Voice player choices outside cutscenes"), w, _config.VoicePlayerChoices,
            v => { _config.VoicePlayerChoices = v; _config.Save(); });
        _voiceRetainersCheck = Check(Loc.S("Voice retainer dialogue"), w, _config.VoiceRetainers,
            v => { _config.VoiceRetainers = v; _config.Save(); });
        _voiceBattleQueuedCheck = Check(Loc.S("Queue battle dialogue"), w, _config.VoiceBattleDialogQueued,
            v => { _config.VoiceBattleDialogQueued = v; _config.Save(); });
        AddSettingsNode(page, _voicePlayerCutsceneCheck);
        AddSettingsNode(page, _voicePlayerChoicesCheck);
        AddSettingsNode(page, _voiceRetainersCheck);
        AddSettingsNode(page, _voiceBattleQueuedCheck);

        AddSettingsNode(page, Check(Loc.S("Join sentences split across dialogue boxes"), w, _config.JoinSplitSentences,
            v => { _config.JoinSplitSentences = v; _config.Save(); }));
        AddSettingsNode(page, Label(
            Loc.S("When a box ends mid-sentence, the rest of the sentence is read along with it and skipped in the next box."), w));

        _hideUiCheck = Check(Loc.S("Hide UI in cutscenes"), w, _config.HideUiInCutscenes,
            v => { _config.HideUiInCutscenes = v; _config.Save(); });
        _showExtraOptionsCheck = Check(Loc.S("Show Play/Pause, Stop and Mute buttons in dialogue"), w,
            _config.ShowExtraOptionsInDialogue,
            v => { _config.ShowExtraOptionsInDialogue = v; _config.Save(); });
        // Shared by both engines; without live generation it has nothing to stream.
        _atStreamingCheck = Check(Loc.S("Streaming generation (play audio before full text is generated)"), w,
            _config.StreamingGeneration,
            v => { _config.StreamingGeneration = v; _config.Save(); });
        AddSettingsNode(page, _hideUiCheck);
        AddSettingsNode(page, _showExtraOptionsCheck);
        AddSettingsNode(page, _atStreamingCheck);
    }

    private void BuildBubblesPage(float w)
    {
        const string page = SettingsPageView.Bubbles;
        _settingsBubbleCheck = Check(Loc.S("Voice NPC bubbles"), w, _config.VoiceBubble, SetVoiceBubble);
        AddSettingsNode(page, _settingsBubbleCheck);
        _voiceBubblesInCityCheck = Check(Loc.S("Voice bubbles in cities"), w, _config.VoiceBubblesInCity,
            v => { _config.VoiceBubblesInCity = v; _config.Save(); });
        _voiceSourceCamCheck = Check(Loc.S("Use camera as 3D sound source"), w, _config.VoiceSourceCam,
            v => { _config.VoiceSourceCam = v; _config.Save(); });
        AddSettingsNode(page, _voiceBubblesInCityCheck);
        AddSettingsNode(page, _voiceSourceCamCheck);
    }

    private void BuildChatPage(float w)
    {
        const string page = SettingsPageView.Chat;
        _voiceChatCheck = Check(Loc.S("Voice chat"), w, _config.VoiceChat, SetVoiceChat);
        _chatApiKeyInput = Input(Loc.S("Detect Language API key (detectlanguage.com)"), w, 32,
            _config.VoiceChatLanguageAPIKey,
            v => { _config.VoiceChatLanguageAPIKey = v; _config.Save(); });
        AddSettingsNode(page, _voiceChatCheck);
        AddSettingsNode(page, _chatApiKeyInput);

        (string Key, bool On, Action<bool> Set)[] channels =
        [
            ("Voice your own chat", _config.VoiceChatPlayer, v => _config.VoiceChatPlayer = v),
            ("Voice Say", _config.VoiceChatSay, v => _config.VoiceChatSay = v),
            ("Voice Yell", _config.VoiceChatYell, v => _config.VoiceChatYell = v),
            ("Voice Shout", _config.VoiceChatShout, v => _config.VoiceChatShout = v),
            ("Voice Free Company", _config.VoiceChatFreeCompany, v => _config.VoiceChatFreeCompany = v),
            ("Voice Tell", _config.VoiceChatTell, v => _config.VoiceChatTell = v),
            ("Voice Party", _config.VoiceChatParty, v => _config.VoiceChatParty = v),
            ("Voice Alliance", _config.VoiceChatAlliance, v => _config.VoiceChatAlliance = v),
            ("Voice Novice Network", _config.VoiceChatNoviceNetwork, v => _config.VoiceChatNoviceNetwork = v),
            ("Voice linkshells", _config.VoiceChatLinkshell, v => _config.VoiceChatLinkshell = v),
            ("Voice cross-world linkshells", _config.VoiceChatCrossLinkshell, v => _config.VoiceChatCrossLinkshell = v),
        ];

        const float spacing = 4f;
        var rowW = w - ScrollbarWidth;
        var probe = new CheckboxNode { Size = new Vector2(100, 24) };
        var widths = channels.Select(c => probe.Label.GetTextDrawSize(Loc.S(c.Key)).X).ToList();
        // Measuring only, never attached.
        probe.Dispose();
        var columns = SettingsPageView.ChannelColumns(widths, rowW, CheckboxChrome, spacing);
        var columnW = (rowW - spacing * (columns - 1)) / columns;

        HorizontalListNode? row = null;
        for (var i = 0; i < channels.Length; i++)
        {
            if (i % columns == 0)
            {
                row = new HorizontalListNode { Size = new Vector2(rowW, 24), ItemSpacing = spacing };
                AddSettingsNode(page, row);
            }
            var set = channels[i].Set;
            var check = Check(Loc.S(channels[i].Key), columnW, channels[i].On, v => { set(v); _config.Save(); });
            check.Width = columnW;
            _chatChannelChecks.Add(check);
            row!.AddNode(check);
        }
    }

    private void BuildThreeDPage(float w)
    {
        const string page = SettingsPageView.ThreeD;
        _voiceDialogueIn3DCheck = Check(Loc.S("Voice dialogue in 3D space"), w, _config.VoiceDialogueIn3D,
            v => { _config.VoiceDialogueIn3D = v; _config.Save(); });
        _voiceChatIn3DCheck = Check(Loc.S("Voice chat in 3D space"), w, _config.VoiceChatIn3D,
            v => { _config.VoiceChatIn3D = v; _config.Save(); });
        AddSettingsNode(page, _voiceDialogueIn3DCheck);
        AddSettingsNode(page, _voiceChatIn3DCheck, NodeKind.LiveGenOnly);

        const float gap = 8f;
        var rowW = w - ScrollbarWidth;
        var labelText = Loc.S("Audible range");
        var label = Label(labelText, 100);
        var labelW = label.GetTextDrawSize(labelText).X + gap;
        label.Size = new Vector2(labelW, 20);
        _threeDRangeSlider = Slider(rowW - labelW - gap, _config.Voice3DAudibleRange,
            v => { _config.Voice3DAudibleRange = v; _config.Save(); _audioPlayback.Update3DFactors(v); });
        var row = new HorizontalListNode { Size = new Vector2(rowW, 24), ItemSpacing = gap };
        row.AddNode(label);
        row.AddNode(_threeDRangeSlider);
        AddSettingsNode(page, row);
    }

    private void BuildTextPage(float w)
    {
        const string page = SettingsPageView.Text;
        AddSettingsNode(page, Check(Loc.S("Remove stutters"), w, _config.RemoveStutters,
            v => { _config.RemoveStutters = v; _config.Save(); }));
        _removePunctuationCheck = Check(Loc.S("Remove punctuation (may reduce speech hallucinations)"), w,
            _config.RemovePunctuation,
            v => { _config.RemovePunctuation = v; _config.Save(); });
        AddSettingsNode(page, _removePunctuationCheck);
        AddSettingsNode(page, Button(Loc.S(SettingsPageView.TitleKeyOf(SettingsPageView.Pronunciation)), 160,
            () => ShowSettingsPage(SettingsPageView.Pronunciation)), NodeKind.LiveGenOnly);
    }

    private void BuildStoragePage(float w)
    {
        const string page = SettingsPageView.Storage;
        _localPathInput = Input(Loc.S("Local audio directory path"), w, 260, _config.LocalSaveLocation,
            v => { _config.LocalSaveLocation = v; _config.Save(); });
        AddSettingsNode(page, _localPathInput);
        AddSettingsNode(page, Check(Loc.S("Search for audio locally before generating"), w,
            _config.LoadFromLocalFirst, v => { _config.LoadFromLocalFirst = v; _config.Save(); }));
        AddSettingsNode(page, Check(Loc.S("Save generated audio locally"), w, _config.SaveToLocal,
            v => { _config.SaveToLocal = v; _config.Save(); }));
        // Same value as the first-time wizard offers: existing users never see that wizard again.
        AddSettingsNode(page, Check(Loc.S("Help complete the community dialogue database"), w,
            _config.ShareLinesWithCommunityDb,
            v => { _config.ShareLinesWithCommunityDb = v; _config.Save(); }));
        AddSettingsNode(page, Label(
            Loc.S("Sends the dialogue line, its language and the NPC. Never your character name."), w));
        _autoAliasCheck = Check(Loc.S("Auto-generate shareable alias variants for player-name dialog"), w,
            _config.AutoGenerateShareableAliases,
            v => { _config.AutoGenerateShareableAliases = v; _config.Save(); });
        AddSettingsNode(page, _autoAliasCheck, NodeKind.DevOnly);

        AddSettingsNode(page, Separator(w));
        AddSettingsNode(page, Label(Loc.S("Google Drive"), w));
        AddSettingsNode(page, Check(Loc.S("Send dialogue lines to Ren Nagasaki's share for a voice line database"), w,
            _config.GoogleDriveRequestVoiceLine,
            v =>
            {
                _config.GoogleDriveRequestVoiceLine = v;
                _config.Save();
                if (v) _ = _googleDrive.CreateDriveServicePkceAsync();
            }));
        _gdUploadCheck = Check(Loc.S("Upload to Google Drive (requires local save)"), w, _config.GoogleDriveUpload,
            v => { _config.GoogleDriveUpload = v; _config.Save(); });
        _gdDownloadCheck = Check(Loc.S("Download from Google Drive share"), w, _config.GoogleDriveDownload,
            v => { _config.GoogleDriveDownload = v; _config.Save(); });
        _gdDownloadPeriodicCheck = Check(Loc.S("Download periodically (every 60 min, new files only)"), w,
            _config.GoogleDriveDownloadPeriodically,
            v => { _config.GoogleDriveDownloadPeriodically = v; _config.Save(); });
        _gdShareLinkInput = Input(Loc.S("Google Drive share link"), w, 260, _config.GoogleDriveShareLink,
            v => { _config.GoogleDriveShareLink = v; _config.Save(); });
        _gdDownloadNowButton = Button(Loc.S("Download now"), 120, () =>
            _googleDrive.DownloadFolder(_config.LocalSaveLocation, _config.GoogleDriveShareLink));
        AddSettingsNode(page, _gdUploadCheck);
        AddSettingsNode(page, _gdDownloadCheck);
        AddSettingsNode(page, _gdDownloadPeriodicCheck);
        AddSettingsNode(page, _gdShareLinkInput);
        AddSettingsNode(page, _gdDownloadNowButton);

        BuildLongLineCacheSection(page, w);
        AddSettingsNode(page, Separator(w));
        AddSettingsNode(page, Label(Loc.S("Audio package"), w));
        BuildAudioPackageSection(page, w);
    }

    private void BuildResetPage(float w)
    {
        const string page = SettingsPageView.Reset;
        var innerW = w - ScrollbarWidth;
        var halfW = (innerW - 4) / 2;

        _resetTarget = SettingsPageView.ResetTarget.Npcs;
        _pendingResetTarget = -1;
        _resetConfirm.Disarm();
        _wipeConfirm.Disarm();
        _resetTargetLabels = SettingsPageView.ResetTargetLabelKeys.Select(Loc.S).ToArray();
        var dropDown = _resetTargetDropDown = new StringDropDownNode
        {
            Size = new Vector2(halfW, 28),
            Options = new List<string>(_resetTargetLabels),
        };
        _dropDowns.Register(this, DropDownNames.ResetTarget, dropDown);
        dropDown.SelectedOption = _resetTargetLabels[(int)_resetTarget];
        dropDown.LabelNode.String = _resetTargetLabels[(int)_resetTarget];
        // Reading the dropdown inside its own callback crashes; the pick is applied next frame.
        dropDown.OnOptionSelected = selected => _pendingResetTarget = Array.IndexOf(_resetTargetLabels, selected);

        _resetMappingButton = Button(Loc.S("Reset mapping"), halfW, OnResetMappingClick);
        _resetMappingButton.Size = new Vector2(halfW, 24);
        var resetRow = new HorizontalListNode { Size = new Vector2(innerW, 28), ItemSpacing = 4 };
        resetRow.AddNode(dropDown);
        resetRow.AddNode(_resetMappingButton);
        AddSettingsNode(page, resetRow);

        // Off-thread: SetBackendType re-pulls the voice list over HTTP and blocks until it answers or times out.
        _atReloadVoicesButton = Button(Loc.S("Reload voices"), halfW, () => Task.Run(() =>
        {
            _backend.SetBackendType(_config.BackendSelection);
            _backend.NotifyCharacterMapped();
        }));
        _atReloadVoicesButton.Size = new Vector2(halfW, 24);
        var reloadVoicesRow = new HorizontalListNode { Size = new Vector2(innerW, 28), ItemSpacing = 4 };
        reloadVoicesRow.AddNode(_atReloadVoicesButton);
        AddSettingsNode(page, reloadVoicesRow);

        _reloadRemoteButton = Button(Loc.S("Reload remote mappings"), halfW,
            () => _jsonData.Reload(_clientState.ClientLanguage));
        _reloadRemoteButton.Size = new Vector2(halfW, 24);
        var reloadRemoteRow = new HorizontalListNode { Size = new Vector2(innerW, 28), ItemSpacing = 4 };
        reloadRemoteRow.AddNode(_reloadRemoteButton);
        AddSettingsNode(page, reloadRemoteRow, NodeKind.DevOnly);

        _wipeAllButton = Button(Loc.S("Wipe database & local audio"), innerW, OnWipeAllClick);
        _wipeAllButton.Size = new Vector2(innerW, 28);
        AddSettingsNode(page, _wipeAllButton);
    }

    private void OnResetMappingClick()
    {
        if (_clearRunning || _resetMappingButton == null) return;
        if (_resetConfirm.Press() == ResetConfirm.Outcome.Arm)
        {
            _resetMappingButton.String = Loc.S("Confirm reset!");
            return;
        }
        var target = _resetTarget;
        RunBulkClear(_resetMappingButton, Loc.S("Reset mapping"),
            () => SettingsPageView.EntriesFor(target, _npcData.MappedNpcs, _npcData.MappedPlayers));
    }

    private void OnWipeAllClick()
    {
        if (_wipeRunning || _wipeAllButton == null) return;
        if (_wipeConfirm.Press() == ResetConfirm.Outcome.Arm)
        {
            _wipeAllButton.String = Loc.S("Confirm wipe everything!");
            return;
        }
        _wipeRunning = true;
        _wipeAllButton.String = Loc.S("Wiping...");
        _audioPlayback.ClearQueue();

        Task.Run(() =>
        {
            try
            {
                Thread.Sleep(100); // let BASS release file handles
                var deleted = _audioFiles.RemoveAllSavedFiles(_config.LocalSaveLocation);
                _db.WipeAll();
                _wipeDeletedCount = deleted;
            }
            catch (Exception ex)
            {
                _log.Error(nameof(OnWipeAllClick), $"Wipe failed: {ex}", new EKEventId(0, TextSource.None));
            }
            finally
            {
                _wipeCompleted = true;
            }
        });
    }

    private void BuildDeveloperPage(float w) => AddDeveloperModeCheckbox(SettingsPageView.Developer, w);
}
