# In-game E2E run: own windows (stage `ui`, B5 + C1-C4)

Moved verbatim from `e2e-run.md` on 2026-11-26 (size budget); the C1-C4 parts below are new. Never loads by itself.

**Own windows (B5)**, `Stages/UiStage.cs` + `UiStage.Sweep.cs` (stage `ui`, after `scenarios`, needs `first-time`, E2E config only): drives the windows through `E2eUiDriver` → `IOwnedWindowsService.Probe` (the window manager answers on the framework thread; texts read from the ATK tree by `Windows/E2eUi/AtkTextCollector`), judgements in `E2eUiChecks` (unit-tested). Parts `ui:dev-off` (below), `ui:commands` (`ICommandManager.ProcessCommand`, developer mode on: the main window route of plan 2026-12-12-ui-main-shell: `/ek` opens `OwnedWindowIds.Config` on Home (`UiStage.HomeProblem`: "What is voiced" + "Last spoken line" shown), `/ekttalk` while Home is shown flips its Dialogue checkbox and back (judged through `expect:home:dialogue:on|off`, a guarded command of the window accepted only while Home shows that value; the probe has no checkbox control), `/ekconfig` on the open window = still open on the Settings overview (`OverviewProblems` empty), `/ekconfig` again = closed; then `/ekfirst` `/ekdata` open + close their window, the seven `/ekt*` toggles flip and flip back), `:alias` (`/echokraut` registered — the tester checklist `inst-cmd` names it), `:backend-reopen` (Engine tab labels = every `Loc.S(key)` shown below the tab row (`E2eUiChecks.BelowTabRow`, marked by the tab label "Home": the tab label "Engine" is also the plain engine line's caption and would mask a lost row), read with the Advanced fold collapsed, then the fold opened (`section:ek-advanced:open`), close + reopen: the fold is collapsed again (`[+] Advanced`, no fold option shown) and the labels are identical; `SectionProblems(state, foldOpen)`: "Local instance" header, no "Remote connection" header in Local, install and start/stop rows, the toggle in the expected state, with the fold open only the engine's options per `EngineOptionScope`), `:engine-dropdown` (TTS model dropdown, outside the fold: opened list read top to bottom = `TtsEngineAvailability.ForConfig`, the same source as the builder; none cut off), `:engine-choice` (`UiStage.EngineChoice.cs`: engine selector per `EngineChoiceView.SelectorShown`: AllTalk the engine = `backend` declared as a dropdown case and its label shown, else the plain line "Engine: EchokrauTTS" and no case/label; `action:mode-click-selected` adds no `"{engine} instance type:"` Backend log line of `SwitchInstanceTypeAsync` within `absentWait` (`E2eUiChecks.InstanceTypeLines` over the entries added since a snapshot) and the mode stays; only when AllTalk is the run's own engine `action:engine-request:echokrautts` must open `EKEngineSwitchConfirm` with "Switch from AllTalk to EchokrauTTS?" and its close (= Cancel) keeps AllTalk, else noted as not run (a switch there reconnects the backend; the confirming answer is judged in `:wizard`)), `:omnivoice-steps` + `:omnivoice-old-installer` (`UiStage.OmniVoice.cs`, release test plan R2b; only EchokrauTTS Local with engine `omnivoice`, else skipped), `:wizard` (`/ekfirst` on a finished config: Back to step 0: "Choose your TTS engine:", "AllTalk" and "EchokrauTTS" shown exactly when `EngineChoiceView.SelectorShown(engine at start)` (`EngineRowProblems`); then AllTalk set through `RestoreEngine(Alltalk)` (config only, the wizard needs no AllTalk backend): engine row shown, `action:wizard-engine:echokrautts` opens `EKWizardEngineSwitchConfirm` with the question, its close (= Cancel) keeps AllTalk, again + `action:wizard-engine-switch-confirm` = EchokrauTTS and the row gone, `RestoreEngine(original)` in `finally`; Remote → only the EK remote section, "Test connection" against the configured URL → "Connection successful", Next → summary; engine (`RestoreEngine`, never `ChooseEngine`, which refuses AllTalk on an EchokrauTTS config) and mode put back in `finally`), `:sweep` (every `IE2eSweepable` step of config (incl. the Characters list and page), Game Data Tools, the game-voice characters (+ the detail window its first row opens) and engine storage under `E2eFrameMonitor` op `ui-sweep`; a step error, a window that closes or a frame > 1000 ms fails), `:clamp` (pushed 80 % off bottom-right and top-left → ≥ 50 % per axis visible), `:loc` (non-English client: a seen text that is a `Loc` key with a different or no translation; texts the probe marks `Verbatim` stay out: data a window shows as it is, reported by the window through `IE2eVerbatimTexts` (today the Developer tab's log rows, English by rule; run 20261205-030131 failed on the log message "Done")), `:changelog` (last: `LastSeenChangelogVersion` = `IChangelogService.PreviousVersion()` → self-reload (`E2eSelfReload`, phase unchanged, marks `ui-changelog*`) → popup opened by itself, title + subtitle `Echokraut <version>`, only this version unseen, no wizard → its "I've read it" step → reload → neither popup nor wizard within 10 s; the engine is waited for after each reload). `first-time` also reports `first-time:auto-open` (the wizard opened by itself after the reset reload). Sweep steps never change a setting (user decision 2026-11-25).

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
- `ui:lang` (C2): `Loc.Override(lang)` (internal, restores on dispose; a reload resets it via `Loc.Init`) for every other
  plugin language; all windows reopened (nodes are built in `OnSetup`); Engine tab sections, engine dropdown
  (`EngineDropdownJudgement`, shared with `ui:engine-dropdown`), then `UiStage.LanguageRoundTabs` (Home, Characters list,
  Developer; verbatim log rows left out), the first row's character page (skipped without a mapped character), GDT. Fails on an English fallback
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
- `ui:reopen-lists`: every seeded list closed and reopened, then only its tab or page: Voices, pronunciation
  (`page:settings/pronunciation`) and Characters (`tab:characters`) read their List control total (`ListAsync`; Voices on the
  list level); each must show at least its seeded rows without a search. Before the Characters
  reopen `NarrowCharactersAsync` types `CharactersTerm` and picks a Quests filter, then closes: the reopened window must
  start the tab with empty filters (`OnSetup`; the VCM kept them until 2026-12-06).
- `ui:characters` (after `reopen-lists`, on the list seed): Back keeps the list's first visible row (list at its end,
  page, Back, same `Min`); previous on the first row shows the last row's page (header "Name - ...", position "n / n"),
  next the first again ("1 / n"); `group:characters:toggle-first` on `Echokraut Selftest 001`'s page (`EditCharacter`)
  changes the clip rows 111 -> 1 -> 111; `action:toolbar-character:<Echokraut Selftest 002>` shows its page,
  `action:toolbar-character:<UiStage.UnknownSpeaker>` the list with the search set to that name and 0 rows. Every wait for
  a page or rows goes through `SettledAsync` (pages open after the rows load off the frame thread).
- Voices tab ids (plan 2026-12-13-ui-voices-page; constants `NativeConfigWindow.E2eSweep.cs`, steps `.VoicesE2e.cs`):
  `tab:voices`, list `voices` (end/start show the list level first), `type:voice-search`, `page:voices/page` (first
  filtered voice, refused on an empty list), `button:voices:back|previous|next` (open the first voice's page when none is
  shown), `button:voices:sources`, `button:voice-sources:back` (tab + list from any level), `scroll:voice-sources:end|start`
  (both panels). Read-only controls `voice-page-header|position|key|enabled|random|narrator|adult|child|elder|all-races|
  note|volume|genders|races` (checkboxes "on"/"off", volume "0".."200", genders/races enum names in list order,
  comma-joined); buttons `button:voices:sample`, `button:characters:sample` (state only, never clicked). Stage commands
  `action:voice-page-open:<key>` (search cleared, previous/next over the whole list) and `action:voice-page-set:<field>=<value>`
  (enabled, random, narrator, adult, child, elder, note, volume, `gender:<G>`, `race:<R>`, all-races; the page's own
  handlers, debounces flushed; refused without a shown page). The sweep skips the page steps with a note when no voice is
  listed (`VoiceSweepSkipsAsync`).
- `ui:voice-page` (`UiStage.VoicePage.cs`, after `characters`, before `sweep`, no developer mode; skipped without live
  generation or with fewer than 2 voices): first enabled voice of `_voices()` (sorted by name like the list) opened with
  `action:voice-page-open` = header `VoiceListView.Label` (resolved narrator) and position "i / N"; from the first voice
  previous = last ("N / N"), next = first ("1 / N"). Originals (use as random, `NarratorVoice`) go into marks
  `ui-voice-page-key|random|narrator` before any change; a restarted stage restores from them first. `set:random=<flipped>`
  read back from a fresh `_voices()` (DB) and the reopened page; `set:narrator=true` = header and the list row (search
  typed to the name) carry "(Narrator)"; restore in `finally` (original "" = `narrator=false` on that voice, another key
  X = open X + `narrator=true`), checked against oracle and config. `button:voices:sample` enabled == live generation;
  `button:characters:sample` on `Echokraut Selftest 001`'s page == live generation && a voice in `character-voice`. Back
  after `list:voices:end` + `page:voices/page` keeps `Min`; `button:voices:sources` shows both panel titles, its Back the
  list ("Voice Name" header, no title).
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

## OmniVoice steps parts (R2b, 2026-12-04)

- Probe geometry (`OwnedWindowText`): sizes are multiplied by `addon->Scale`, so they share the unit of `ScreenX/Y`;
  `NodeHeight`/`DrawHeight`; `InClip` = the text lies inside the intersection of every `NodeFlags.Clip` ancestor
  (scroll panels), passed down to children only, never to siblings. Math in `ProbeGeometry` (unit-tested), the unsafe
  collector only reads node fields.
- Sweep steps: `scroll:engine:end|start` (`EngineScrollEndStep`/`EngineScrollStartStep`), `scroll:wizard:end|start` (Echotools `ScrollingListNode.ScrollPosition`
  `int.MaxValue`/`0`), `dropdown:omnivoice-steps:open|close` (main window: while the engine is `omnivoice`; wizard: the
  wizard's engine and steps dropdowns only while the node is visible), `section:ek-advanced:open|close` in both windows
  (set-style, a no-op success while the EK local block is hidden; the layout is applied at once, so a scroll right after
  sees the new height). Guarded actions, never swept: `action:engine-request:echokrautts`, `action:engine-switch-confirm`,
  `action:mode-click-selected` (Engine tab), `action:wizard-engine:echokrautts`, `action:wizard-engine-switch-confirm`.
- `ui:omnivoice-steps`: waits (`statusWait`, 30 s) for `InstanceRunning` + `/health` steps, else expects the status line
  hidden. Per language (client, then French + Japanese through `Loc.Override`, windows reopened): Engine tab via
  `E2eBackendTab.ReadOmniVoiceStepsAsync` (Advanced fold opened, scroll to the end, open/close the steps dropdown, scroll back,
  fold closed) and wizard step 1 (EchokrauTTS + Local through the controller, never installing, `section:ek-advanced:open`
  before the scroll, scrolled to the end again up to `WizardScrollAttempts` (3) times while the group is incomplete: rows
  still appear after the fold opens and the position stays at the old end, run 20261214-102112; engine put back through
  `RestoreEngine`, mode through `ChooseMode`). The group is read before the
  dropdown opens, so the fold must be opened first (a dropdown's own navigate would open it only afterwards).
  `E2eUiChecks.OptionGroupProblem`: caption, selected label and `OmniVoiceStepsText.Status(...)` shown, every other status
  absent, none cut (`Overflows`, `CutVertically`, `!InClip`), no overlap by index (`OverlapProblem`), every text below
  up to the next block header ("Local instance"/"Remote connection") or `[+]`/`[-]` toggle inside the clip. `FullDropdownProblem`: exactly the three options, each `InClip`.
  First engine entry must be `omnivoice` (Engine tab with unavailable engines, wizard without).
- `ui:omnivoice-old-installer` (mixed state 2): marks `ui-omnivoice-steps` (raw steps) and `ui-omnivoice-remote-installer`
  first; `InstalledInstallerVersion` through `E2eOptions` and the in-memory `IRemoteUrlService.Urls.InstallerVersion` set
  to `ELI-1.3.3.0`; `SetOmniVoiceSteps(other value)`; judged by `E2eUiChecks.NoRestartProblems`: Info entry with
  "not restarting" among the Backend log entries added after a snapshot (event id 0, so found by text), never
  `InstanceStarting`, never down during `noRestartWindow` (10 s), no new installer `Mode:` line; then the mismatch text in
  full in client language, French, Japanese. Put back on every path (raw steps written directly, no restart); a stage
  restarted by a reload restores from the marks first.

## Developer mode (plan 2026-12-11-ui-developer-mode, T5)

- The E2E config starts with `DeveloperMode` false. Parts that need a dev-only window (Game Data Tools, game-voice
  characters + detail) or the Developer tab switch it on per part, never per stage, because parts resume after a self-reload:
  `ui` parts `commands`, `gv-detail-first-tab`, `sweep`, `controls`, `lists`, `clamp`, `lang` (`Part(..., Dev: true)`),
  `game-voice` parts `assign-window`, `npc-edit`, `automatic-list` (`GameVoiceStage.WithDeveloperMode`). Switched through
  `UiStage.SetDeveloperModeAsync` (`E2eOptions.Set` on the framework thread, so `touchedOptions` has the original and
  cleanup restores it after a crash); the stage restores it after the part (`RestoreDeveloperModeAsync`). All other parts
  (e.g. `backend-reopen`, `wizard`) run without the mode, so `SectionProblems` incl. `StartStopRowProblems` runs in both
  modes. `GameVoiceStage` takes `onFramework` as an optional ctor parameter (inline when null).
- `ui:dev-off` (first part): mode off, then: the main window offers no `tab:developer` and no Button control
  `button:developer:game-data-tools`; per page/tab the dev controls
  (`UiStage.ConfigDevControls`: `page:settings/reset` "Reload remote mappings", `page:settings/storage` alias variants,
  Whisper / voice-actor checkboxes and "Game voice characters..." on the voice sources page, left with its Back) not shown and
  `page:settings/developer` (titled "Developer mode" since the relabel) shows the checkbox "Developer mode" as a second text
  beside the same page title (each page left with `page:settings/back`); Engine tab with the Advanced fold open: `SectionProblems(foldOpen: true)` empty, none of `BuilderDevLabels`, the
  custom-data hint exactly when `CustomDataHintShown`; probe `Open` of each dev-only window answers `"<id> needs developer
  mode"` and it stays closed; `/ekdata` opens no window; the character page of the first mapped NPC (`npcNames`, opened with
  `EditCharacter`; none = sub-check skipped, named in the detail) shows none of the game-voice button texts, and only then
  `action:character-game-voice` is run and must be refused; `EKEngineStorage` still opens. Then on: the game-voice list opened,
  mode off, it must close by itself; on again: the same surface must show the dev controls and the Developer tab; then
  with the window open the mode goes off while `tab:developer` is active: the window stays open and shows Home.
- The main window's Game Data Tools button (Developer tab) is judged through the control and guarded action
  `button:developer:game-data-tools`, clicked after `tab:developer` (`UiStage.GameDataToolsClickProblem`): with live
  generation it opens Game Data Tools (closed again at once), without it the dimmed button refuses and nothing opens.
- The Developer page is scrolled to its end first (`scroll:settings:end`, back with `scroll:settings:start`): "Developer
  mode" must be shown AND inside the panel clip (`InClip`), else "scrolled to its end cuts ... off" (`DevControlProblems`).
- Last, the Settings layout (`UiStage.SettingsLayout.cs`, below).

**Part order and the list seed** (`UiStage.Parts`): `lists` seeds (`EnsureSeededAsync`, mark `ui-seed`); `reopen-lists`,
`characters`, `voice-page`, `sweep`, `clamp`, `loc`, `lang` and `panel-ends` run on the seed, so the Characters page steps, its labels and
its panel end are really checked (an E2E config after reset maps no character); `search` comes last on the seed and removes
it, before `voice-pack`/`audio-package`. `gv-detail-first-tab` stays before `sweep`.

## Moved player tools (plan 2026-12-11-ui-developer-mode, `UiStage.Packages.cs`)
Three parts before `:changelog`, in this order, with `search` between `panel-ends` and `voice-pack` (the package parts change the status texts `panel-ends` reads):
- `:panel-ends` (developer mode on): every Settings page of `SettingsPageView.OverviewSections(liveGen)` plus the
  pronunciation drill-down with live generation (`page:settings/<id>`, `scroll:settings:end`, judged,
  `scroll:settings:start`; Back twice at the end, the drill-down's Back leads to Text), then `UiStage.MainTabEnds`: Home
  (`list:home:end|start`, footer hint "/ek opens this window - /ekt toggles voicing"), Developer (tool row "Game Data
  Tools" and the last log option "Clear logs"); then `CharactersEndsAsync`: the Characters list at its end shows "Generate
  all missing" and the clip counter (`CharacterListView.TotalsFormat`, `CounterProblem`) inside the panel, the first row's
  page shows "Delete saved" and its clip list reaches its last row (no mapped character = page noted as not checked); then the voice sources page
  (`scroll:voice-sources:end`): each panel's "Idle" judged in its own band, title to next title / window bottom
  (`VoiceSourcesEndProblems`, so a cut panel cannot pass on its neighbour's line), and the Engine tab's local block
  (`scroll:engine:*`, `UiStage.EngineEndsAsync`): fold collapsed = last control `[+] Advanced`, fold open = `FoldLastControl`
  (developer custom-data row "Install only custom data" in developer mode, else the OmniVoice status or steps label;
  other engines noted as not checked), each shown `InClip` (`PanelEndProblem`). Last controls of the pages in one table, `UiStage.SettingsPageLastControl`
  (dialogue "Streaming generation ...", bubbles "Use camera as 3D sound source", chat "Voice cross-world linkshells", 3d
  "Audible range" (label of the range row), text the "Pronunciation list" button (without live generation "Remove
  punctuation ..."), storage the audio package status "No package operation run yet." (so this part runs before the
  package parts), reset "Wipe database & local audio", developer the checkbox hint, pronunciation its "Add" button);
  the Voices tab is expected only with live generation; Voices panels "Idle", Engine tab as above (panels "Local instance" and "Local instance ([-] Advanced)"). Replaces the
  screenshot check of the acceptance criteria (developer choice 2026-12-11).
- `:voice-pack` (local engine with a non-empty voice folder, else skipped): `action:voice-pack-download` must open
  `EKVoicePackConfirm` with "Replace the voices?" and the folder; closing it (= Cancel) leaves the folder byte for byte
  (`FolderSnapshot`) and the button not on Stop; again + `action:voice-pack-confirm` → "Done" within 10 min,
  `E2eVoicePackFiles.Check` clean, the voice list count = the folder's `.wav` count.
- `:audio-package`: `_wizard.ChooseMode(None)` (`SwitchModeAsync`: `RestoreEngine` + `ChooseMode`, put back in `finally`), `page:settings/storage`
  (Back in `finally`), Audio package: both buttons usable,
  path typed (`type:package-path=%TEMP%\ek-e2e-<run>.ekpack`), `action:package-export` → "Package written" + file,
  `action:package-import` → "Package imported" with "Failed: 0"; the package file is deleted.

## Settings pages (plan 2026-12-11-ui-settings-merge, T3)

- Steps of the main window: `tab:home`, `tab:characters`, `tab:voices`, `tab:engine`, `tab:settings`, `tab:developer`,
  `tab:developer/<source>`, `button:home:engine-settings`, `button:home:settings-details`, `list:home:end|start`,
  `page:settings/<id>` per section of `SettingsPageView.OverviewSections(liveGen)` plus `page:settings/pronunciation`
  (selects the Settings tab first; chat and pronunciation only with live generation), `page:settings/next|prev|back` (guarded: refused on the
  overview, next/prev also on the drill-down), `scroll:settings:end|start` (the shown page), `tab:engine` (`EngineTabStep`,
  `E2eBackendTab.TabStep`, before every Engine-panel step, also for stages `engine` and `wrapper-mixed`), controls `3d-range` (slider) and `reset-target` (pick).
  Removed: `tab:settings/<sub>`, `section:reset-data:toggle`, `section:import-export:toggle`, the General/Storage scroll
  steps, the sliders `dialogue-3d|chat-3d|bubbles-3d`; with the main shell (2026-12-12) `tab:backend`, `tab:logs*`,
  `tab:phonetics`, `scroll:backend:*`, `text:logs:open-first`, `page:settings/help`, `button:game-data-tools`; with the
  Voices page (2026-12-13) the two folding toggles of the Voices tab and their panel scroll steps.
- Page/back rule: a part that needs a control on a section page first runs `page:settings/<id>` and at its end
  `page:settings/back`, so the next part finds the overview (a reopened window starts there anyway).
- Layout checks, end of `ui:dev-off` (`SettingsLayoutAsync`): after open + `tab:settings` (the window opens on Home) the overview shows every section title and its
  summary (exact `SettingsPageView.Summary` for the current config; a label holding a cut text ending in "..." counts by
  its prefix, `ShowsSummary`) and no page header (Back/Previous/Next); the last overview section + next = the first page, the first + prev = the last
  (`PageProblems`: header shown, its title, no other section title), Back = overview; developer mode flipped on the Developer page shows in its summary after Back (mode put back). Audio Files
  Only round (skipped with a note when the run has no live generation): mode switched through the wizard controller
  with `tab:voices` active: `tab:voices` is no longer offered and the window shows Home (`VoicesTabGoneAsync`); then the
  focus change of `SwitchWithConfigOpenAsync` (`UiStage.FocusOtherWindow` = engine storage opened + closed; the main window must stay open and run
  `tab:settings`); the Engine tab shows the None-mode line; the overview has no chat row; `page:settings/bubbles` + next
  = 3D audio; the mode is put back with `tab:engine` active, focus change again, the chat row is back.
- The API key input is a secret root of the main window (`IE2eSecretRoots`): its text never reaches `state.Texts`, so
  no part can report or log it.

## Part `ui:dropdown-close` (plan 2026-12-13-dropdown-collapse-on-hide, `UiStage.DropDownClose.cs`)
Regression part for the crash of an own addon finalized with an open dropdown (`kamitoolkit.md` > Open dropdowns).
`Dev: true`, right after `sweep` (after `characters`: the page needs the seeded character).
- Probe kinds: `DropDowns` (`OwnedWindowDropDowns`: `Registered`, `Open`, `OpenHidden` = open but the node or an
  ancestor lacks `NodeFlags.Visible`, `FocusSlotsUsed` = non-null `AdditionalFocusableNodes` of the live addon (-1
  without), `CollisionOnRoot` = registered dropdowns whose `DropDownFocusCollisionNode` is on the addon root,
  `AddonVisible`), `Close` (SafeClose path) and `CloseCallback` (`AtkUnitBase.Close(true)`, the game's X/Escape close)
  both answer the `DropDowns` state read right after the call in the same probe. Native read:
  `Windows/E2eUi/DropDownNativeProbe`. Window id `OwnedWindowIds.Talk` is routed before the window lookup
  (`OwnedWindowProbeTarget`) and answers only `DropDowns`/`SweepSteps`/`RunStep`; owner `DialogTalkController`.
- Declarations (`E2eSweepSteps`): `DropDownCase(name, node, navigate, switches)` = step `dropdown:<name>:open` (runs
  `navigate`, which sets state and never toggles, then `Uncollapse`; refused when navigate returns false),
  `dropdown:<name>:close`, and unlisted runnable `switch:<name>:<id>` steps (ids `DropDownSwitchIds`). `SkipDropDown(name,
  node, reason)` for a registered dropdown the config does not show: returned in the `SweepSteps` probe's `Skips`, never
  as a step, so `ui:sweep` does not run it. Names `DropDownNames` (may contain `:`; parsers strip the fixed prefix/suffix).
- Windows and minimum checked cases (E2E config, EchokrauTTS local; fewer = fail): main window `backend` (only while AllTalk is the
  engine; else its skip "only EchokrauTTS is offered"), `engine`, the engine's option dropdowns (`EngineOptionScope`; in the
  Advanced fold: their navigate opens it, extra switch `ek-advanced-collapse` = `DropDownSwitchIds.EkAdvancedCollapse`), `reset-target`, `package-language`, `characters:show`,
  `characters:quests`, `page-voice`, `page-race`, `page-gender`; wizard `engine` + option dropdowns (navigate: step 1;
  from step 0 `ChooseMode` with the config's own mode); Game Data Tools `quest-type` (no switch); game-voice character
  detail `context-language` (opened through the list window's first row). Completeness: registered minus cases minus
  skips must be empty.
- Per case 3 rounds (`DropDownCloseRounds`), every failure collected with window, round and path: (a) per switch: open
  (fail "could not open" / "opened hidden"), switch, then `Open` empty, `FocusSlotsUsed` = baseline, `CollisionOnRoot` 0
  (`open-other-character` waits until applied); (b) `Close` and (c) `CloseCallback`: the same checks on the returned
  state plus "window not closed", wait until gone, then open and close another own window (game-voice characters list;
  for the detail window the main window). The window is reopened as needed.
- Talk sub-check: only while the `Talk` probe reports the addon visible: open `talk-voice`, wait up to 60 s
  (`TalkHideWait`, never advances) for Talk to hide, then nothing open and slots back at the baseline; else
  "talk: not checkable (no Talk addon)" or "not checkable: Talk did not hide".
- Budget `DropDownCloseBudget` (18 cases x 3 rounds x (open + 4 switches + 2 closes with wait + other window), plus the
  deferred switches' `ListWait` and `TalkHideWait`) is part of `UiStage.Timeout`.
