using System.Linq;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Windows.E2eUi;

namespace Echokraut.Windows.Native;

/// <summary>
/// The config window's side-effect-free steps for the E2E stage <c>ui</c> (plan docs/plans/ingame-e2e.md › B5):
/// every tab (what a tab click does: radio visual + the tab's own callback), every Settings page and its
/// Back/previous/next, the dropdowns opened and closed
/// without a pick, end/start of the recycled lists (Voices, Phonetics, one per log source) and the first log entry's
/// full text. No step changes a setting; the sliders are controls (plan › C1), which only the stage's controls part moves.
/// </summary>
public sealed unsafe partial class NativeConfigWindow : IE2eSweepable
{
    /// <summary>Scrolls the Backend tab to its end / start (a view state, like the section toggle).</summary>
    public const string ScrollEndStep = "scroll:backend:end";
    public const string ScrollStartStep = "scroll:backend:start";

    /// <summary>Selects the Backend top tab.</summary>
    public const string BackendTabStep = "tab:backend";
    public const string NoneModeHint =
        "No live generation. Echokraut plays the audio files from the folder set in Settings > Storage and sharing.";

    /// <summary>Scrolls the shown Settings page (or the overview) to its end / start.</summary>
    public const string ScrollSettingsEndStep = "scroll:settings:end";
    public const string ScrollSettingsStartStep = "scroll:settings:start";

    /// <summary>Opens a Settings section page (ids of <see cref="SettingsPageView.Sections"/>).</summary>
    public static string SettingsPageStep(string id) => $"page:settings/{id}";

    /// <summary>Next / previous / Back of the shown page; refused on the overview.</summary>
    public const string SettingsNextStep = "page:settings/next";
    public const string SettingsPrevStep = "page:settings/prev";
    public const string SettingsBackStep = "page:settings/back";

    /// <summary>Control names: the one 3D range slider and the reset target pick (a view state).</summary>
    public const string ThreeDRangeControl = "3d-range";
    public const string ResetTargetControl = "reset-target";

    /// <summary>Scroll the expanded Voices-tab panel (game voice or voice pack) to its end / start.</summary>
    public const string ScrollVoicesPanelEndStep = "scroll:voices-panel:end";
    public const string ScrollVoicesPanelStartStep = "scroll:voices-panel:start";

    /// <summary>The voice pack's Download button (asks first when the engine voice folder has files) and the popup's confirm.</summary>
    public const string VoicePackDownloadStep = "action:voice-pack-download";
    public const string VoicePackConfirmStep = "action:voice-pack-confirm";

    /// <summary>Internal name of the voice pack's "Replace the voices?" popup (closing it = Cancel).</summary>
    public const string VoicePackConfirmId = "EKVoicePackConfirm";

    /// <summary>Settings › Storage and sharing › Audio package: the path field and the Export / Import buttons (each starts a job).</summary>
    public const string PackagePathField = "package-path";
    public const string PackageExportStep = "action:package-export";
    public const string PackageImportStep = "action:package-import";
    internal const string PackageExportControl = "package-export";
    internal const string PackageImportControl = "package-import";

    /// <summary>Clicks the Game Data Tools gear (opens the window); refused while the gear is hidden (no developer mode).</summary>
    public const string GameDataToolsGearStep = "button:game-data-tools";

    /// <summary>Dropdown name of the OmniVoice diffusion steps (steps <c>dropdown:omnivoice-steps:open/close</c>).</summary>
    public const string OmniVoiceStepsDropDown = "omnivoice-steps";

    E2eSweepSteps IE2eSweepable.SweepSteps()
    {
        var steps = new E2eSweepSteps();
        var liveGen = _config.HasLiveGeneration;
        var tabs = DeveloperModeView.TopTabs(liveGen, DeveloperModeView.ShowsDevControls(_config));
        bool HasTab(int index) => tabs.Any(t => t.Index == index);

        steps.Add("tab:settings", () => SelectTop(DeveloperModeView.SettingsTab, Loc.S("Settings")));
        steps.GuardedAction(GameDataToolsGearStep, () =>
        {
            if (_gameDataToolsButton is not { IsVisible: true } gear) return false;
            gear.OnClick?.Invoke();
            return true;
        });
        foreach (var (id, _) in SettingsPageView.Sections(liveGen))
        {
            var page = id;
            steps.Add(SettingsPageStep(page), () =>
            {
                SelectTop(DeveloperModeView.SettingsTab, Loc.S("Settings"));
                ShowSettingsPage(page);
            });
        }
        steps.GuardedAction(SettingsNextStep, () => OnShownSettingsPage(() => ShowSettingsNeighbor(1)));
        steps.GuardedAction(SettingsPrevStep, () => OnShownSettingsPage(() => ShowSettingsNeighbor(-1)));
        steps.GuardedAction(SettingsBackStep, () => OnShownSettingsPage(() => ShowSettingsPage(null)));
        steps.Add(ScrollSettingsEndStep, () => ScrollShownSettingsPanel(int.MaxValue));
        steps.Add(ScrollSettingsStartStep, () => ScrollShownSettingsPanel(0));
        // Sliders save at once; the stage's controls part (plan › C1) moves them and puts the original back.
        steps.Slide("global-volume", _globalVolumeSlider)
            .Slide(ThreeDRangeControl, _threeDRangeSlider);
        steps.Pick(ResetTargetControl, _resetTargetDropDown);

        steps.Add(BackendTabStep, () => SelectTop(DeveloperModeView.BackendTab, Loc.S("Backend")));
        steps.DropDown("backend", _backendDropDown);
        // A view state, no setting: the stage expands the collapsed section to read it and folds it back.
        steps.Add("section:ek-local:toggle", _ekLocalSectionToggle?.OnClick);
        var backendPanel = _backendPanel;
        if (backendPanel != null) steps.Add(ScrollEndStep, () => backendPanel.ScrollPosition = int.MaxValue);
        steps.DropDown("engine", _ekLocalNodes?.EngineDropDown);
        // Only while the engine shows it: opening a hidden dropdown would draw its list over the panel.
        if (EngineOptionScope.AppliesTo(EngineOptionGroup.OmniVoice, _config.EchokrauTts.TtsBackendArg))
            steps.DropDown(OmniVoiceStepsDropDown, _ekLocalNodes?.OmniVoiceStepsDropDown);
        if (backendPanel != null) steps.Add(ScrollStartStep, () => backendPanel.ScrollPosition = 0);
        steps.Add("section:ek-local:toggle-back", _ekLocalSectionToggle?.OnClick);
        AddWrapperActions(steps);
        AddAudioPackageControls(steps);

        if (HasTab(DeveloperModeView.VoicesTab))
        {
            steps.Add("tab:voices", () => SelectTop(DeveloperModeView.VoicesTab, Loc.S("Voices")));
            steps.List("voices", _vsVoiceListView);
            steps.Type("voice-search", _vsUnifiedSearch);
            // Game voice (top of the Voices tab): the build button's state is read after a reload (plan › C3).
            steps.Action(GameVoiceToggleStep, ToggleGameVoicePanel);
            steps.Button("gv-build", _gvBuildButton);
            steps.Action(VoicePackToggleStep, ToggleVoicePackPanel);
            steps.Button(VoicePackButtonControl, _vpButton);
            steps.Add(ScrollVoicesPanelEndStep, () => ScrollVoicesPanels(int.MaxValue));
            steps.Add(ScrollVoicesPanelStartStep, () => ScrollVoicesPanels(0));
            steps.Action(VoicePackDownloadStep, OnVoicePackClick);
            steps.GuardedAction(VoicePackConfirmStep, () =>
            {
                if (_vpConfirmWindow is not { IsOpen: true } confirm) return false;
                confirm.RequestConfirm();
                return true;
            });
        }
        if (HasTab(DeveloperModeView.PhoneticsTab))
        {
            steps.Add("tab:phonetics", () => SelectTop(DeveloperModeView.PhoneticsTab, Loc.S("Phonetics")));
            AddPhoneticsSweep(steps);
        }
        if (!HasTab(DeveloperModeView.LogsTab)) return steps;
        steps.Add("tab:logs", () => SelectTop(3, Loc.S("Logs")));
        for (var i = 0; i < LogTabs.Length; i++)
        {
            if (LogTabs[i].LiveOnly && !liveGen) continue;
            var index = i;
            steps.Add($"tab:logs/{LogTabs[i].Source}", () =>
            {
                SelectTop(3, Loc.S("Logs"));
                _logsTabBar?.SelectTab(LogTabLabel(index));
                ShowLogPanel(index);
            });
            AddLogsSweep(steps, i);
        }
        return steps;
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

    internal const string GameVoiceToggleStep = "section:game-voice:toggle";

    /// <summary>Expands/collapses the Voices tab's voice-pack panel (a view state).</summary>
    internal const string VoicePackToggleStep = "section:voice-pack:toggle";

    /// <summary>Probe <c>Controls</c>: the voice pack Download/Stop button (enabled state).</summary>
    internal const string VoicePackButtonControl = "voice-pack-download";

    /// <summary>The Storage and sharing page's audio package: the language pick (a field the next Export reads) and the
    /// path; Export/Import only as actions, never swept: both start a job.</summary>
    private void AddAudioPackageControls(E2eSweepSteps steps)
    {
        steps.Pick("package-language", _pkgLanguageDropDown);
        steps.Type(PackagePathField, _pkgPathInput);
        steps.Button(PackageExportControl, _pkgExportButton);
        steps.Button(PackageImportControl, _pkgImportButton);
        steps.Action(PackageExportStep, OnPackageExportClick);
        steps.Action(PackageImportStep, OnPackageImportClick);
    }

    private void ScrollVoicesPanels(int position)
    {
        if (_gvPanel != null) _gvPanel.ScrollPosition = position;
        if (_vpPanel != null) _vpPanel.ScrollPosition = position;
    }

    /// <summary>Probe <c>Controls</c>: the "Engines and disk space..." button (enabled state; visible text in the snapshot).</summary>
    internal const string EngineStorageButtonControl = "engine-storage";

    /// <summary>Runs a page action after selecting the Settings tab; false (not run) on the overview.</summary>
    private bool OnShownSettingsPage(System.Action action)
    {
        SelectTop(DeveloperModeView.SettingsTab, Loc.S("Settings"));
        if (_settingsPage == null) return false;
        action();
        return true;
    }

    private void ScrollShownSettingsPanel(int position)
    {
        if (ShownSettingsPanel() is { } panel) panel.ScrollPosition = position;
    }

    private void SelectTop(int index, string label)
    {
        _topTabBar?.SelectTab(label);
        ShowTopPanel(index);
    }
}
