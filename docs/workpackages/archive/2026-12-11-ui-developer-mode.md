# UI redesign wave 1: developer mode hides maintainer tooling

Implementation plan: [2026-12-11-ui-developer-mode](../plans/2026-12-11-ui-developer-mode.md)

## Goal

A normal player no longer sees maintainer tooling. A new setting "Developer mode" (default off, a checkbox
in Settings > General) gates everything of category M in `.claude/ui-redesign/echokraut-ui-inventory.md`.
The one-off Player Name Cleanup tool is removed. The player-facing tools that lived only in Game Data Tools
(voice pack download, audio package import/export) move into the configuration window so they stay
reachable without developer mode. Wave 1 of `.claude/ui-redesign/echokraut-ui-structure-proposal.md`.

Terms: user-facing "Developer mode"; code `DeveloperMode` / `DeveloperModeView`; docs "dev-only".
"Sweep step" = side-effect-free `IE2eSweepable` step; "control" = pick/action of the controls part.

## Starting point

- Wireframes (TARGET state, approved 2026-12-10): https://claude.ai/artifact/1jrZYPwbtcBBnJ3geLhJ2W, linked in
  `.claude/design.json`. The Settings screen shows audio package Export/Import under "Storage and sharing";
  it has no developer-mode control yet. There is no Voices screen (voice pack belongs to "Voices > Voice
  sources" in the proposal).
- Configuration window: `NativeConfigWindow.BuildTopTabs(liveGen)` (Settings/Voices/Phonetics/Logs) is
  rebuilt on a transition through `_topTabsLiveGenSnapshot` (`NativeConfigWindow.cs:762-767`); keepActive
  at `:527-529`. The window has a gear to Game Data Tools (`:486`), "Reload remote mappings" (`:1134`),
  "Auto-generate shareable alias variants" (`:1345`); batch dim of backend widgets `:753-758`. Since
  engine-uninstall the ctor takes `Action openEngineStorage` (`:285`, passed to the builder `:1482`).
  `NativeConfigWindow.GameVoice.cs`: "Game voice characters..." button (`:78`, in the toggle row with
  `_gvToggle` `:79`), Whisper (`GameVoiceBatchWithAsr`, default on, `:122`), detect voice-actor changes
  (`GameVoiceBatchDetectChanges`, `:124`); the GV panel covers the voice list when expanded (`:72-84`);
  voice list search/header/list sit at absolute `GvToggleHeight` offsets (`NativeConfigWindow.VoiceSelection.cs:47-50`).
  `Echokraut/Windows/CLAUDE.md` > Voices tab: one more control in that KTK section once made the last ones vanish.
- `NativeEchokrauTtsBuilder` (static; Backend tab and wizard): `AllNodes` (`:114`) lists `CustomModelUrlInput`,
  `CustomVoicesUrlInput`, `InstallCustomDataRow`; visibility contract `LocalInstanceNodes.IsShownFor(node, config)`
  (`:132`) and re-flow key `LayoutKey(config)` (`:142`); Install Test via `UpdateTestInstallButton`
  (`:302-315`, shown only while `TestInstallAvailable`). The last node of the Local section is the
  start/stop row with the engine-uninstall button "Engines and disk space..." (not dev-only, shown with
  `LocalInstall`); the `ui` stage checks Start, Stop and that button (`UiStage.cs` `StartStopRowProblems`),
  so hiding the custom-data nodes above it must keep that row visible (KTK last-controls risk).
  `EchokrauTtsInstanceService.cs:937-941` skips the
  voice-pack download on a fresh install when `CustomVoicesUrl` is set.
- Game Data Tools (`NativeGameDataToolsWindow`, `/ekdata` `CommandService.cs:53` HelpMessage "Opens the
  Game Data Tools window", gears in config and VCM `NativeVoiceClipManagerWindow.cs:354`): sections Harvest,
  Voice Pack (`:295`), Attribution Repair, Player Name Cleanup (`:120-132`, `:332-358`, handlers from `:1028`,
  `_retokenizeCts` dispose `:218-219`), Import / Export (`:411`), Quest Lua Debug, Assign game voices.
  Voice Pack and Import/Export share the window's top `StatusProgressBar` (`:100-104`), terminal status +
  `_statusLock` (`:165-168`), `ProgressChanged` subscriptions (`:199-200`, unsubscribe `:207-209`),
  `UpdateProgressBar` arbitration (`:610-638`), package output drain + dim (`:527-547`),
  `DefaultPackagePath` (`:718-723`), `ResolveVoicePackTarget` (`:872-881`), `StatusFailed` "see logs" (`:36`).
  `NativeWindowManager.ToggleGameDataTools` refuses in None mode (`:400`); `CommandService.ToggleGameDataToolsUi`
  routes to the wizard while `FirstTime`. `IBatchModeService` counts a voice-pack download as a batch op.
- Game-voice character editing: `NativeGameVoiceCharactersWindow` (+ its `ConfirmWindow`) and
  `NativeGameVoiceCharacterDetailWindow`, opened from the Voices tab, Game Data Tools, the VCM
  (`openGameVoiceCharacter`, `ShowSearch`) and `NativeNpcEditWindow` (resolution text + button that opens or
  CREATES a character, `:299-306`, handler `:419/467`, E2E action `NpcEditGameVoice` `:394`; fixed y-layout `:290-329`).
- E2E probe: `NativeWindowManager.OnProbe` case `Open` calls `window.Open()` directly (`:267-272`) for every
  window of `TopLevelWindows()` (`:313-322`, now incl. `EKEngineStorage` + its confirm popup); `E2eUiDriver.cs:66` uses it for every `OpenAsync`. This bypasses
  every Toggle gate today (also the None-mode one).
- Player Name Cleanup backend: `IDatabaseService.RetokenizePlayerNames` (`:136`), `DatabaseService.cs:1238-1386`
  (helpers `CollectRetokenizeCandidates`, `RetokenizeOne`, `MergeGenerations`, `Truncate`, used nowhere else),
  `PlayerNameRetokenizeResult`, `Echokraut.Tests/RetokenizePlayerNamesTests.cs`. `PlayerNameTokenizer` stays
  (`VoiceMessageProcessor.cs:641-642`, `DialogContinuationService.cs:121`). Loc keys `"Dry Run"` and
  `"Press Dry Run to scan the database."` are shared with Attribution Repair and stay.
- E2E: the `ui` stage sweeps Config, VCM, Game Data Tools, Game Voice Characters (+ details)
  and since engine-uninstall `EKEngineStorage` (`UiStage.Sweep.cs:17-18`, clamp `:26-27`); `UiStage.Controls.cs:36` `PickWindows` includes Game Data Tools for the
  Import/Export pick (`:62-64`, `ImportExportToggleStep`); `UiStage.cs:181` checks that `/ekdata` opens Game Data
  Tools; parts resume after a self-reload (`UiStage.cs:139-147`); options are set through `E2eOptions.Set`
  (`UiStage.Controls.cs:462`). `GameVoiceStage.Windows.cs:87-124` uses the Assign section,
  `GameVoiceStage.Automatic.cs:46` opens GV windows. The E2E runs on a wiped config (`E2eStartupReset.cs:137-142`),
  so developer mode starts off; a resumed part keeps the saved value.
- Tester checklist `Testing/checklist.json`: items `pn-cleanup`, `pn-cleanup-nologin` (removed tool),
  `voice-pack`, `voice-pack-manual`, `vp-language-pack`, `pkg-export`, `pkg-import` (moved), and behind developer
  mode now: `harv-scripted`, `harv-no-devtext`, `harv-no-menu-text`, `harv-alias-candidates`, `harv-clear-npcs`,
  `gv-characters-window`, `gv-automatic-speakers`, `gv-token-filter`, `gv-detail-first-tab`, `gv-disguise`,
  `gv-npc-edit-line`, `ui-logs-scroll`, `ui-lists-tabs-click`, `ui-lang`. `docs/pre-release-ingame-checklist.md` section 8
  and lines 29/326 name Game Data Tools / `/ekdata`. `README.md:67` (`/ekdata`), `:135` (Logs).

## Scope

1. `Configuration.DeveloperMode` (bool, default false).
2. Checkbox "Developer mode" + one-line hint at the end of Settings > General, always visible. While
   a developer operation runs, the checkbox is dimmed and its handler refuses (so no dev job is orphaned by
   closing its window). One source: `IWindowManager.DevOperationRunning` = `IBatchModeService.IsActive` (harvest,
   voice pack, game-voice index) OR `IAudioPackageService.IsRunning` OR `NativeGameDataToolsWindow.IsBusy`
   (Attribution Repair dry run/apply, Assign game voices, Quest Lua Debug); the config window receives it as a
   ctor `Func<bool>` from `NativeWindowManager` (decision 2026-12-11).
3. One pure policy `Helper/Functional/DeveloperModeView`: `CanOpen(windowId, dev)` / `IsDevOnlyWindow(id)`
   (Game Data Tools, Game Voice Characters, Game Voice Character Detail), `TopTabs(liveGen, dev)` returning the
   ordered (index, label key) pairs that both `BuildTopTabs` and `NativeConfigWindow.E2eSweep` use, and
   `ShowsDevControls(config)`. No window hard-codes the rule a second time.
4. With developer mode off:
   - Logs tab absent; an active Logs tab falls back to Settings. One snapshot of `(liveGen, dev)` drives the rebuild.
   - Game Data Tools, Game Voice Characters and Detail cannot be opened by any path: Toggle/Open methods,
     `/ekdata`, every button, and the E2E probe (`OnProbe` `Open` answers `"<id> needs developer mode"`).
     While the mode is off the window manager closes any open dev-only window (and its popups, e.g. the GV
     list's ConfirmWindow) every frame.
   - Their buttons are hidden: config gear, VCM gear (backend status label shifts left), Voices-tab
     "Game voice characters..." (the GV toggle widens), Game Data Tools' own link, NPC Edit button (its slot
     collapses: Save/Cancel move up 36 px). `NativeNpcEditWindow`'s handler refuses itself while off and the
     `NpcEditGameVoice` action is registered only while on. The NPC Edit resolution text stays (read-only info).
   - `/ekdata` prints one localized chat line ("Game Data Tools are part of developer mode: Settings > General
     > Developer mode."); its HelpMessage, the "Available commands" list and README say "(developer mode)".
   - Builder (Backend tab and wizard): custom model URL, custom voices URL, Install only custom data hidden via
     `IsShownFor`; `ComposeLayoutKey` includes the mode (re-flow on toggle); Install Test needs
     `TestInstallAvailable && DeveloperMode`. When the mode is off and a custom URL is stored, the builder
     shows one hint line "Custom model/voice data is set (developer mode)."
   - Config window: Whisper check, detect voice-actor changes, Reload remote mappings and the alias-variant
     checkbox hidden (visibility + the panel's re-flow call).
   - Player-visible "see logs" texts reachable without developer mode point to the Dalamud log (`/xllog`)
     instead. Exact new keys: `"Failed - details in the Dalamud log (/xllog)."` (the config window's copy of
     `StatusFailed` for voice pack and packages, and `NativeNpcEditWindow.cs:493`) and
     `"Index build failed, details in the Dalamud log (/xllog)."` (`NativeConfigWindow.GameVoice.cs:274`).
     `"Failed — see logs"` (`Loc.cs:803`) stays for the dev-only Game Data Tools.
5. Hidden settings keep their stored value and keep working (decision 2026-12-10).
6. Moves (target layout, recorded in `docs/claude/windows/config-window-and-wizard.md`):
   - Voices tab: the toggle row holds "[+] Game voice reference" and "[+] Voice pack"; an expanded panel covers
     the voice list exactly like `_gvPanel`, expanding one collapses the other; search/header/list offsets
     come from one constant. The Voice Pack panel has its own `StatusProgressBar` + status line, subscribes to
     `IVoicePackService.ProgressChanged` in the config window ctor and unsubscribes in `Dispose`; its Stop
     button is exempt from the batch dim. When the target is a local engine voice folder the panel says
     "Replaces the voices in {0}." and Download asks through a `NativeConfirmWindow` (owned by the config window,
     listed in `OwnedWindows()`) when that folder is not empty; cancel downloads nothing (decision 2026-12-11).
     After a successful download the voice list rebuilds
     (`_vsVoicesNeedRebuild`, unless the voice sync already fires `RefreshSelectables`; verify which).
   - Settings > Storage: section "Audio package" with path, language, Export, Import, own progress + output,
     same `IAudioPackageService` subscription rule. Available in every mode, also None (behaviour change:
     before, Game Data Tools refused to open in None mode; stated in the changelog).
   - `ResolveVoicePackTarget` -> `Helper/Functional/VoicePackTarget`, `DefaultPackagePath` ->
     `Helper/Functional/PackagePaths` (pure, tested).
   - Game Data Tools keeps its own progress bar for the remaining dev sections.
7. Player Name Cleanup removed: UI, DB method + helpers, result type, its test file, its Loc keys
   (Player-Name-specific only), checklist items `pn-cleanup*`, the `dialog-pipeline.md` paragraph (one line
   "The one-off player-name database cleanup tool was removed in 0.20.0.1." instead; docs never name the removed
   tool or method). Historical changelogs stay untouched.
8. E2E follows the mode (details in T5).
9. New strings DE/FR/JP; removed strings deleted.
10. Changelog EN/DE + version bump; tester checklist, pre-release checklist, README, site; design synced.

## Out of scope

- Main-window shell, Home/Characters/Voices/Engine pages, the Developer tab itself (waves 3-6). Wave 1 only
  hides and moves.
- Settings merge, one 3D slider, removing duplicates (wave 2).
- "Clear mapped NPCs / players / bubbles": category M in the inventory, but the target keeps them for players
  under Settings > Reset (wave 2). They stay visible.
- Behaviour of Harvest, Attribution Repair, Quest Lua Debug, Assign: unchanged, only behind the gate.
- `/ekdev` command (decision 2026-12-10).
- Findings to triage separately: `NativeConfigWindow.cs:835` `showNone = isAlltalk && isNone`;
  `NativeConfigWindow.cs:1481` AllTalk `IsCudaInstalled` passed to the EK builder; Test button result texts
  not localized.

## Acceptance criteria

- [x] `Configuration.DeveloperMode` defaults to false; a minimal real old config JSON without the field,
      deserialized with the settings Dalamud uses, yields false (`ConfigurationDeveloperModeTests`).
- [x] `DeveloperModeView` tests: `TopTabs` for all four (liveGen, dev) combinations, `CanOpen` for the three
      dev-only ids and `OwnedWindowIds.EngineStorage` (not dev-only) in both modes, `ShowsDevControls` both modes (concrete values).
- [x] Mode off: the E2E probe `Open` of each dev-only window returns the "needs developer mode" error and the
      window stays closed (E2E dev-off part); `/ekdata` prints the exact localized line and raises no event,
      mode on raises it, FirstTime still goes to the wizard (`CommandServiceTests`).
- [x] Mode off: no Logs tab, the four builder dev controls and the four config dev controls are not visible,
      no gear/button to a dev-only window is visible, the NPC Edit action is not registered (E2E dev-off part,
      plus builder tests with concrete values: `CustomDataShown`, `TestInstallShown`, `CustomDataHintShown` per
      mode, `ComposeLayoutKey` differs for dev on/off and for the hint on/off).
- [x] Hidden settings still apply: `VoiceClipManagerServiceTests` shows `AutoGenerateShareableAliases = true`
      still generates aliases with developer mode off.
- [x] Turning the mode off closes an open dev-only window within a frame; turning it on shows everything again
      without a reload (E2E dev-off part, both directions); the checkbox refuses while `DevOperationRunning` is
      true, and `DeveloperModeView.OperationRunning` is true for each covered operation (batch op, audio
      package, GDT busy) and false when none runs (unit test, concrete inputs).
- [x] Voice pack download from the Voices tab and package import/export from Settings > Storage work without
      developer mode, each with its own progress; the voice list shows the downloaded voices afterwards;
      Game Data Tools no longer contains them; `VoicePackTargetTests`, `PackagePathsTests` green.
      Run 20261211-155433 (2026-12-11, ui 19 pass / 0 fail / 2 skip): `ui:voice-pack` (260 voices listed) and `ui:audio-package` (export + import in Audio Files Only) pass.
- [x] Voice pack into a non-empty local engine voice folder shows "Replaces the voices in <folder>." and asks
      first; cancel leaves the folder unchanged (pure decision `VoicePackTarget.NeedsConfirm` tested for empty,
      non-empty and non-engine targets; the confirm path once in the E2E or by screenshot).
      Run 20261211-155433 (2026-12-11, ui 19 pass / 0 fail / 2 skip): `ui:voice-pack` saw the question, Cancel left the folder byte for byte.
- [x] In the game the last control of the Voices tab panels, of the Storage tab and of Settings > General
      (the developer-mode checkbox, also asserted by the E2E dev-off part after scrolling to the end) is visible (manual check by
      screenshot in the E2E run report; if a control vanishes: stop and report).
      Evidence changed by developer choice 2026-12-11: E2E part `ui:panel-ends` scrolls each panel to its end and
      requires its last control in the clip, replacing the screenshot. Run 20261211-155433 (2026-12-11, ui 19 pass / 0 fail / 2 skip): `ui:panel-ends` and `ui:dev-off` pass.
- [x] Player Name Cleanup gone: `grep -rn "Retokenize\|PlayerNameRetokenize\|Player Name Cleanup\|Apply Cleanup"
      Echokraut Echokraut.Tests docs/claude --include=*.cs --include=*.md` has no hit outside
      `Resources/Changelogs/`; `"Dry Run"` keys still present; `PlayerNameTokenizerTests` unchanged and green.
- [x] Every new string has DE, FR and JP translations (`LocAssert.Translated`).
- [x] `OwnedWindows()` and `TopLevelWindows()` lose no window in the diff; the E2E `ui` snapshot lists every window id.
- [x] E2E stages `ui` and `gamevoice` green on the plan branch (run date in the report). Run 20261211-133936 (2026-12-11): 40 pass / 0 fail / 5 skip.
- [x] Design: Settings wireframe shows the developer-mode checkbox; `design-cli synced` recorded.
- [x] `Testing/checklist.json` (version, removed `pn-cleanup*`, moved/dev hints with `"new": true`),
      `docs/pre-release-ingame-checklist.md`, README, site updated; changelog EN/DE + version bump;
      `VERIFY_LEVEL=quick node .claude/verify.js` green on the final tree.
- [x] CLAUDE.md files and the listed docs describe developer mode and the moved sections.

## Post-merge checks

- E2E stages `ui` and `gamevoice` on the gaming PC with the merged `main` green.

## Open questions

- None. Decided 2026-12-10: checkbox in Settings (not `/ekdev`); Game Data Tools fully dev-only with Voice Pack
  and Import/Export moved; hidden settings keep their values; implemented after engine-uninstall.
  Decided in the plan (developer to confirm with the OK): checkbox refuses while a batch/dev op runs;
  Import/Export also in None mode; "see logs" texts point to `/xllog`; hint line for stored custom URLs.
