# Windows — First-Time wizard and the main window

Moved verbatim from `Echokraut/Windows/CLAUDE.md` on 2026-11-20 (file was over the 15k budget). Does not load by itself — read it before working in this area.

## First-Time Setup wizard (`NativeFirstTimeWindow`)
- 3-step wizard: 0 = engine + mode choice, 1 = configure (per-engine/per-mode controls), 2 = finish/summary.
- **Engine-aware (P5c / GAP-3):** Step 0 has an engine selector (AllTalk / EchokrauTTS buttons → `Configuration.BackendSelection`, Alpha-highlighted) above the Local/Remote/None mode buttons. Mode buttons write the **active engine's** `InstanceType` via `IFirstTimeWizardController.ChooseMode` (mirrors `NativeConfigWindow.SetActiveInstanceType`); the gates are `CanAdvance` in the controller. Step 1 shows the AllTalk sections when `!isEk`, the EchokrauTTS sections (`NativeEchokrauTtsBuilder`) when `isEk`; None is engine-independent. All gates read `Configuration.ActiveInstanceType` / the active engine's `LocalInstall`/`BaseUrl`, never `Alltalk.*`.
- **Next button is mode-gated:** Local requires the active engine's `LocalInstall == true` (AllTalk also its folder on disk, `AlltalkLocalRows.HasInstall`; no new AllTalk install since 0.20.0.0), Remote requires a successful `IBackendService.CheckReady` against the *current* active `BaseUrl` (snapshot URL stored at test start; URL change invalidates), None always allowed.
- "Ready" is the only success token from `CheckReady` (both engines) — anything else counts as failure. `TestConnection` routes to the active engine's remote result label.
- The wizard re-flows its list whenever a child's visibility or height changed (`ListLayoutSignature` over `_list.Nodes`): `VerticalListNode` places only visible children, so a node shown or resized after the last re-flow keeps a stale Y. The former key (step, mode, engine, `LayoutKey`) missed a change and put the OmniVoice steps dropdown over the version line (E2E 20261204-222358). The Engine tab still re-flows on `LayoutKey`. The install progress bar reads the active engine's install service.
- Step 2 summary (`BuildFinishSummary(instanceType, isEk)`) is rebuilt every frame from live config / install / test state; shows the chosen engine for Local/Remote.
- Dropdown switch point: `OnUpdate` keeps `_shownBlock` (step, EchokrauTTS-local block); a change collapses the wizard's open dropdowns (`_dropDowns.CollapseOpen(this)`, reset in `OnSetup`). E2E case: navigate = the engine settings step (part `ui:dropdown-close` calls `ChooseMode` with the config's own mode only when the wizard stands on step 0), switch `wizard-back`.

## Main window shell (plan `2026-12-12-ui-main-shell`)
`NativeConfigWindow` is the main window, title "Echokraut" (`OwnedWindowIds.Config` unchanged). Top tabs come from
`DeveloperModeView.MainTabs(liveGen, developerMode)` (panel index + English label key), in this order:
1. **Home** (`HomeTab` = 5, `DefaultTab`) — landing page, see Home below
2. **Characters** (`CharactersTab` = 6) — character list (level 1) and character page (level 2, Back): `characters-page.md`
3. **Voices** (1, live generation only) — toggle row "[+] Game voice reference" + "[+] Voice pack" (+ "Game voice characters..." in developer mode), then the flat voice assignment list
4. **Engine** (`BackendTab` = 4, always present: it holds the mode switcher) — engine dropdown, mode buttons, per-engine sections; in None mode only the hint `NativeConfigWindow.NoneModeHint` (the folder and Drive fields live on Settings › Storage and sharing). Code keeps the `Backend*` names.
5. **Settings** (`SettingsTab` = 0) — overview + one page per section, below
6. **Developer** (`DeveloperTab` = 3, developer mode only) — tool row (Game Data Tools button, dimmed without live generation and refused without developer mode; Game voice characters) above the per-source log viewer (`NativeConfigWindow.Logs.cs`)

Panel index 2 (old Phonetics tab) is unused: the pronunciation list is a Settings drill-down page. The window has no
bottom icon row (the content area runs to the window's bottom edge).

### Dropdown switch points (plan 2026-12-13-dropdown-collapse-on-hide)
Every main window dropdown is registered in `DropDownRegistry` (`Echokraut/Windows/CLAUDE.md`). `_dropDowns.CollapseOpen(this)`
runs on the transition only: `ShowTopPanel` (tab change; covers `SelectTop`, `OpenAt`, tab rebuilds), `ShowSettingsPage`
(page change while Settings is shown), EK local section fold, Engine tab EK local block hidden (`_prevShowEkLocal` ->
false: Local/Remote/None or AllTalk/EchokrauTTS switch), the builder's engine-scope change, the Characters switch points
(`characters-page.md`). E2E switches: `top-tab` (all), `open-at-home` (`backend`), `settings-next`/`settings-back`
(`reset-target`, `package-language`), `ek-local-collapse` (EK local dropdowns).

### Opening at a tab
- `OpenAt(tab, resetSettingsPage)` (framework thread): closed = store `_pendingTopTab` and `Open()`, so `OnSetup`
  starts on that tab (radio and panel agree from the first frame); open = optionally reset the Settings page to the
  overview and `SelectTop(tab)`. Never closes. `OnSetup` rebuilds the Settings tab with `_settingsPage = null`, so every
  open starts Settings on its overview.
- `SelectTop(index)` = radio visual + `ShowTopPanel`; a tab that is not there (vanished active tab, Developer without
  developer mode) falls back to `DefaultTab` (Home). `ActiveTopTab` exposes the shown tab to the window manager.

### Openers (`Helper/Functional/MainWindowRoute`)
`IWindowManager.OpenMain(opener)`: `TargetFor(opener)` gives the tab, `Decide(isOpen, activeTab, targetTab)` the action:
closed = Open at the target, open on another tab = Switch, open on the target = Close (through `SafeClose`).
The character openers go through `IWindowManager.OpenCharacter(target, opener)` instead: `Decide(..., neverClose:
MainWindowRoute.NeverCloses(opener))` turns Close into Switch, then `OpenCharacterAt` shows the target
(`characters-page.md` > Openers).

| Opener | Who | Target |
|---|---|---|
| `CommandMain` | `/ek`, `/echokraut`, Dalamud main UI button | Home |
| `CommandConfig` | `/ekconfig`, Dalamud settings button | Settings, overview |
| `WizardCompleted` | `OnWizardCompleted` | Home |
| `GameDataToolsConfigButton` | Game Data Tools gear | Home |
| `Probe` | E2E owned-window probe `Open` | `DefaultTab` (Home) |
| `TalkToolbarCharacter` | Talk toolbar music-note button (`OpenCharacterForCurrentDialog`) | Characters, the current speaker's page (never closes) |
| `HomeEditCharacter` | Home "Edit this character" | Characters, that character's page (never closes) |
| `GameDataToolsCharacters` | Game Data Tools music-note button "Open the Characters list" | Characters, list with the filter reset (never closes) |

The first-time diversion (wizard instead of the main window while `Configuration.FirstTime`) is `CommandService`'s,
not part of the route.

### Home (`NativeConfigWindow.Home.cs`, rules `Helper/Functional/HomeView`)
- **Engine status**: dot + title line + detail line from `EngineStatusView.For` (input built by `EngineStartStop`,
  refreshed every 500 ms while Home is shown, nodes written only on a change). Title "engine - Local/Remote - state",
  detail = TTS model (local EchokrauTTS) and the wrapper version label (`WrapperUpdatePolicy.BuildVersionLabel`). One
  Start/Stop button (only for an installed local engine; `EngineStartStop.Toggle`, guards = the Engine tab's) and
  "Engine settings" (switches to Engine). Reachability via `EngineStartStop.CachedReachability` (5 s kick throttle).
- **Playback** (Enabled, global volume slider; moved here from the Settings overview) and **What is voiced**
  (Dialogue, Battle dialogue, NPC Bubbles, Chat dimmed without live gen, "Details in Settings" = Settings overview)
  side by side. These bools are also on the Settings pages and behind `/ekt*`: `SyncSharedCheckboxes` runs each frame
  and `ConfigCheckboxSync.NeedsWrite(key, value)` lets `SetValueSilent` run only once per change.
- **Last spoken line**: `CurrentMessageChanged` (any thread, also while closed) stores the message under a lock,
  `OnUpdate` renders a newer version. `HomeView.ShouldReplaceLastLine`: only a live line with a named speaker; character
  page play/regenerate (`VoiceMessage.FromClipManager`), self-test lines and voice previews never replace it. Title
  "name - race - gender - voice" (unknown parts left out, bubble "BB"/"BB-" prefix stripped), text one line
  (`OneLineText`), empty text `HomeView.EmptyText`. "Edit this character" resolves the mapped NPC/player by name +
  language now (`CharacterTarget.Resolve`; dimmed when none, e.g. after a reset) and opens its character page
  (`OpenCharacter(target, HomeEditCharacter)`).
- **Footer**: "Version x", "What's new" (`NativeChangelogWindow.ShowWhatsNew`), "Discord", then the hint
  `HomeView.CommandHint`.

### Settings overview and section pages
- One rule in `Helper/Functional/SettingsPageView` (pure): `OverviewSections(liveGen)` (dialogue, bubbles, chat only with live generation, 3d, text, storage, reset, developer; the Help page is gone: Discord and a command hint are in Home's footer, the command list is gone), `OverviewNeighbor` (wraps; from a drill-down: first/last section), drill-downs `ParentOf`/`IsDrillDown`/`BackTarget`/`TitleKeyOf`, `PageAfterModeChange`, `NodeShown(kind, dev, liveGen)`, `Summary(id, config, liveGen)` (localized, ", " separators, long folder keeps its tail, blank folder = "No audio folder"), `RangePercent` (shared by the slider and the 3d summary), `EntriesFor(ResetTarget, ...)`, `ChannelColumns` (3/2/1 chat columns by measured label width).
- The overview (section rows only; the Enabled + volume row moved to Home) and every page are their own `ScrollingListNode`; a page header (Back, title, Previous, Next) sits above the shown page. `ShowSettingsPage(id)` stores the page (null = overview) even while another top tab is active, so the page survives a tab switch; every switch sets `_collisionListStale` and re-flows the shown panel once.
- Every node goes through `AddSettingsNode(page, node, kind)`; `ApplySettingsNodeConditions` runs only on a `(liveGen, dev)` transition and re-flows each changed panel once. DevOnly: alias checkbox, "Reload remote mappings"; LiveGenOnly: "Voice chat in 3D space".
- Summaries: written on show and at most every `SummaryRefreshMs` (1 s) while the overview is shown, a label only when its text changed, visibility after the text, `OneLineText` + ellipsis flag for width.
- One "Audible range" slider (`Voice3DAudibleRange`), enabled when dialogue in 3D, live-gen chat in 3D or bubbles is on. One "Reset mapping" dropdown (`ResetTarget`) + button; confirm via `ResetConfirm` (injected `TimeProvider`, Press = Arm/Run, `ExpireIfDue`), the wipe button has its own instance. The batch lock dims the Storage controls.
- **Pronunciation drill-down** (`SettingsPageView.Pronunciation`, parent Text, title "Pronunciation list"): opened by the LiveGenOnly button at the end of the Text page; header without Previous/Next, Back returns to Text; dropped to the overview when live generation goes off. Its nodes (`NativeConfigWindow.Phonetics.cs`, code names `Phonetics*`) are top-level, below the page header, shown only while it is the shown Settings page (`PronunciationShown`).
- The Detect Language API key input is an E2E secret root (`IE2eSecretRoots`): `AtkTextCollector` never reads its text.

### None-mode tab gating (`HasLiveGeneration == false`)
Three TabBarNodes follow the same gate — anything that depends on a live backend (no audio-file fallback) is hidden when `Configuration.Alltalk.InstanceType == None`. Each tab bar only rebuilds when its snapshot flips, so radios aren't disposed/recreated every frame (top tabs: `(bool LiveGen, bool Dev)? _topTabsSnapshot`, so a flip of either rebuilds once; the others a `bool? _xxxLiveGenSnapshot`):

- **Top-level tabs** (`BuildTopTabs`): `Voices` hidden; Home, Characters, Engine, Settings always present; `Developer` follows developer mode, not the live-generation gate.
- **Settings sections**: the Chat row and page and the pronunciation page are absent (`SettingsPageView.OverviewSections(liveGen)`), previous/next skip Chat, an open Chat or pronunciation page falls back to the overview (`PageAfterModeChange`).
- **Logs sub-tabs** (`BuildLogsTabs` in `NativeConfigWindow.Logs.cs`): `LogTabs` array carries a `LiveOnly` flag — `Chat`/`Cutscene`/`Choice`/`Backend` are LiveOnly and hidden in None mode. All sources share ONE recycled list (`_logsList`); the per-source arrays (dirty flags, remembered first entry, last-built filter, E2E scroll views `_logsListViews`) keep their full size so `OnLogUpdated`'s source→index lookups stay valid; only the visible tab buttons shrink. The options row (4 checkboxes + Clear), column header and filter inputs are built once in `SetupLogs` (no collapsible section any more); their handlers read the active source at click time, a sub-tab switch sets the checkboxes with `SetValueSilent`. `LogUpdated` is subscribed in the ctor (it was re-subscribed on every `OnSetup`). `ILogService.GetLogsForSource` returns its live, uncapped list (grows until "Clear logs"); `LogListView.Filter` copies it. Background log writes continue, so history is preserved across mode switches. Tab labels are English `Loc` keys: always go through `LogTabLabel(i)` (= `Loc.S`), for `AddTab` **and** every `SelectTab` (BuildLogsTabs + the E2E sweep `tab:developer/*`) — a raw `LogTabs[i].Label` in `SelectTab` misses the translated tab.

Active-tab restoration after a rebuild: if the previously-active tab is still visible, re-select it; otherwise snap to `DefaultTab` (Home). This also covers the Developer tab vanishing when developer mode goes off. `TabBarNode.SelectTab` only updates the radio visual — panel visibility must still be applied via the corresponding `Show*Panel(index)` call.

## Developer mode (`Configuration.DeveloperMode`, plan `2026-12-11-ui-developer-mode`)
One rule, `Helper/Functional/DeveloperModeView`: `IsDevOnlyWindow`/`CanOpen` (Game Data Tools, game-voice characters list + detail), `MainTabs`, the tab index constants, `ShowsDevControls`, `OperationRunning`, plus the English text constants. Windows, `/ekdata` and the E2E probe ask there. Default off for every player.
- **Checkbox** on Settings › Developer (`NativeConfigWindow.DeveloperMode.cs`). While `IWindowManager.DevOperationRunning` (batch job, audio package job, Game Data Tools attribution repair via `NativeGameDataToolsWindow.IsBusy`) it is dimmed and a click is refused; `UpdateDeveloperMode` puts the tick back.
- **Mode off:** Developer tab gone; the dev-only windows cannot open (toggles, buttons, `/ekdata` prints `GameDataToolsChatLine`, E2E probe `Open` answers `"<id> needs developer mode"`) and `NativeWindowManager.OnFrameworkUpdate` closes them (and the characters confirm popup) each frame while the mode is off.
- **Hidden dev controls** (`ApplyDevControls`, once per mode transition, each with the re-flow of its panel; `_devControlsSnapshot = null` after `OnSetup`): "Reload remote mappings" (Reset Data page), alias-variants checkbox (Storage and sharing page; `AutoGenerateShareableAliases` keeps working when stored on), Whisper + voice-actor-change checkboxes (game-voice panel), "Game voice characters..." (Voices toggle row, `LayoutVoicesToggleRow`). Elsewhere: EK local custom data row + Install Test (`echokrautts-builder.md`), character page game voice button (`characters-page.md`, `game-voice-characters.md`). Handlers check the mode again, a stale click opens nothing.
- **Voice pack** (`NativeConfigWindow.VoicePack.cs`, moved from Game Data Tools): "[+] Voice pack" shares the Voices toggle row with "[+] Game voice reference" (half width each; expanding one collapses the other; either covers the voice list). Target `VoicePackTarget.For(config)`: the active engine's voice folder when it runs locally (wiped by the pack service), else `<LocalSaveLocation>/Voices`. `NeedsConfirm(target, FolderHasFiles(...))` opens `EKVoicePackConfirm` (`VoicePackConfirmWindow`, in `OwnedWindows()`); the confirm re-reads the target. Button dims during a foreign batch job, stays usable as Stop for its own run. After a successful download `_backend.RefreshBackend()` remaps and the voice list rebuilds. Failure text `PlayerStatusFailed` = "Failed - details in the Dalamud log (/xllog)." (the Developer tab may be hidden).
- **Audio package** (`NativeConfigWindow.AudioPackage.cs`, moved from Game Data Tools): "Audio package" group at the end of Settings › Storage and sharing, works in every mode incl. None / audio files only. Path input defaults to `PackagePaths.DefaultPackagePath(LocalSaveLocation)` (`<LocalSaveLocation>/echokraut-audio.ekpack`, plain file name without a save location), language dropdown, Export/Import; one service serialises both directions, so both buttons dim while either runs. Own progress bar and output line.
- E2E: `ui:dev-off` and the per-part mode switch, `docs/claude/services/e2e-run-ui.md`.
