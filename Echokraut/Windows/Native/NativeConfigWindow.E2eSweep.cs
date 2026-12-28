using Echokraut.Enums;
using Echokraut.Services;
using System.Linq;
using Echokraut.Helper.Functional;
using Echokraut.Windows.E2eUi;
using Echotools.Logging.Enums;
using KamiToolKit.UI.Nodes.Components;

namespace Echokraut.Windows.Native;

/// <summary>
/// The main window's side-effect-free steps for the E2E stage <c>ui</c> (plan docs/plans/ingame-e2e.md › B5):
/// every tab (what a tab click does: radio visual + the tab's own callback), Home's two tab-switching buttons, every
/// Settings page (the pronunciation drill-down included) and its Back/previous/next, the Characters and Voices levels
/// (<c>.CharactersE2e.cs</c>, <c>.VoicesE2e.cs</c>), the dropdowns opened and closed without a pick, end/start of the Home
/// panel and of the recycled lists (Voices, pronunciation, one per log source) and the first log entry's full text. No step changes a setting; sliders and buttons are controls (plan › C1), which
/// only the stage's parts use.
/// </summary>
public sealed unsafe partial class NativeConfigWindow : IE2eSweepable
{
    /// <summary>Scrolls the Engine tab (Backend panel) to its end / start (a view state, like the Advanced fold).</summary>
    public const string EngineScrollEndStep = "scroll:engine:end";
    public const string EngineScrollStartStep = "scroll:engine:start";

    /// <summary>Selects the Engine top tab (the Backend panel).</summary>
    public const string EngineTabStep = "tab:engine";

    public const string HomeTabStep = "tab:home";
    public const string CharactersTabStep = "tab:characters";
    public const string VoicesTabStep = "tab:voices";
    public const string SettingsTabStep = "tab:settings";
    public const string DeveloperTabStep = "tab:developer";

    /// <summary>Selects the Developer tab and one log source's sub-tab.</summary>
    public static string DeveloperSourceTabStep(TextSource source) => $"{DeveloperTabStep}/{source}";

    /// <summary>The Home panel scrolled to its end / start.</summary>
    public static readonly string HomeScrollEndStep = E2eSweepSteps.ListEndStep("home");
    public static readonly string HomeScrollStartStep = E2eSweepSteps.ListStartStep("home");

    /// <summary>Home's "Engine settings" and "Details in Settings": they only switch tabs.</summary>
    public const string HomeEngineSettingsStep = "button:home:engine-settings";
    public const string HomeSettingsDetailsStep = "button:home:settings-details";

    /// <summary>Opens the first visible log entry of the Developer tab in the full-text popup.</summary>
    public static readonly string OpenFirstLogStep = E2eSweepSteps.TextOpenFirstStep("developer");

    /// <summary>
    /// Buttons: a Button control each (enabled state) and a guarded action of the same name that clicks it, refused
    /// while the button is not shown or disabled. Never swept: each opens a window or starts/stops the engine.
    /// </summary>
    public const string HomeStartStopControl = "button:home:start-stop";
    public const string HomeEditCharacterControl = "button:home:edit-character";
    public const string DeveloperGameDataToolsControl = "button:developer:game-data-tools";
    public const string DeveloperGvCharactersControl = "button:developer:gv-characters";
    /// <summary>The Engine tab's Local / Remote mode buttons (part <c>ui:host-platform</c>; Remote's state shows a locked switcher).</summary>
    public const string EngineModeLocalControl = "button:engine:mode-local";
    public const string EngineModeRemoteControl = "button:engine:mode-remote";

    /// <summary>Characters list: the recycled list (control + end/start steps) and its two filter dropdowns (open/close).</summary>
    public const string CharactersListName = "characters";
    public const string CharactersShowDropDown = DropDownNames.CharactersShow;
    public const string CharactersQuestsDropDown = DropDownNames.CharactersQuests;

    /// <summary>Opens the first listed character's page; refused while the list has no row.</summary>
    public const string CharacterPageStep = "page:characters/page";

    /// <summary>Character page header and view states (each opens the first row's page when the list is shown).</summary>
    public const string CharacterBackStep = "button:characters:back";
    public const string CharacterPreviousStep = "button:characters:previous";
    public const string CharacterNextStep = "button:characters:next";
    public const string CharacterToggleFirstGroupStep = "group:characters:toggle-first";
    public const string CharacterAdvancedStep = "section:characters:advanced";

    /// <summary>The page's clip list and the full text of its first visible clip.</summary>
    public const string CharacterClipsListName = "clips";
    public static readonly string CharacterClipsOpenFirstStep = E2eSweepSteps.TextOpenFirstStep(CharacterClipsListName);

    /// <summary>Controls: the list filters (view states), the search, the footer button (state only).</summary>
    public const string CharactersShowControl = "characters-show";
    public const string CharactersQuestsControl = "characters-quests";
    public const string CharactersSearchControl = "characters-search";
    public const string CharactersGenerateAllControl = "button:characters:generate-all";

    /// <summary>Read-only controls of the page fields (they write at once; changes go through the set actions).</summary>
    public const string CharacterVoiceControl = "character-voice";
    public const string CharacterRaceControl = "character-race";
    public const string CharacterGenderControl = "character-gender";
    public const string CharacterVolumeControl = "character-volume";
    public const string CharacterEnabledControl = "character-enabled";

    /// <summary>
    /// Read-only controls of the two generation progress bars, <c>&lt;count text&gt;|&lt;action text&gt;</c>; no value while
    /// the bar was not written yet (other level shown, filter just changed). The count moves only after a batch ended.
    /// </summary>
    public const string CharactersProgressControl = "characters-progress";
    public const string CharacterPageProgressControl = "character-page-progress";

    /// <summary>
    /// <c>expect:home:dialogue:on|off</c>: runs nothing, accepted only while Home is shown and its Dialogue checkbox
    /// shows that value (the probe has no checkbox control; a toggle command must flip the shown box).
    /// </summary>
    public const string HomeDialogueExpectPrefix = "expect:home:dialogue";
    public static string HomeDialogueExpectStep(bool on) => $"{HomeDialogueExpectPrefix}:{(on ? "on" : "off")}";

    public const string NoneModeHint =
        "No live generation. Echokraut plays the audio files from the folder set in Settings > Storage and sharing.";

    /// <summary>Scrolls the shown Settings page (or the overview) to its end / start.</summary>
    public const string ScrollSettingsEndStep = "scroll:settings:end";
    public const string ScrollSettingsStartStep = "scroll:settings:start";

    /// <summary>Opens a Settings page (ids of <see cref="SettingsPageView.OverviewSections"/> and the drill-downs).</summary>
    public static string SettingsPageStep(string id) => $"page:settings/{id}";

    /// <summary>The pronunciation list (drill-down of Text, live generation only).</summary>
    public static readonly string PronunciationPageStep = SettingsPageStep(SettingsPageView.Pronunciation);

    /// <summary>Next / previous of a section page (refused on the overview and on a drill-down) and Back of any page
    /// (refused on the overview).</summary>
    public const string SettingsNextStep = "page:settings/next";
    public const string SettingsPrevStep = "page:settings/prev";
    public const string SettingsBackStep = "page:settings/back";

    /// <summary>Control names: the one 3D range slider and the reset target pick (a view state).</summary>
    public const string ThreeDRangeControl = "3d-range";
    public const string ResetTargetControl = "reset-target";

    /// <summary>Voices list: the recycled list (control + end/start steps) and its search field (control).</summary>
    public const string VoicesListName = "voices";
    public const string VoiceSearchControl = "voice-search";

    /// <summary>Opens the first listed voice's page; refused while the list has no row.</summary>
    public const string VoicePageStep = "page:voices/page";

    /// <summary>Voice page header (each opens the first listed voice's page when no page is shown; refused without a voice).</summary>
    public const string VoiceBackStep = "button:voices:back";
    public const string VoicePreviousStep = "button:voices:previous";
    public const string VoiceNextStep = "button:voices:next";

    /// <summary>The list's "Voice sources" button, the sources page's Back and both of its panels scrolled to their end / start.</summary>
    public const string VoiceSourcesStep = "button:voices:sources";
    public const string VoiceSourcesBackStep = "button:voice-sources:back";
    public const string VoiceSourcesScrollEndStep = "scroll:voice-sources:end";
    public const string VoiceSourcesScrollStartStep = "scroll:voice-sources:start";

    /// <summary>Read-only controls of the voice page fields (they write at once; changes go through the set action).</summary>
    public const string VoicePageHeaderControl = "voice-page-header";
    public const string VoicePagePositionControl = "voice-page-position";
    public const string VoicePageKeyControl = "voice-page-key";
    public const string VoicePageEnabledControl = "voice-page-enabled";
    public const string VoicePageRandomControl = "voice-page-random";
    public const string VoicePageNarratorControl = "voice-page-narrator";
    public const string VoicePageAdultControl = "voice-page-adult";
    public const string VoicePageChildControl = "voice-page-child";
    public const string VoicePageElderControl = "voice-page-elder";
    public const string VoicePageAllRacesControl = "voice-page-all-races";
    public const string VoicePageNoteControl = "voice-page-note";
    public const string VoicePageVolumeControl = "voice-page-volume";
    public const string VoicePageGendersControl = "voice-page-genders";
    public const string VoicePageRacesControl = "voice-page-races";

    /// <summary>The "Play voice sample" buttons of the voice page and the character page (state only, never clicked).</summary>
    public const string VoiceSampleControl = "button:voices:sample";
    public const string CharacterSampleControl = "button:characters:sample";

    /// <summary>The voice pack's Download button (asks first when the engine voice folder has files) and the popup's confirm.</summary>
    public const string VoicePackDownloadStep = "action:voice-pack-download";
    public const string VoicePackConfirmStep = "action:voice-pack-confirm";

    /// <summary>Internal name of the Engine tab's "Switch from AllTalk to EchokrauTTS?" popup (closing it = Cancel).</summary>
    public const string EngineSwitchConfirmId = "EKEngineSwitchConfirm";

    /// <summary>Internal name of the voice pack's "Replace the voices?" popup (closing it = Cancel).</summary>
    public const string VoicePackConfirmId = "EKVoicePackConfirm";

    /// <summary>Settings › Storage and sharing › Audio package: the path field and the Export / Import buttons (each starts a job).</summary>
    public const string PackagePathField = "package-path";
    public const string PackageExportStep = "action:package-export";
    public const string PackageImportStep = "action:package-import";
    internal const string PackageExportControl = "package-export";
    internal const string PackageImportControl = "package-import";
    /// <summary>Probe <c>Controls</c>: "Discard cached long lines" (enabled state only; never clicked, it deletes data).</summary>
    internal const string LongLineDiscardControl = "long-line-discard";

    /// <summary>Dropdown name of the OmniVoice diffusion steps (steps <c>dropdown:omnivoice-steps:open/close</c>).</summary>
    public const string OmniVoiceStepsDropDown = DropDownNames.OmniVoiceSteps;

    E2eSweepSteps IE2eSweepable.SweepSteps()
    {
        var steps = new E2eSweepSteps();
        var liveGen = _config.HasLiveGeneration;
        var dev = DeveloperModeView.ShowsDevControls(_config);
        var tabs = DeveloperModeView.MainTabs(liveGen, dev);
        bool HasTab(int index) => tabs.Any(t => t.Index == index);

        AddHomeSweep(steps);
        AddCharactersSweep(steps);

        steps.Add(SettingsTabStep, () => SelectTop(DeveloperModeView.SettingsTab));
        foreach (var (id, _) in SettingsPageView.OverviewSections(liveGen))
            AddSettingsPageStep(steps, id);
        if (liveGen) AddSettingsPageStep(steps, SettingsPageView.Pronunciation);
        steps.GuardedAction(SettingsNextStep, () => OnShownSectionPage(() => ShowSettingsNeighbor(1)));
        steps.GuardedAction(SettingsPrevStep, () => OnShownSectionPage(() => ShowSettingsNeighbor(-1)));
        steps.GuardedAction(SettingsBackStep, () => OnShownSettingsPage(ShowSettingsBack));
        steps.Add(ScrollSettingsEndStep, () => ScrollShownSettingsPanel(int.MaxValue));
        steps.Add(ScrollSettingsStartStep, () => ScrollShownSettingsPanel(0));
        // Sliders save at once; the stage's controls part (plan › C1) moves them and puts the original back.
        steps.Slide("global-volume", _globalVolumeSlider)
            .Slide(ThreeDRangeControl, _threeDRangeSlider);
        steps.Pick(ResetTargetControl, _resetTargetDropDown);
        steps.DropDownCase(DropDownNames.ResetTarget, _resetTargetDropDown, () => ShowSettingsPageForSweep(SettingsPageView.Reset),
            SettingsPageSwitches());
        if (liveGen) AddPhoneticsSweep(steps);

        steps.Add(EngineTabStep, () => SelectTop(DeveloperModeView.BackendTab));
        if (EngineChoiceView.SelectorShown(_config.BackendSelection))
            steps.DropDownCase(DropDownNames.Backend, _backendDropDown, ShowEngineTabForSweep, TopTabSwitch(),
                DropDownSwitch.Of(DropDownSwitchIds.OpenAtHome, () => OpenAt(DeveloperModeView.HomeTab, false)));
        else
            steps.SkipDropDown(DropDownNames.Backend, _backendDropDown, "only EchokrauTTS is offered");
        // View states, no setting: the stage opens the Advanced fold to read it and closes it again.
        if (_ekLocalNodes is { } ekLocal)
            steps.Add(NativeEchokrauTtsBuilder.LocalInstanceNodes.AdvancedOpenStep,
                ekLocal.FoldStep(true, EkLocalBlockShown, ApplyEkLocalLayoutNow));
        var backendPanel = _backendPanel;
        if (backendPanel != null) steps.Add(EngineScrollEndStep, () => backendPanel.ScrollPosition = int.MaxValue);
        // Only the dropdowns the engine shows get a case: opening a hidden one would draw its list over the panel.
        _ekLocalNodes?.AddSweepCases(steps, _config, ShowEkLocalForSweep, ApplyEkLocalLayoutNow, TopTabSwitch());
        if (backendPanel != null) steps.Add(EngineScrollStartStep, () => backendPanel.ScrollPosition = 0);
        if (_ekLocalNodes is { } ekLocalBack)
            steps.Add(NativeEchokrauTtsBuilder.LocalInstanceNodes.AdvancedCloseStep,
                ekLocalBack.FoldStep(false, EkLocalBlockShown, ApplyEkLocalLayoutNow));
        AddEngineChoiceActions(steps);
        AddClickableButton(steps, EngineModeLocalControl, _modeLocalBtn, () => OnModeClick(AlltalkInstanceType.Local));
        AddClickableButton(steps, EngineModeRemoteControl, _modeRemoteBtn, () => OnModeClick(AlltalkInstanceType.Remote));
        AddWrapperActions(steps);
        AddAudioPackageControls(steps);

        if (HasTab(DeveloperModeView.VoicesTab)) AddVoicesSweep(steps);
        if (!HasTab(DeveloperModeView.DeveloperTab)) return steps;
        steps.Add(DeveloperTabStep, () => SelectTop(DeveloperModeView.DeveloperTab));
        AddClickableButton(steps, DeveloperGameDataToolsControl, _gameDataToolsButton, OnGameDataToolsClick);
        AddClickableButton(steps, DeveloperGvCharactersControl, _developerGvCharactersButton, _openGameVoiceCharacters);
        for (var i = 0; i < LogTabs.Length; i++)
        {
            if (LogTabs[i].LiveOnly && !liveGen) continue;
            var index = i;
            steps.Add(DeveloperSourceTabStep(LogTabs[i].Source), () =>
            {
                SelectTop(DeveloperModeView.DeveloperTab);
                _logsTabBar?.SelectTab(LogTabLabel(index));
                ShowLogPanel(index);
            });
            AddLogsSweep(steps, i);
        }
        return steps;
    }

    private void AddHomeSweep(E2eSweepSteps steps)
    {
        steps.Add(HomeTabStep, () => SelectTop(DeveloperModeView.HomeTab));
        steps.Add(HomeEngineSettingsStep, () => SelectTop(DeveloperModeView.BackendTab));
        steps.Add(HomeSettingsDetailsStep, ShowSettingsOverview);
        var homePanel = _homePanel;
        if (homePanel != null)
        {
            steps.Add(HomeScrollEndStep, () => homePanel.ScrollPosition = int.MaxValue);
            steps.Add(HomeScrollStartStep, () => homePanel.ScrollPosition = 0);
        }
        AddClickableButton(steps, HomeStartStopControl, _homeStartStopButton, OnHomeStartStopClick);
        AddClickableButton(steps, HomeEditCharacterControl, _homeEditButton, OnHomeEditCharacterClick);
        steps.GuardedCommand(HomeDialogueExpectPrefix, value =>
            _activeTopTab == DeveloperModeView.HomeTab && _homeDialogueCheck != null
            && value == (_homeDialogueCheck.IsChecked ? "on" : "off"));
    }

    /// <summary>
    /// The Characters tab: every step selects the tab and the level it needs first, so the sweep can run them in any
    /// order. Page steps refuse while no page can be shown (empty list).
    /// </summary>
    private void AddCharactersSweep(E2eSweepSteps steps)
    {
        steps.Add(CharactersTabStep, SelectCharactersTab);
        steps.List(CharactersListName, CharactersListScroll());
        steps.DropDownCase(CharactersShowDropDown, _charShowDropDown, ShowCharactersLevelForSweep, CharacterListSwitches());
        steps.DropDownCase(CharactersQuestsDropDown, _charQuestsDropDown, ShowCharactersLevelForSweep, CharacterListSwitches());
        steps.Guarded(CharacterPageStep, ShowCharacterPageForSweep);
        steps.DropDownCase(DropDownNames.PageVoice, _pageVoiceDropDown, ShowCharacterPageForSweep, CharacterPageSwitches());
        steps.DropDownCase(DropDownNames.PageRace, _pageRaceDropDown, ShowAdvancedForSweep, CharacterAdvancedSwitches());
        steps.DropDownCase(DropDownNames.PageGender, _pageGenderDropDown, ShowAdvancedForSweep, CharacterAdvancedSwitches());
        steps.Guarded(CharacterBackStep, BackToCharactersForSweep);
        steps.Guarded(CharacterPreviousStep, PreviousCharacterForSweep);
        steps.Guarded(CharacterNextStep, NextCharacterForSweep);
        steps.Guarded(CharacterToggleFirstGroupStep, ToggleFirstGroupForSweep);
        steps.Guarded(CharacterAdvancedStep, ToggleAdvancedForSweep);
        steps.List(CharacterClipsListName, CharacterClipsScroll());
        steps.Guarded(CharacterClipsOpenFirstStep, OpenFirstClipTextForSweep);

        steps.Pick(CharactersShowControl, _charShowDropDown)
            .Pick(CharactersQuestsControl, _charQuestsDropDown)
            .Type(CharactersSearchControl, _charSearch)
            .Button(CharactersGenerateAllControl, _charGenerateButton)
            .Button(CharacterSampleControl, _charSample?.Node);
        steps.ReadOnly(CharacterVoiceControl, ShownVoice, PageVoiceEnabled)
            .ReadOnly(CharacterRaceControl, ShownRace, PageIdentityEnabled)
            .ReadOnly(CharacterGenderControl, ShownGender, PageIdentityEnabled)
            .ReadOnly(CharacterVolumeControl, ShownVolume, PageShown)
            .ReadOnly(CharacterEnabledControl, ShownEnabled, PageShown)
            .ReadOnly(CharactersProgressControl, () => ProgressText(_charProgressShown), () => _charProgressShown != null)
            .ReadOnly(CharacterPageProgressControl, () => ProgressText(_pageProgressShown), () => _pageProgressShown != null);

        steps.GuardedCommand(Services.OwnedWindowActions.EditCharacterPrefix, OpenCharacterByName);
        steps.GuardedCommand(Services.OwnedWindowActions.CharacterSetVoicePrefix, SetCharacterVoiceForStage);
        steps.GuardedCommand(Services.OwnedWindowActions.CharacterSetRacePrefix, SetCharacterRaceForStage);
        steps.GuardedCommand(Services.OwnedWindowActions.CharacterSetGenderPrefix, SetCharacterGenderForStage);
        steps.GuardedCommand(Services.OwnedWindowActions.CharacterSetVolumePrefix, SetCharacterVolumeForStage);
        steps.GuardedCommand(Services.OwnedWindowActions.CharacterDragVolumeNextPrefix, DragVolumeAndNextForStage);
        steps.GuardedAction(Services.OwnedWindowActions.CharactersGenerateAll, () => ClickWhileIdleForStage(_charGenerateButton, OnCharactersGenerateAllClick));
        steps.GuardedAction(Services.OwnedWindowActions.CharacterGenerateMissing, () => ClickWhileIdleForStage(_pageGenerateButton, OnPageGenerateClick));
        steps.GuardedAction(Services.OwnedWindowActions.CharactersGenerateStop, () => Batch.Running && ClickIfUsable(_charGenerateButton, OnCharactersGenerateAllClick));
        steps.GuardedAction(Services.OwnedWindowActions.CharacterDeleteSaved, () => ClickWhileIdleForStage(_pageDeleteButton, OnPageDeleteClick));
        steps.GuardedAction(Services.OwnedWindowActions.CharacterDeleteConfirm, () => AnswerOpenConfirm(_charConfirmWindow, c => c.RequestConfirm()));
        steps.GuardedAction(Services.OwnedWindowActions.CharacterDeleteCancel, () => AnswerOpenConfirm(_charConfirmWindow, c => c.RequestCancel()));
        steps.GuardedAction(Services.OwnedWindowActions.CharacterGameVoice, RunPageGameVoiceButton);
        steps.GuardedCommand(Services.OwnedWindowActions.ToolbarCharacterPrefix, OpenToolbarCharacterForStage);
    }

    private void AddSettingsPageStep(E2eSweepSteps steps, string id) =>
        steps.Guarded(SettingsPageStep(id), () => ShowSettingsPageForSweep(id));

    private bool ShowSettingsPageForSweep(string id)
    {
        SelectTop(DeveloperModeView.SettingsTab);
        ShowSettingsPage(id);
        return true;
    }

    private bool ShowEngineTabForSweep()
    {
        SelectTop(DeveloperModeView.BackendTab);
        return true;
    }

    /// <summary>Engine tab; the dropdown cases of the EchokrauTTS local block are declared only while it is shown.</summary>
    private bool ShowEkLocalForSweep()
    {
        SelectTop(DeveloperModeView.BackendTab);
        return _ekLocalNodes != null;
    }

    private bool EkLocalBlockShown() =>
        _config.BackendSelection == TTSBackends.EchokrauTTS && _config.ActiveInstanceType == AlltalkInstanceType.Local;

    /// <summary>Applies the EchokrauTTS blocks' visibility and re-flows the panel now, not next frame (E2E fold steps).</summary>
    private void ApplyEkLocalLayoutNow()
    {
        var isEk = _config.BackendSelection == TTSBackends.EchokrauTTS;
        var showEkLocal = EkLocalBlockShown();
        var showEkRemote = isEk && _config.ActiveInstanceType == AlltalkInstanceType.Remote;
        if (!UpdateEchokrauTtsSections(showEkLocal, showEkRemote, _batchMode.IsActive)) return;
        _collisionListStale = true;
        _backendPanel?.RecalculateLayout();
    }

    /// <summary>
    /// Clicks with a side effect, never swept: the engine selector's pick of EchokrauTTS (opens the switch confirm
    /// while AllTalk is current), the confirm's Confirm (closing the popup = Cancel) and the selected mode button's
    /// click (a no-op by rule).
    /// </summary>
    private void AddEngineChoiceActions(E2eSweepSteps steps)
    {
        steps.GuardedAction(Services.OwnedWindowActions.EngineRequestEchokrauTts, () => RequestEngine(TTSBackends.EchokrauTTS));
        steps.GuardedAction(Services.OwnedWindowActions.EngineSwitchConfirm, () => AnswerOpenConfirm(_engineSwitchConfirm, c => c.RequestConfirm()));
        steps.GuardedAction(Services.OwnedWindowActions.ModeClickSelected, () =>
        {
            var selected = _config.ActiveInstanceType switch
            {
                AlltalkInstanceType.Local => _modeLocalBtn,
                AlltalkInstanceType.Remote => _modeRemoteBtn,
                _ => _modeNoneBtn,
            };
            if (selected is not { IsVisible: true }) return false;
            selected.OnClick?.Invoke();
            return true;
        });
    }

    /// <summary>Every main window dropdown sits on a tab other than Home.</summary>
    private DropDownSwitch TopTabSwitch() => DropDownSwitch.Of(DropDownSwitchIds.TopTab, () => SelectTop(DeveloperModeView.HomeTab));

    private DropDownSwitch[] SettingsPageSwitches() =>
    [
        TopTabSwitch(),
        DropDownSwitch.Of(DropDownSwitchIds.SettingsNext, () => ShowSettingsNeighbor(1)),
        DropDownSwitch.Of(DropDownSwitchIds.SettingsBack, ShowSettingsBack),
    ];

    private static void AddClickableButton(E2eSweepSteps steps, string name, TextButtonNode? button, System.Action click)
    {
        steps.Button(name, button);
        steps.GuardedAction(name, () => ClickIfUsable(button, click));
    }

    /// <summary>Runs the button's handler; false (not run) while the button is not shown or dimmed.</summary>
    private static bool ClickIfUsable(TextButtonNode? button, System.Action click)
    {
        if (button is not { IsVisible: true } || !Echotools.UI.NodeState.IsEnabled(button)) return false;
        click();
        return true;
    }

    /// <summary>Answers an open question popup through its deferred click path; false while it is not open.</summary>
    private static bool AnswerOpenConfirm(NativeConfirmWindow? popup, System.Action<NativeConfirmWindow> answer)
    {
        if (popup is not { IsOpen: true }) return false;
        answer(popup);
        return true;
    }

    /// <summary>
    /// Clicks with a side effect, never swept: the wrapper button (check, then update; stage <c>wrapper-mixed</c>), the
    /// engine storage button (part <c>engine-uninstall</c>) and a pick per engine entry through the dropdown's own handler (the guard that refuses an engine the
    /// installed wrapper cannot run).
    /// </summary>
    private void AddWrapperActions(E2eSweepSteps steps)
    {
        if (_ekLocalNodes is not { } nodes) return;
        steps.Action(Services.OwnedWindowActions.WrapperUpdate, nodes.UpdateButton?.OnClick);
        // The button's own handler, so the E2E run goes the path of the click.
        steps.Action(Services.OwnedWindowActions.EngineStorageOpen, nodes.EngineStorageButton?.OnClick);
        steps.Button(EngineStorageButtonControl, nodes.EngineStorageButton);
        var pick = nodes.EngineDropDown?.OnOptionSelected;
        if (pick == null) return;
        foreach (var option in nodes.EngineOptions)
        {
            var label = option.Label;
            steps.Action(Services.OwnedWindowActions.EnginePick(option.Id), () => pick(label));
        }
    }

    /// <summary>Probe <c>Controls</c>: the voice pack Download/Stop button (enabled state).</summary>
    internal const string VoicePackButtonControl = "voice-pack-download";

    /// <summary>The Storage and sharing page's audio package: the language pick (a field the next Export reads) and the
    /// path; Export/Import only as actions, never swept: both start a job. The long-line discard button: state only.</summary>
    private void AddAudioPackageControls(E2eSweepSteps steps)
    {
        steps.Pick(DropDownNames.PackageLanguage, _pkgLanguageDropDown);
        steps.DropDownCase(DropDownNames.PackageLanguage, _pkgLanguageDropDown, () => ShowSettingsPageForSweep(SettingsPageView.Storage),
            SettingsPageSwitches());
        steps.Type(PackagePathField, _pkgPathInput);
        steps.Button(PackageExportControl, _pkgExportButton);
        steps.Button(PackageImportControl, _pkgImportButton);
        steps.Button(LongLineDiscardControl, _llDiscardButton);
        steps.Action(PackageExportStep, OnPackageExportClick);
        steps.Action(PackageImportStep, OnPackageImportClick);
    }

    /// <summary>Probe <c>Controls</c>: the "Engines and disk space..." button (enabled state; visible text in the snapshot).</summary>
    internal const string EngineStorageButtonControl = "engine-storage";

    /// <summary>Runs a page action after selecting the Settings tab; false (not run) on the overview.</summary>
    private bool OnShownSettingsPage(System.Action action)
    {
        SelectTop(DeveloperModeView.SettingsTab);
        if (_settingsPage == null) return false;
        action();
        return true;
    }

    /// <summary>Like <see cref="OnShownSettingsPage"/>, also false on a drill-down page (it has no previous/next).</summary>
    private bool OnShownSectionPage(System.Action action) =>
        !SettingsPageView.IsDrillDown(_settingsPage) && OnShownSettingsPage(action);

    private void ScrollShownSettingsPanel(int position)
    {
        if (ShownSettingsPanel() is { } panel) panel.ScrollPosition = position;
    }
}
