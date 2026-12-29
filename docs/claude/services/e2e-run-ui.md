# In-game E2E run: own windows (stage `ui`, B5 + C1-C4)

Moved verbatim from `e2e-run.md` on 2026-11-26 (size budget); the C1-C4 parts below are new. Never loads by itself.

**Own windows (B5)**, `Stages/UiStage.cs` + `UiStage.Sweep.cs` (stage `ui`, after `scenarios`, needs `first-time`, E2E config only): drives the windows through `E2eUiDriver` → `IOwnedWindowsService.Probe` (the window manager answers on the framework thread; texts read from the ATK tree by `Windows/E2eUi/AtkTextCollector`), judgements in `E2eUiChecks` (unit-tested). Parts `ui:dev-off` (`e2e-run-ui-pages.md`), `ui:commands` (`ICommandManager.ProcessCommand`, developer mode on: the main window route of plan 2026-12-12-ui-main-shell: `/ek` opens `OwnedWindowIds.Config` on Home (`UiStage.HomeProblem`: "What is voiced" + "Last spoken line" shown), `/ekttalk` while Home is shown flips its Dialogue checkbox and back (judged through `expect:home:dialogue:on|off`, a guarded command of the window accepted only while Home shows that value; the probe has no checkbox control), `/ekconfig` on the open window = still open on the Settings overview (`OverviewProblems` empty), `/ekconfig` again = closed; then `/ekfirst` `/ekdata` open + close their window, the seven `/ekt*` toggles flip and flip back), `:alias` (`/echokraut` registered — the tester checklist `inst-cmd` names it), `:backend-reopen` (Engine tab labels = every `Loc.S(key)` shown below the tab row (`E2eUiChecks.BelowTabRow`, marked by the tab label "Home": the tab label "Engine" is also the plain engine line's caption and would mask a lost row), read with the Advanced fold collapsed, then the fold opened (`section:ek-advanced:open`), close + reopen: the fold is collapsed again (`[+] Advanced`, no fold option shown) and the labels are identical; `SectionProblems(state, foldOpen)`: "Local instance" header, no "Remote connection" header in Local, install and start/stop rows, the toggle in the expected state, with the fold open only the engine's options per `EngineOptionScope`), `:engine-dropdown` (TTS model dropdown, outside the fold: opened list read top to bottom = `TtsEngineAvailability.ForConfig`, the same source as the builder; none cut off), `:engine-choice` (`UiStage.EngineChoice.cs`: engine selector per `EngineChoiceView.SelectorShown`: AllTalk the engine = `backend` declared as a dropdown case and its label shown, else the plain line "Engine: EchokrauTTS" and no case/label; `action:mode-click-selected` adds no `"{engine} instance type:"` Backend log line of `SwitchInstanceTypeAsync` within `absentWait` (`E2eUiChecks.InstanceTypeLines` over the entries added since a snapshot) and the mode stays; only when AllTalk is the run's own engine `action:engine-request:echokrautts` must open `EKEngineSwitchConfirm` with "Switch from AllTalk to EchokrauTTS?" and its close (= Cancel) keeps AllTalk, else noted as not run (a switch there reconnects the backend; the confirming answer is judged in `:wizard`)), `:omnivoice-steps` + `:omnivoice-old-installer` (`UiStage.OmniVoice.cs`, release test plan R2b; only EchokrauTTS Local with engine `omnivoice`, else skipped), `:wizard` (`/ekfirst` on a finished config: Back to step 0: "Choose your TTS engine:", "AllTalk" and "EchokrauTTS" shown exactly when `EngineChoiceView.SelectorShown(engine at start)` (`EngineRowProblems`); then AllTalk set through `RestoreEngine(Alltalk)` (config only, the wizard needs no AllTalk backend): engine row shown, `action:wizard-engine:echokrautts` opens `EKWizardEngineSwitchConfirm` with the question, its close (= Cancel) keeps AllTalk, again + `action:wizard-engine-switch-confirm` = EchokrauTTS and the row gone, `RestoreEngine(original)` in `finally`; Remote → only the EK remote section, "Test connection" against the configured URL → "Connection successful", Next → summary; engine (`RestoreEngine`, never `ChooseEngine`, which refuses AllTalk on an EchokrauTTS config) and mode put back in `finally`), `:sweep` (every `IE2eSweepable` step of config (incl. the Characters list and page), Game Data Tools, the game-voice characters (+ the detail window its first row opens) and engine storage under `E2eFrameMonitor` op `ui-sweep`; a step error, a window that closes or a frame > 1000 ms fails), `:clamp` (pushed 80 % off bottom-right and top-left → ≥ 50 % per axis visible), `:loc` (non-English client: a seen text that is a `Loc` key with a different or no translation; texts the probe marks `Verbatim` stay out: data a window shows as it is, reported by the window through `IE2eVerbatimTexts` (today the Developer tab's log rows, English by rule; run 20261205-030131 failed on the log message "Done")), `:changelog` (last: `LastSeenChangelogVersion` = `IChangelogService.PreviousVersion()` → self-reload (`E2eSelfReload`, phase unchanged, marks `ui-changelog*`) → popup opened by itself, title + subtitle `Echokraut <version>`, only this version unseen, no wizard → its "I've read it" step → reload → neither popup nor wizard within 10 s; the engine is waited for after each reload). `first-time` also reports `first-time:auto-open` (the wizard opened by itself after the reset reload). Sweep steps never change a setting (user decision 2026-11-25).

## Part selection
- `ui:<part>` in the stages list runs single ui parts: rules and limits in `docs/claude/services/e2e-run-host-platform.md` > Part selection.

## Controls (C1-C4, 2026-11-26)
- Probe kind `Controls` (`IOwnedWindowsService.Probe` → `E2eSweepSteps.Controls`): `OwnedWindowControl(Name, Kind, Options,
  Selected, Min, Max, Value)` for `Pick` (dropdown), `Slider` (value read from the game's component), `List` (a recycled
  list through `IListScrollView`: `Min` = first visible row, `Max` = total rows, `Value` = visible rows; steps
  `list:<name>:end|start`, prefix `list:` because it targets a list control, `scroll:<panel>:end` stays for scroll panels;
  names `voices`, `phonetics` (on the drill-down page `page:settings/pronunciation`), `developer/<TextSource>` (answers only while that source is the active sub-tab, total 0 for one
  frame after the tab step), `characters` (main window Characters list, NPCs or players by the Show pick), `clips` (the
  character page: rows = clips + one header per quest-type group); the `Pages` kind is
  gone with the page bars, plan 2026-12-05-recycled-lists-rest), `Input` (search field text), `Button` (`Value` 1/0 = `NodeState.IsEnabled`, what the
  window's `Dim` last applied). Never listed in `Names`, so the side-effect-free sweep never runs them. Steps:
  `pick:<name>:<index>` (Uncollapse → `SelectedOption` → the window's `OnOptionSelected` → `RefreshLabel` → Collapse, the
  path of a click), `slide:<name>=<value>` (`Value` setter + `OnValueUpdate`, like a drag), `type:<name>=<text>` (component
  text + `OnInputReceived`), `Command(prefix, Action<string>)` for clicks with an argument
  (`OwnedWindowActions.EditCharacter(name)` / `ToolbarCharacter(name)` / `CharacterSet*` / `VoicePageOpen(key)` /
  `VoicePageSet(field, value)` on the main window). Parser: `E2eSweepSteps.ParseControlStep` (unit-tested).
- What may be a control: a pick only where it has no lasting effect (Characters Show / Quests filters, GDT quest type /
  package language). The character page writes at once: its fields are read through read-only controls
  (`character-voice` label, `character-race`/`character-gender` enum name, `character-volume` "0".."200",
  `character-enabled` "on"/"off") and changed only by `game-voice:npc-edit` through the `CharacterSet*` actions, which
  puts the original back. Config sliders save at once: allowed on the E2E config (user
  decision 2026-11-26) when the original is in `touchedOptions` first and comes back. Backend/engine/Pocket dropdowns and
  the per-row voice pick stay out.
- `ui:controls`: every pick in `PickWindows` = Game Data Tools (quest type) and Config (`characters-show` and
  `characters-quests` on the Characters tab, `package-language` on the Storage and sharing page, `reset-target` on the Reset
  page; all view states, the reset button is never pressed; the step that shows each runs first (`ConfigPickSteps`),
  `page:settings/back` after a Settings page), max 8 per dropdown, then the original — holds
  and shows the entry (a dropdown scrolled out of its list is judged only on what it holds); the two sliders
  (`global-volume` on Home, `tab:home` first; `3d-range` on the 3D audio page, opened first and left with Back; `UiStage.ConfigSliders` names the step that shows each) to
  min/max/middle/original (shown value + option); then `3d-range` to a value it does not hold (`OtherSliderValue`), window
  closed + reopened: the slider shows it and `Voice3DAudibleRange` holds it; the options are restored after.
- `ui:lists`: `E2eListSeed` (120 `Echokraut Selftest NNN` NPCs, one clip each with quest types MSQ/Side/None in turn, 110
  clips on 001, 110 phonetics `EkE2ElistNNN`; every id in `CreatedIds` before the write, written **off** the framework
  thread — on it the 450 writes froze a frame for 2 s; mark `ui-seed`), then every list scrolled to its end and back
  (`ListWalkAsync` / `VoiceListWalkAsync`, judged by `ListScrollProblem`: first row at `total - visible`, last expected name
  shown, first not, back at 0), frame window per list (`ui-lists:<name>`): `voices` (oracle `_voices()`), `phonetics`
  (oracle `phoneticOriginals`), `characters` (oracle `npcNames` = plain names of the client language; the stage sorts the
  oracles itself with `StringComparer.OrdinalIgnoreCase`, never through the window helpers), `characters:players`
  (`pick:characters-show:<Players>`, oracle `playerNames`; none mapped = the list must count 0; Show back to NPCs),
  `clips` (`type:characters-search=Echokraut Selftest 001`, wait for `characters` total 1, `page:characters/page`, then
  the page's clip list: `UiStage.SeededPageRows` = 110 clips + 1 group header; ends `UiStage.SeededClipRange`, pinned
  against the seed by `E2eListSeedTests`), `developer/None` (step `tab:developer/None`; rows only, at least 1; "jump to bottom" off for the walk through
  `E2eOptions` `LogSource:None:JumpToBottom` in `touchedOptions`, up to 3 end steps because the run keeps logging). Full
  text: `text:clips:open-first` -> popup `OwnedWindowIds.TextView` body equals the stored clip text
  (`E2eUiChecks.FullTextProblem`); `text:developer:open-first` -> first line `HH:mm:ss  <title>`, second not empty
  (`LogEntryTextProblem`). The Voices parts read the list on its level (`WithVoicesListAsync`:
  `button:voice-sources:back` shows it from any level). All waits run on `UiStage`'s injected `TimeProvider` plus an attempt cap. Characters
  Quests filter (`characters-quests`, List totals of `characters`) between seeded count and "All". The seed stays for `ui:search`, which removes it. Cleanup knows
  `phonetic:<original>`; character removal shared in `SelfTestTraces.RemoveCharactersNamed`.
- `ui:lang` (C2): `Loc.Override(lang)` (internal, restores on dispose; a reload resets it via `Loc.Init`) for every
  plugin language; all windows reopened (nodes are built in `OnSetup`); Engine tab sections, engine dropdown
  (`EngineDropdownJudgement`, shared with `ui:engine-dropdown`), then `UiStage.LanguageRoundTabs` (Home, Characters list,
  Developer; verbatim log rows left out), the seeded character's page, GDT. Fails on an English fallback
  (`E2eUiChecks.Untranslated`) or a text still in the client language (`StaleLanguage`); window titles are excluded
  (`OwnedWindowState.Title`: set once when the window object is built at plugin load). Engine availability by game language
  still follows the real client.
- Language rounds (`ui:lang`, both OmniVoice parts) switch through `UiStage.ForeignLanguage`, never `Loc.Override` directly: texts read
  during such a round stay out of part `loc`, which judges the client language only (run 20261204-184819: the French
  "Dialogue", identical to the English key, failed `loc` in a German client).
- `ui:search` (C4): Voices tab search (name or note, `E2eUiChecks.VoiceMatches`), no-match → "No voices configured.",
  cleared → all; on the List control `TypeAndCountAsync` waits until the total equals the expected count (no-match = 0), so a
  stale total right after typing is never accepted; Characters search `Echokraut Selftest 01` (`UiStage.CharactersTerm`) →
  exactly 10, cleared → the full count. The Voices tab lists only voices; NPC voice reassignment lives on the character
  page (`game-voice:npc-edit`).
- `ui:gv-detail-first-tab` (before `sweep`; first open of the detail only in a run WITHOUT `game-voice`, which opens
  it earlier in the same load): game-voice opt-in on (options restored after), list window, `detail:characters:open-first`,
  wait up to `DetailLookupWait` for the effective-tokens line, snapshot; then `tab:npc-ids` + `tab:character`, snapshot
  again. Fails on a text only the first snapshot has, on a tab-1..5 label/placeholder, or on a missing `Display
  name`/`Comment`. With the opt-in off run 20261206-022651 did not reproduce the overlap the developer saw.
- Sweep: the `text:<list>:open-first` steps open the full-text popup; after each the sweep waits for it, counts its texts as
  seen (part `loc`; the body is verbatim) and closes it. Main window: before its steps `CharacterSweepSkipsAsync` opens the
  first row's page (waits for `characters` rows); no row = every page step skipped, no clip = `group:characters:toggle-first`
  and `text:clips:open-first` skipped, each with a note in the pass text. `UiStage.CharacterRetriedSteps` (page, toggle,
  text) are repeated while they refuse (data loads off the frame thread); the view toggles (`CharacterToggleSteps`) run a
  second time so the next step finds the view as before.
- Game voice characters (2026-12-05): `EKGameVoiceCharacters` is a swept top-level window; a table in `UiStage.Sweep.cs`
  maps list windows to their detail window, so the detail opened by the first row (`EKGameVoiceCharacterDetail`) is swept
  and closed too. Steps and controls: `docs/claude/windows/game-voice-characters.md`.
- Opt-in stage `bubble-wait` (`start.sh --bubble-wait MIN`, request `bubbleWaitMinutes` 1-30): the user places the
  character first; the stage only waits (`BubbleScenario.WaitAsync`, shared with `scenarios:bubble`); no bubble = fail,
  the line must name its speaker.
- C3 parts live in `GameVoiceStage.Windows.cs` (`game-voice:assign-window`, `:npc-edit`, `:after-reload`): see
  `e2e-run.md` › Game voice.

## Moved parts (size budget, 2026-12-14)
- `ui:reopen-lists`, `ui:characters`, Voices tab ids, `ui:voice-page`, developer mode, part order and the list seed, moved player tools, Settings pages: `e2e-run-ui-pages.md`.
- OmniVoice steps parts and probe geometry: `e2e-run-ui-omnivoice.md`.
- Text look in the probe, `ui:lang` layout, mode button colours, `ui:list-click`, `ui:batch-voiceless`: `e2e-run-ui-layout.md`.
- Part `ui:dropdown-close` and the `DropDowns` probe: `e2e-run-ui-dropdowns.md`.

## Host platform
Moved to `docs/claude/services/e2e-run-host-platform.md` (size budget): part `ui:host-platform`, its controls, the per-part outcome on a host without local hosting.
