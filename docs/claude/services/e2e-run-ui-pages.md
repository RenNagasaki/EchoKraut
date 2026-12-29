# In-game E2E run: stage `ui` on the main window pages

Moved verbatim from `e2e-run-ui.md` on 2026-12-14 (size budget). Never loads by itself - read it before working on the Characters, Voices, developer mode, player tools or Settings parts of stage `ui`.

## Characters and Voices parts (from Controls)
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
- `ui:character-clips` (`E2eCharacterClipsPart`, own seed `Echokraut Selftest Batch A/B/C` with 8/2/1 clips, plan
  2026-12-28-e2e-release-0-21-parts): "Generate all missing" on the list filtered to A with one live line in between (the
  progress must say it waits, at most one more clip may be saved meanwhile), "Generate missing" on B, "Delete saved" of A
  cancelled, closed with X and confirmed. Counts come from `IVoiceClipManagerService.SavedClips`; the list bar
  counts the running batch (`3 / 8`) and must advance before and after the live line, then shows the totals again. Needs a running engine. A batch that ends before the live line was sent = Skip, but b and
  c still run and any problem wins as Fail.
- `ui:character-volume` (same seed): `action:character-drag-volume-next:37` drags and pages on in ONE probe. Two steps would
  settle 400 ms, longer than the 300 ms debounce, and never test it. A holds 0.37, B stays 1.0.
- Actions `action:characters-generate-all|characters-generate-stop|character-generate-missing|character-delete-saved|
  character-delete-confirm|character-delete-cancel` run the buttons' own handlers and are never sweep steps. The stop presses
  the list's button, so go Back to the list first. Read-only controls `characters-progress` and `character-page-progress`
  (`<count>|<action text>`).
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
its panel end are really checked (an E2E config after reset maps no character); `list-click`, then `search` come last on the seed, `search` removes
it; then `character-clips`, `character-volume` and `batch-voiceless` on their own seed, before `voice-pack`/`audio-package`. `gv-detail-first-tab` stays before `sweep`. `host-platform` comes right after `dev-off`
(it may write `InstanceType` = Local and puts it back before any later part reads the mode).

## Moved player tools (plan 2026-12-11-ui-developer-mode, `UiStage.Packages.cs`)
Three parts before `:changelog`, in this order, with `search` between `panel-ends` and `voice-pack` (the package parts change the status texts `panel-ends` reads):
- `:panel-ends` (developer mode on): every Settings page of `SettingsPageView.OverviewSections(liveGen)` plus the
  pronunciation drill-down with live generation (`page:settings/<id>`, `scroll:settings:end`, judged,
  `scroll:settings:start`; Back twice at the end, the drill-down's Back leads to Text), then `UiStage.MainTabEnds`: Home
  (`list:home:end|start`, footer hint "/ek opens this window - /ekt toggles voicing"), Developer (tool row "Game Data
  Tools", "Clear logs" and the last log option "Always jump to bottom"); then `CharactersEndsAsync`: the Characters list at its end shows "Generate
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

## Update from an old config (plan 2026-12-28-e2e-update-config)

- `ui:update-config` (`UiStage.UpdateConfig.cs`, before `:changelog`, not a `Dev` part, reloads the plugin once): arms developer
  mode on, 3D range 47 %, audio folder `<installRoot>/update-config-<run id>`; writes the stored config without the fields added
  since 0.20.0.0 (`E2eOldConfig.Reduce`) to `Echokraut-e2e/prepared-config.json` and reloads. `E2eStartupReset` moves it over
  `Echokraut.json` before `GetPluginConfig`: dev load, phase `Stages`, `ConfigIsE2e`, mark of this run, SHA-256 match, else nothing.
- After the reload: developer mode off, range 47 in config and slider, `/ekdata` prints the hint and opens nothing, no
  audio folder (also `_absentWait` after an unsaved line, where 0.20.0.0 made it), folder there after one saved FC line.
- "Not judged, ..." in the detail = the harness failed (config not applied, second reload), not the product.
- The wanted reload cancels the part: cleanup runs only while `ctx.Unloading` is not cancelled.
- A new field in `Configuration`, `Alltalk` or `EchokrauTts` turns `E2eOldConfigTests` red (not one in log sources or list elements, empty by default): add a top-level one to `AddedSince0200`; for a nested
  one `Reduce` must learn paths. The fixture `Config-0.20.0.0.json` was written by a build of that tag, never edit it.
- Run alone: `--stages preconditions,backup,reset,first-time,ui:update-config --keep-models --restore`.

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
