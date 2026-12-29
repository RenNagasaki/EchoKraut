using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Command;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echotools.Logging.Services;
using Echotools.UI;
using Echokraut.Windows.Native;
using KamiToolKit;

namespace Echokraut.Windows;

public class NativeWindowManager : IWindowManager
{
    private readonly DialogTalkController _dialogController;
    private readonly NativeConfigWindow _configWindow;
    private readonly NativeFirstTimeWindow _firstTimeWindow;
    private readonly NativeGameDataToolsWindow _gameDataToolsWindow;
    private readonly NativeChangelogWindow _changelogWindow;
    private readonly NativeTextViewWindow _textViewWindow;
    private readonly NativeGameVoiceCharactersWindow _gameVoiceCharactersWindow;
    private readonly NativeGameVoiceCharacterDetailWindow _gameVoiceCharacterDetailWindow;
    private readonly NativeEngineStorageWindow _engineStorageWindow;
    private readonly INpcDataService _npcData;
    private readonly IDialogStateService _dialogState;
    private readonly IFramework _framework;
    private readonly Configuration _config;
    private readonly IChangelogService _changelog;
    private readonly IFirstTimeWizardController _wizard;
    private readonly IOwnedWindowsService _ownedWindows;
    private readonly IBatchModeService _batchMode;
    private readonly IAudioPackageService _audioPackages;
    private readonly OwnedAddonFocusGuard _focusGuard;
    private readonly DropDownRegistry _dropDowns;
    private static readonly System.TimeSpan DisposeCloseWait = System.TimeSpan.FromSeconds(1);

    public bool IsFirstTimeOpen => _firstTimeWindow.IsOpen;
    public bool IsChangelogOpen => _changelogWindow.IsOpen;

    public bool DevOperationRunning =>
        DeveloperModeView.OperationRunning(_batchMode.IsActive, _audioPackages.IsRunning, GameDataToolsBusy);

    // Only the attribution repair runs off the click handler; assignment and Lua debug finish inside it.
    private bool GameDataToolsBusy => _gameDataToolsWindow.IsBusy;

    public NativeWindowManager(
        ServiceContainer services,
        Configuration config,
        IAddonLifecycle addonLifecycle,
        IClientState clientState,
        IFramework framework)
    {
        _framework = framework;
        _config = config;
        _changelog = services.GetService<IChangelogService>();
        _batchMode = services.GetService<IBatchModeService>();
        _audioPackages = services.GetService<IAudioPackageService>();
        _npcData = services.GetService<INpcDataService>();
        _dialogState = services.GetService<IDialogStateService>();
        var addonTalk = services.GetService<IAddonTalkHelper>();
        _dropDowns = services.GetService<DropDownRegistry>();

        _dialogController = new DialogTalkController(
            config,
            services.GetService<IAudioPlaybackService>(),
            services.GetService<ILipSyncHelper>(),
            () => addonTalk.RecreateInference(),
            OpenCharacterForCurrentDialog,
            addonLifecycle,
            framework,
            services.GetService<ILogService>(),
            services.GetService<INpcDataService>(),
            services.GetService<IEchokrautIpc>(),
            _dialogState,
            _dropDowns);

        _textViewWindow = new NativeTextViewWindow
        {
            InternalName = OwnedWindowIds.TextView,
            Title = Loc.S("Full text"),
            Size = new Vector2(600, 500),
            RespectCloseAll = false,
        };
        System.Action<string, string> showFullText = (title, text) => _textViewWindow.Show(title, text);

        var gameVoiceCharacters = services.GetService<IGameVoiceCharacterService>();
        var gameVoiceLookup = services.GetService<IGameVoiceCharacterLookup>();
        _gameVoiceCharacterDetailWindow = new NativeGameVoiceCharacterDetailWindow(
            gameVoiceCharacters,
            gameVoiceLookup,
            clientState,
            services.GetService<ILogService>(),
            showFullText,
            _dropDowns)
        {
            InternalName = OwnedWindowIds.GameVoiceCharacterDetail,
            Title = Loc.S("Game voice characters"),
            Size = new Vector2(860, 620),
            RespectCloseAll = false,
        };
        _gameVoiceCharactersWindow = new NativeGameVoiceCharactersWindow(
            gameVoiceCharacters,
            gameVoiceLookup,
            clientState,
            services.GetService<ILogService>(),
            config,
            OpenGameVoiceCharacter)
        {
            InternalName = OwnedWindowIds.GameVoiceCharacters,
            Title = Loc.S("Game voice characters"),
            Size = new Vector2(820, 640),
            RespectCloseAll = false,
        };

        _engineStorageWindow = new NativeEngineStorageWindow(
            services.GetService<IEchokrauTtsEngineStorageService>(),
            services.GetService<IEchokrauTtsInstanceService>(),
            services.GetService<ILogService>())
        {
            InternalName = OwnedWindowIds.EngineStorage,
            Title = Loc.S(EngineStorageView.WindowTitle),
            Size = new Vector2(760, 560),
            RespectCloseAll = false,
        };

        _configWindow = new NativeConfigWindow(
            config,
            services.GetService<IAudioPlaybackService>(),
            services.GetService<IBackendService>(),
            services.GetService<IGoogleDriveSyncService>(),
            services.GetService<IAlltalkInstanceService>(),
            services.GetService<IEchokrauTtsInstanceService>(),
            services.GetService<ITtsVoiceSyncService>(),
            services.GetService<IAudioFileService>(),
            services.GetService<IJsonDataService>(),
            clientState,
            services.GetService<ILogService>(),
            services.GetService<INpcDataService>(),
            services.GetService<IVolumeService>(),
            services.GetService<IGameObjectService>(),
            services.GetService<IVoiceTestService>(),
            services.GetService<IDatabaseService>(),
            services.GetService<IBatchModeService>(),
            services.GetService<IGameVoiceReferenceService>(),
            services.GetService<IVoiceClipManagerService>(),
            showFullText,
            ToggleGameVoiceCharacters,
            OpenEngineStorage,
            services.GetService<IVoicePackService>(),
            services.GetService<IAudioPackageService>(),
            () => DevOperationRunning,
            ToggleGameDataTools,
            ShowWhatsNew,
            services.GetService<ICharacterEditService>(),
            services.GetService<IVoiceEditService>(),
            gameVoiceCharacters,
            gameVoiceLookup,
            OpenGameVoiceCharacter,
            ShowGameVoiceCharacterSearch,
            OpenCharacter,
            OpenCharacterFor,
            _dropDowns,
            services.GetService<IHostPlatformService>())
        {
            InternalName = OwnedWindowIds.Config,
            Title = Loc.S("Echokraut"),
            Size = new Vector2(970, 650),
            RespectCloseAll = false,
        };

        _wizard = services.GetService<IFirstTimeWizardController>();
        _wizard.Completed += OnWizardCompleted;
        _firstTimeWindow = new NativeFirstTimeWindow(
            config,
            services.GetService<IAlltalkInstanceService>(),
            services.GetService<IEchokrauTtsInstanceService>(),
            services.GetService<IBackendService>(),
            framework,
            services.GetService<IBatchModeService>(),
            _wizard,
            _dropDowns,
            services.GetService<IHostPlatformService>())
        {
            InternalName = OwnedWindowIds.FirstTime,
            Title = Loc.S("First Time Setup"),
            Size = new Vector2(550, 600),
            RespectCloseAll = false,
        };

        _changelogWindow = new NativeChangelogWindow(_changelog)
        {
            InternalName = OwnedWindowIds.Changelog,
            Title = Loc.S("What's New"),
            Size = new Vector2(720, 600),
            RespectCloseAll = false,
        };

        _gameDataToolsWindow = new NativeGameDataToolsWindow(
            services.GetService<IDialogHarvestService>(),
            services.GetService<INpcAttributionRepairService>(),
            clientState,
            services.GetService<ILogService>(),
            config,
            gameVoiceCharacters,
            () => OpenMain(MainWindowOpener.GameDataToolsConfigButton),
            OpenCharactersList,
            ToggleGameVoiceCharacters,
            _dropDowns)
        {
            InternalName = OwnedWindowIds.GameDataTools,
            Title = Loc.S("Game Data Tools"),
            Size = new Vector2(720, 540),
            RespectCloseAll = false,
        };

        // Suppress Talk advance when clicking inside our native windows.
        // EVERY owned window has to be listed: a window missing here lets its clicks reach the
        // Talk addon, which advances the dialogue underneath. Popups created on demand by their
        // parent window are reached through the parent's accessor.
        _dialogController.SetWindowHitTest(pos => OwnedWindows().Any(w => IsInsideWindow(w, pos)));

        // Lifetime for the E2E self-reload: close on request, report every frame whether a native
        // addon is still alive (a closed window lingers for its closing animation, see Dispose).
        _ownedWindows = services.GetService<IOwnedWindowsService>();
        _ownedWindows.CloseAllRequested += CloseAll;
        _ownedWindows.ProbeRequested += OnProbe;
        _framework.Update += OnFrameworkUpdate;
        _focusGuard = new OwnedAddonFocusGuard(addonLifecycle, framework, services.GetService<ILogService>(),
            OwnedAddonPointers, new NativeFocusState(),
            addon => WindowAt(addon) is { } w ? _dropDowns.CollapseOpen(w) : null,
            addon => { if (WindowAt(addon) is { } w) _dropDowns.Forget(w); });
    }

    /// <summary>The own window whose live native addon is at <paramref name="addon"/>, else null. Framework thread.</summary>
    private unsafe KamiToolKit.Core.Primitives.NativeAddon? WindowAt(nint addon) =>
        OwnedWindows().FirstOrDefault(w => w is not null && (nint)(FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)w == addon);

    /// <summary>
    /// E2E stage <c>ui</c> (plan docs/plans/ingame-e2e.md › B5): window state + visible texts, open/close/move,
    /// the side-effect-free sweep steps a window offers. Framework thread (the service is called there).
    /// </summary>
    private unsafe void OnProbe(OwnedWindowsProbe probe)
    {
        probe.Handled = true;
        try
        {
            var (target, routeError) = OwnedWindowProbeRoute.Of(probe.Kind, probe.WindowId);
            if (routeError != null) { probe.Error = routeError; return; }
            if (target == OwnedWindowProbeTarget.AllWindows)
            {
                var screen = (Vector2)FFXIVClientStructs.FFXIV.Component.GUI.AtkStage.Instance()->ScreenSize;
                probe.Windows = OwnedWindows().Where(w => w != null).Select(w => Snapshot(w!, screen)).ToList();
                return;
            }
            if (target == OwnedWindowProbeTarget.Talk)
            {
                OnTalkProbe(probe);
                return;
            }

            var window = OwnedWindows().FirstOrDefault(w => w != null && w.InternalName == probe.WindowId);
            if (window == null) { probe.Error = $"unknown window {probe.WindowId}"; return; }
            switch (probe.Kind)
            {
                case OwnedWindowProbeKind.Open:
                    if (!DeveloperModeView.CanOpen(probe.WindowId, _config.DeveloperMode))
                        probe.Error = $"{probe.WindowId} needs developer mode";
                    // Popups only make sense with the content their parent hands them.
                    else if (!TopLevelWindows().Contains(window))
                        probe.Error = $"{probe.WindowId} opens only from its parent window";
                    else if (!window.IsOpen && window == _configWindow) OpenConfigAt(MainWindowRoute.TargetFor(MainWindowOpener.Probe));
                    else if (!window.IsOpen) window.Open();
                    break;
                case OwnedWindowProbeKind.Close:
                {
                    var nodes = DropDownNodes(window);
                    SafeClose(window);
                    probe.DropDowns = ReadDropDowns(window, nodes);
                    break;
                }
                case OwnedWindowProbeKind.CloseCallback:
                {
                    var native = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)window;
                    if (native == null || !window.IsOpen) { probe.Error = $"{probe.WindowId} is not open"; break; }
                    var nodes = DropDownNodes(window);
                    native->Close(true);
                    probe.DropDowns = ReadDropDowns(window, nodes);
                    break;
                }
                case OwnedWindowProbeKind.DropDowns:
                    probe.DropDowns = ReadDropDowns(window, DropDownNodes(window));
                    break;
                case OwnedWindowProbeKind.Move:
                    if (!window.IsOpen) probe.Error = $"{probe.WindowId} is not open";
                    else window.SetWindowPosition(probe.Position);
                    break;
                case OwnedWindowProbeKind.Scale:
                {
                    var native = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)window;
                    if (native == null || !window.IsOpen) { probe.Error = $"{probe.WindowId} is not open"; break; }
                    probe.Error = probe.Scale is { } factor ? OwnedWindowScale.Problem(factor) : null;
                    if (probe.Error != null) break;
                    probe.FormerScale = OwnedWindowScale.Own(native->Scale, FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase.GetGlobalUIScale());
                    if (probe.Scale is { } wanted) native->SetScale(wanted, true);
                    break;
                }
                case OwnedWindowProbeKind.SweepSteps:
                    if (window is E2eUi.IE2eSweepable s && window.IsOpen) FillSweepSteps(probe, s.SweepSteps());
                    break;
                case OwnedWindowProbeKind.Controls:
                    probe.Controls = window is E2eUi.IE2eSweepable c && window.IsOpen ? c.SweepSteps().Controls : [];
                    break;
                case OwnedWindowProbeKind.RunStep:
                    if (window is not E2eUi.IE2eSweepable sweepable || !window.IsOpen)
                        probe.Error = $"{probe.WindowId} has no sweep steps or is not open";
                    else if (!sweepable.SweepSteps().Run(probe.Step ?? ""))
                        probe.Error = $"{probe.WindowId} has no step {probe.Step}";
                    break;
            }
        }
        catch (System.Exception ex)
        {
            probe.Error = $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>The Talk toolbar (owner <see cref="DialogTalkController"/>, addon = the game's Talk). Framework thread.</summary>
    private unsafe void OnTalkProbe(OwnedWindowsProbe probe)
    {
        E2eUi.IE2eSweepable toolbar = _dialogController;
        var addon = _dialogController.TalkAddon;
        switch (probe.Kind)
        {
            case OwnedWindowProbeKind.DropDowns:
                var nodes = addon != null ? toolbar.SweepSteps().DropDowns : new Dictionary<string, E2eUi.ISweepDropDown>();
                probe.DropDowns = E2eUi.DropDownNativeProbe.Read(OwnedWindowIds.Talk, _dropDowns, _dialogController, nodes, addon,
                    addon != null && addon->IsVisible);
                break;
            case OwnedWindowProbeKind.SweepSteps:
                FillSweepSteps(probe, toolbar.SweepSteps());
                break;
            case OwnedWindowProbeKind.RunStep:
                if (!toolbar.SweepSteps().Run(probe.Step ?? "")) probe.Error = $"{OwnedWindowIds.Talk} has no step {probe.Step}";
                break;
            case OwnedWindowProbeKind.Dialogue:
                probe.Dialogue = _dialogController.ReadDialogue();
                break;
        }
    }

    private static void FillSweepSteps(OwnedWindowsProbe probe, E2eUi.E2eSweepSteps steps)
    {
        probe.Steps = steps.Names;
        probe.DropDownCases = steps.DropDownCases;
        probe.Skips = steps.Skips;
    }

    /// <summary>The window's dropdown nodes, read only while its addon is alive (a dead addon's nodes are freed).</summary>
    private static unsafe IReadOnlyDictionary<string, E2eUi.ISweepDropDown> DropDownNodes(
        KamiToolKit.Core.Primitives.NativeAddon window) =>
        window is E2eUi.IE2eSweepable s && (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)window != null
            ? s.SweepSteps().DropDowns
            : new Dictionary<string, E2eUi.ISweepDropDown>();

    private unsafe OwnedWindowDropDowns ReadDropDowns(KamiToolKit.Core.Primitives.NativeAddon window,
        IReadOnlyDictionary<string, E2eUi.ISweepDropDown> nodes) =>
        E2eUi.DropDownNativeProbe.Read(window.InternalName, _dropDowns, window, nodes,
            (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)window, window.IsOpen);

    private static unsafe OwnedWindowState Snapshot(KamiToolKit.Core.Primitives.NativeAddon window, Vector2 screen)
    {
        var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)window;
        if (addon == null || !window.IsOpen)
            return new OwnedWindowState(window.InternalName, false, addon != null, default, default, screen, []);
        var position = new Vector2(addon->X, addon->Y);
        var size = WindowHitTest.ScreenExtent(window.Size, addon->Scale, addon->GetScaledWidth(true), addon->GetScaledHeight(true));
        var verbatim = window is E2eUi.IE2eVerbatimTexts v ? v.VerbatimRoots() : new HashSet<nint>();
        var secret = window is E2eUi.IE2eSecretRoots s ? s.SecretRoots() : new HashSet<nint>();
        return new OwnedWindowState(window.InternalName, true, true, position, size, screen, E2eUi.AtkTextCollector.Collect(addon, verbatim, secret),
            window.Title.ExtractText());
    }

    /// <summary>The windows a command or button opens on their own (no popup, no detail view).</summary>
    private IEnumerable<KamiToolKit.Core.Primitives.NativeAddon> TopLevelWindows()
    {
        yield return _configWindow;
        yield return _firstTimeWindow;
        yield return _gameDataToolsWindow;
        yield return _changelogWindow;
        yield return _gameVoiceCharactersWindow;
        yield return _engineStorageWindow;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!_config.DeveloperMode) CloseDevOnlyWindows();
        _ownedWindows.ReportAlive(AnyAlive());
    }

    /// <summary>Developer mode is off: no dev-only window (nor its popup) stays open. Framework thread.</summary>
    private void CloseDevOnlyWindows()
    {
        foreach (var w in OwnedWindows())
            if (w != null && DeveloperModeView.IsDevOnlyWindow(w.InternalName)) SafeClose(w);
        SafeClose(_gameVoiceCharactersWindow.ConfirmWindow);
    }

    /// <summary>Closes every own window, popups included. Framework thread only.</summary>
    private void CloseAll()
    {
        foreach (var w in OwnedWindows()) SafeClose(w);
    }

    /// <summary>
    /// True while any own window still has a native addon — also after <c>Close()</c>, until the game
    /// has finalized it (KamiToolKit nulls the pointer in the addon's destructor).
    /// </summary>
    private bool AnyAlive() => OwnedWindows().Any(HasNativeAddon);

    private unsafe IEnumerable<nint> OwnedAddonPointers()
    {
        var pointers = new List<nint>();
        foreach (var w in OwnedWindows())
        {
            if (w is null) continue;
            var native = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)w;
            if (native != null) pointers.Add((nint)native);
        }
        return pointers;
    }

    private static unsafe bool HasNativeAddon(KamiToolKit.Core.Primitives.NativeAddon? window)
        => window is not null && (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)window != null;

    /// <summary>
    /// Every native window Echokraut owns, including the popups their parent windows create on
    /// demand. Single source of truth for the dialogue-advance hit-test.
    /// </summary>
    private IEnumerable<KamiToolKit.Core.Primitives.NativeAddon?> OwnedWindows()
    {
        yield return _configWindow;
        yield return _firstTimeWindow;
        yield return _gameDataToolsWindow;
        yield return _changelogWindow;
        yield return _textViewWindow;
        yield return _configWindow.GameVoiceConfirmWindow;
        yield return _configWindow.LongLineConfirmWindow;
        yield return _configWindow.VoicePackConfirmWindow;
        yield return _configWindow.CharactersConfirmWindow;
        yield return _configWindow.EngineSwitchConfirmWindow;
        yield return _firstTimeWindow.EngineSwitchConfirmWindow;
        yield return _gameVoiceCharactersWindow;
        yield return _gameVoiceCharacterDetailWindow;
        yield return _gameVoiceCharactersWindow.ConfirmWindow;
        yield return _engineStorageWindow;
        yield return _engineStorageWindow.ConfirmWindow;
    }

    private static unsafe bool IsInsideWindow(KamiToolKit.Core.Primitives.NativeAddon? window, Vector2 pos)
    {
        if (window is null || !window.IsOpen) return false;
        var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)window;
        if (addon == null) return false;

        // The game draws the addon at Size * Scale. Comparing against the configured Size alone
        // made the rectangle too small at any HUD scale above 100%, and clicks in the missing strip
        // advanced the dialogue. GetScaledWidth/Height is the addon's own measurement and wins;
        // Size * Scale covers the frames before it has measured itself.
        var origin = new Vector2(addon->GetX(), addon->GetY());
        var extent = WindowHitTest.ScreenExtent(
            window.Size, addon->Scale, addon->GetScaledWidth(true), addon->GetScaledHeight(true));
        return WindowHitTest.Contains(pos, origin, extent);
    }

    /// <summary>
    /// The command rule for the opener's target tab: closed opens, open on another tab switches, open on it closes.
    /// Closing goes through <see cref="SafeClose"/> for the focus guard. Framework thread (commands, click handlers).
    /// </summary>
    public void OpenMain(MainWindowOpener opener)
    {
        var target = MainWindowRoute.TargetFor(opener);
        var decision = MainWindowRoute.Decide(_configWindow.IsOpen, _configWindow.ActiveTopTab, target.Tab);
        if (decision.Action == MainWindowAction.Close) SafeClose(_configWindow);
        else OpenConfigAt(target with { Tab = decision.Tab });
    }

    private void OpenConfigAt(MainWindowTarget target) => _configWindow.OpenAt(target.Tab, target.ResetSettingsPage);

    public void ToggleFirstTime() => _firstTimeWindow.Toggle();

    private void OnWizardCompleted()
    {
        // Brand-new installs land here when the user finishes the wizard. Bump
        // LastSeenChangelogVersion to current so the changelog popup doesn't immediately follow
        // the wizard with notes about features the user already starts with — they have nothing
        // to "catch up" on. Existing users (who never see the wizard a second time) keep their
        // stored marker.
        _changelog.MarkAllSeen();
        _firstTimeWindow.Close();
        OpenMain(MainWindowOpener.WizardCompleted);
    }
    public void ToggleGameDataTools()
    {
        // None-mode users have no live backend, so the harvest + voice-extract operations
        // exposed by Game Data Tools have nothing useful to drive. Refusing to open the
        // window is the functional twin of the dimmed buttons in NativeConfigWindow.
        if (!_config.HasLiveGeneration) return;
        if (!DeveloperModeView.CanOpen(OwnedWindowIds.GameDataTools, _config.DeveloperMode)) return;
        _gameDataToolsWindow.Toggle();
    }
    public void ShowChangelogUpdate() => _changelogWindow.ShowUpdate();

    private void ShowWhatsNew() => _changelogWindow.ShowWhatsNew();

    public void OpenCharacter(CharacterTarget target, MainWindowOpener opener)
    {
        var route = MainWindowRoute.TargetFor(opener);
        var decision = MainWindowRoute.Decide(_configWindow.IsOpen, _configWindow.ActiveTopTab, route.Tab,
            MainWindowRoute.NeverCloses(opener));
        _configWindow.OpenCharacterAt(target, decision.Tab);
    }

    /// <summary>The Talk toolbar button: the page of the speaker of the line the dialog state holds. Framework thread.</summary>
    public void OpenCharacterForCurrentDialog() => OpenCharacterFor(_dialogState.CurrentVoiceMessage);

    /// <summary>The page of <paramref name="message"/>'s speaker, else the list searching for its name.</summary>
    public void OpenCharacterFor(VoiceMessage? message) =>
        OpenCharacter(CharacterTarget.Resolve(message, _npcData.MappedNpcs, _npcData.MappedPlayers),
            MainWindowOpener.TalkToolbarCharacter);

    /// <summary>The Game Data Tools button: the Characters list with the filter reset.</summary>
    private void OpenCharactersList() => OpenCharacter(CharacterTarget.None, MainWindowOpener.GameDataToolsCharacters);
    public void ToggleGameVoiceCharacters()
    {
        if (!DeveloperModeView.CanOpen(OwnedWindowIds.GameVoiceCharacters, _config.DeveloperMode)) return;
        _gameVoiceCharactersWindow.Toggle();
    }

    /// <summary>The character page's search for a game-voice character. Framework thread (click handlers).</summary>
    private void ShowGameVoiceCharacterSearch(string search)
    {
        if (!DeveloperModeView.CanOpen(OwnedWindowIds.GameVoiceCharacters, _config.DeveloperMode)) return;
        _gameVoiceCharactersWindow.ShowSearch(search);
    }

    /// <summary>The Backend tab button: opens (never closes) the engine storage window. Framework thread (click handler).</summary>
    private void OpenEngineStorage()
    {
        if (!_engineStorageWindow.IsOpen) _engineStorageWindow.Open();
    }

    /// <summary>Opens the detail of one game-voice character (list rows, character page). Framework thread (click handlers).</summary>
    private void OpenGameVoiceCharacter(string characterId)
    {
        if (!DeveloperModeView.CanOpen(OwnedWindowIds.GameVoiceCharacterDetail, _config.DeveloperMode)) return;
        _gameVoiceCharacterDetailWindow.ShowCharacter(characterId);
    }
    public void Draw() { }

    public void Dispose()
    {
        _wizard.Completed -= OnWizardCompleted;
        _framework.Update -= OnFrameworkUpdate;
        _ownedWindows.CloseAllRequested -= CloseAll;
        _ownedWindows.ProbeRequested -= OnProbe;
        _ownedWindows.ReportAlive(false);
        foreach (var addon in OwnedAddonPointers()) _focusGuard.ClearFor(addon);
        // Close all native windows first to start the (async, framework-thread) ATK detach,
        // THEN dispose. NativeAddon.Dispose() internally calls Close() too but immediately
        // continues with managed cleanup — without explicit close-first, a still-attached
        // ATK addon can dangle a pointer into freed managed memory and crash later in
        // AtkUldManager.UpdateDrawNodeList when the game tries to tear down the addon.
        CloseAll();

        // Give the framework thread a chance to actually process the queued ATK Close calls
        // BEFORE we free our managed handles. We can only block when we're NOT on the
        // framework thread ourselves — otherwise we'd deadlock the very thread that needs
        // to drain the queue. Plugin.Dispose is sometimes on the framework thread (manual
        // toggle in /xlplugins) and sometimes on a thread-pool thread (file-watcher hot
        // reload via LocalDevPlugin) — we have to handle both.
        // Off the framework thread we wait until the game has really finalized every closed
        // window (closing animation + finalize take several frames; two ticks were not enough).
        // On the framework thread no frame can pass, so a window still open there can outlive the
        // unload — the E2E self-reload therefore closes them itself first (IOwnedWindowsService).
        if (!_framework.IsInFrameworkUpdateThread)
        {
            var deadline = System.DateTime.UtcNow + DisposeCloseWait;
            try
            {
                do _framework.DelayTicks(1).Wait(100);
                while (AnyAlive() && System.DateTime.UtcNow < deadline);
            }
            catch { }
        }

        _focusGuard.Dispose();
        _dialogController.Dispose();
        SafeDispose(_configWindow);
        SafeDispose(_firstTimeWindow);
        SafeDispose(_gameDataToolsWindow);
        SafeDispose(_changelogWindow);
        SafeDispose(_textViewWindow);
        SafeDispose(_gameVoiceCharactersWindow);
        SafeDispose(_gameVoiceCharacterDetailWindow);
        SafeDispose(_engineStorageWindow);
    }

    private unsafe void SafeClose(KamiToolKit.Core.Primitives.NativeAddon? addon)
    {
        if (addon == null) return;
        var native = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)addon;
        // CloseDevOnlyWindows runs every frame: a closed window gets no collapse or focus cleanup.
        if (native == null || !addon.IsOpen) return;
        _focusGuard.ClearFor((nint)native);
        try { addon.Close(); } catch { }
    }

    private static void SafeDispose(KamiToolKit.Core.Primitives.NativeAddon? addon)
    {
        if (addon == null) return;
        try { addon.Dispose(); } catch { }
    }
}
