# UI redesign wave 2: Settings overview with section pages, Backend as top tab, one 3D slider, fixed defaults

Implementation plan: [2026-12-11-ui-settings-merge](../plans/2026-12-11-ui-settings-merge.md)

## Goal

The config window loses its nested tab bar: Settings becomes an overview with one page per section (Back, previous/next; as in the
Claude Design screen "Settings"), Backend becomes its own top tab, the three 3D range sliders become one, and the
duplicate or pointless controls the developer picked are removed. Every config field stays in `Configuration`, so old
config files load unchanged. Wave 2 of `.claude/ui-redesign/echokraut-ui-structure-proposal.md`; wave 1 (developer
mode) is merged as a599ac3.

## Starting point

- `NativeConfigWindow` (`Echokraut/Windows/Native/NativeConfigWindow.cs`): top tabs Settings / Voices / Phonetics /
  Logs (`DeveloperModeView.TopTabs`), inside Settings a second tab bar `_settingsTabBar` with General / Dialogue /
  Chat (live generation only) / Storage / Backend, one `ScrollingListNode` panel each (`_settingsPanels[0..4]`,
  built by `BuildGeneralPanel`, `BuildDialoguePanel`, `BuildChatPanel`, `BuildSaveLoadPanel`, `BuildBackendPanel`).
- `Configuration.Voice3DAudibleRange` is bound by three sliders (`_dialogue3DSlider`, `_bubbles3DSlider`,
  `_chat3DSlider`).
- `Configuration.CreateMissingLocalSaveLocation` has a checkbox in Storage; `AudioPlaybackService.cs:174-176` creates
  the folder after EVERY finished line when it is on (default on), even with "Save generated audio locally" off, on a
  ThreadPool thread without exception handling; `:181` saves only when the folder exists.
  `AudioFileService.WriteStreamToFile` (`:103-104`) creates the speaker subfolder itself inside its try/catch;
  `DriveDownloadService` (`:71,104,168`) creates its folders itself.
- Backend tab section "Audio Files Only" repeats the audio folder, the Google Drive download checkbox and the share
  link of the Storage tab, and is only shown for AllTalk (`showNone = isAlltalk && isNone`, while its comment says it
  is engine-independent). Its folder input and download checkbox are the only storage controls locked during a batch
  (`NativeConfigWindow.cs:846-850`).
- General has three reset buttons (Clear mapped NPCs / players / bubbles, each with a two-click confirm, wall clock
  `DateTime.Now`), the link buttons "Alltalk Github" and "Join discord server" (top right, General only) and the
  section "Available commands".
- Developer mode (wave 1): the checkbox is the last control of General; "Reload remote mappings" and "Auto-generate
  shareable alias variants" only with developer mode; `DeveloperModeView.GameDataToolsChatLine` says
  "Settings > General > Developer mode".
- E2E (`Echokraut/Services/SelfTest/E2e/`): sweep steps `tab:settings/<general|dialogue|chat|storage|backend>`,
  slider controls `dialogue-3d`, `chat-3d`, `bubbles-3d` (shared-value check `UiStage.Controls.cs:146-155` filters
  on the `-3d` suffix), scroll steps per sub tab, part `ui:panel-ends` (Storage, Voices panels, EK local section),
  `E2eBackendTab.TabStep = "tab:settings/backend"` (also used by stage `engine` part `engine-uninstall` and stage
  `wrapper-mixed`).
- Known KamiToolKit defect: the last controls of a long `ScrollingListNode` can vanish (cause unknown,
  `NativeConfigWindow.GameVoice.cs:26`).
- Design: the Settings screen of the linked Claude Design shows one page with sections Dialogue, NPC bubbles, Chat,
  3D audio, Text, Storage and sharing, Reset, Developer, one open at a time. `design-cli diff` on 2026-12-11: no
  developer changes since the last sync.

## Scope

Decisions of the developer (2026-12-11) are marked (D).

1. **Top tabs** (D): Settings, Backend, Voices, Phonetics, Logs. `DeveloperModeView.TopTabs(liveGen, dev)` returns
   them in this order; Backend gets the new panel index `BackendTab = 4` (Settings 0, Voices 1, Phonetics 2,
   Logs 3 keep their indices). Backend is always present (it holds the mode switcher). The Backend panel content
   stays as it is apart from item 6; it now uses the top content area (no inner tab bar above it). Label key
   `"Backend"` (exists). Phonetics stays a top tab (D).
2. **Settings: overview + section pages** (D, same pattern as the Characters list -> detail of the design), no
   inner tab bar:
   - **Overview** (level 1, shown on every `OnSetup` and after Back): the row Enabled + Global volume slider (as
     today), then one row per section: a button with the section title (opens its page) and a summary label
     (Scope 2a). Summaries are recomputed when the overview is shown and, while it is shown, at most once per
     second (settings can change through commands); a label is written only when its text changed, only for rows of
     present sections, and its visibility is applied after the text (setting a text makes a hidden KTK `TextNode`
     visible again, `kamitoolkit.md`). A summary longer than its label is cut with an ellipsis by measured width
     (`OneLineText`).
   - **Section page** (level 2): a header row with "Back" (to the overview), the section title and the buttons
     previous / next, which go to the neighbouring section and wrap around (D: next on the last section opens the
     first, previous on the first opens the last; from a page that is no longer present, next opens the first and
     previous the last); then the section's controls in the section's OWN
     `ScrollingListNode` (one panel per section, so no list is long). Switching to another top tab and back keeps
     the current page while the window stays open; the page is remembered even while another top tab is active.
     | Section id | Title (label key) | Content, in this order |
     |---|---|---|
     | dialogue | Dialogue | Voice dialogue, Voice battle dialogue, Cancel voice on text advance, Auto-advance dialogue after speech completes, Voice player choices in cutscenes, Voice player choices outside cutscenes, Voice retainer dialogue, Queue battle dialogue, Join sentences split across dialogue boxes + its hint, Hide UI in cutscenes, Show Play/Pause, Stop and Mute buttons in dialogue, Streaming generation |
     | bubbles | NPC Bubbles | Voice NPC bubbles, Voice bubbles in cities, Use camera as 3D sound source |
     | chat (only with live generation) | Chat | Voice chat, Detect Language API key, the 11 channel checkboxes in a grid |
     | 3d | 3D audio | Voice dialogue in 3D space, Voice chat in 3D space (only with live generation), the ONE range slider with its label |
     | text | Text | Remove stutters, Remove punctuation |
     | storage | Storage and sharing | Local audio directory path, Search for audio locally before generating, Save generated audio locally, Help complete the community dialogue database + its hint, Auto-generate shareable alias variants (developer mode only); sub-heading "Google Drive" with its 6 controls; sub-heading "Audio package" with the audio package controls (no nested collapsible) |
     | reset | Reset Data | dropdown (Mapped NPCs / Mapped players / Mapped bubbles) + "Reset mapping" button with the two-click confirm, Reload voices (own row, always shown), Reload remote mappings (own row, developer mode only), Wipe database & local audio |
     | developer | Developer | the developer-mode checkbox + its hint (moved from General) |
     | help | Help | the Available commands lines, the "Join discord server" button |
   - Player choices in and outside cutscenes stay two separate checkboxes bound to their two fields (D).
   - Enabled/volume, the voice master toggles, Available commands and Discord stay here until wave 3 moves them to
     Home (D).
   - Sections present: chat only with live generation (overview row hidden, previous/next skip it). If the chat page
     is shown when live generation ends, the overview is shown. Inside a page a node is shown when its own condition
     holds (dev-only nodes need developer mode, "Voice chat in 3D space" needs live generation); every page change
     and every condition change goes through one window method (sets `_collisionListStale`, re-flows the affected
     panel once).
2a. **Overview summaries** (one pure, tested function, localized format keys; on/off words localized):
     | Section | Summary |
     |---|---|
     | dialogue | "Dialogue {on/off}, battle {on/off}, auto-advance {on/off}" |
     | bubbles | "Bubbles {on/off}, in cities {on/off}" |
     | chat | "Chat {on/off}, {n} of 11 channels" |
     | 3d | "Dialogue {on/off}, chat {on/off}, range {n}" ({n} = the value the slider shows) (chat part only with live generation) |
     | text | "Remove stutters {on/off}, remove punctuation {on/off}" |
     | storage | "{audio folder}, Google Drive {on/off}" (on = upload or download on) |
     | reset | "Mappings, voices, wipe" |
     | developer | "Developer mode {on/off}" |
     | help | "Commands, Discord" |
   - Chat channel grid: as many columns (3, 2 or 1) as fit every channel label of the current language at the
     column width; measured once per build with a disposed measuring node.
3. **One 3D slider** (D): one `SliderNode` bound to `Voice3DAudibleRange` (save + `Update3DFactors` as today),
   labelled "Audible range". Enabled when at least one 3D source plays: `(VoiceDialogue && VoiceDialogueIn3D) ||
   (liveGen && VoiceChat && VoiceChatIn3D) || VoiceBubble` (bubbles always play in 3D:
   `VoiceMessageProcessor.cs:857`). The rule is one pure function, tested.
4. **No "Create directory if missing" checkbox; the folder is created only when it is needed** (D): checkbox removed;
   `AudioPlaybackService` no longer creates the folder after every line. Right before a generated clip is saved
   (`SaveToLocal` on, the clip was not loaded locally, not a self-test line) it calls
   `LocalSaveFolder.Ensure(path)`: returns true when the folder exists afterwards; creates a missing folder for a
   rooted path (`Path.IsPathRooted`, so `\x` and `/home/x` under Wine keep working); returns false without creating
   for a blank or relative path (D) and when creating fails
   (`IOException`, `UnauthorizedAccessException`, `ArgumentException`, `NotSupportedException` caught, never thrown).
   On false the clip is not saved and a Warning is logged once per distinct path (not per line); the current
   per-line Error of the not-saved branch (`AudioPlaybackService.cs:207-212`) is replaced by it. The field
   `CreateMissingLocalSaveLocation` stays in `Configuration` (one-line comment: no longer read). The Drive download
   keeps creating its folders as today.
5. **One reset with a choice** (D): one dropdown + one button replace the three Clear buttons. The dropdown pick is
   a view state, mapped by option index (never by translated label). The button keeps the two-click confirm (5 s
   window, "Confirm reset!" label) and today's bulk clear (`RunBulkClear`). Which entries a target clears is one
   pure function (NPCs = `MappedNpcs` without the ordinal `BB` prefix, Bubbles = `MappedNpcs` with it, Players =
   `MappedPlayers`), and the confirm state is one small class (`Echokraut/Windows/Native/ResetConfirm.cs`, state
   is not allowed in `Helper/Functional/`) with an injected `TimeProvider` (arm, press within
   5 s runs, press after 5 s re-arms, a new pick disarms), both tested.
6. **Audio Files Only duplicates removed** (D): the Backend section "Audio Files Only" (info text, folder input,
   Google Drive download checkbox, share link) is replaced by one wrapped text line under the mode switcher:
   "No live generation. Echokraut plays the audio files from the folder set in Settings > Storage and sharing."
   Its height is measured for the current language. It shows whenever the active instance type is None, for every
   engine (fixes the AllTalk-only condition). The batch lock moves to the Storage controls that remain: the folder
   input, the Google Drive download checkbox and the share link are dimmed while a batch runs (in addition to their
   current conditions).
7. **AllTalk GitHub link removed** (D) from the config window: button and its position code. The First-Time wizard
   keeps its own link (`NativeFirstTimeWindow.cs:302`), so `Constants.ALLTALKGITHUBURL` and the Loc key stay.
8. **E2E follows** (pitfalls from wave 1):
   - Sweep steps, in this order: `tab:settings`, per section `page:settings/<id>` (opens the page; ids of Scope 2,
     chat only with live generation), `page:settings/next`, `page:settings/prev`, `page:settings/back`,
     `scroll:settings:end|start` (on the shown page); every `page:settings/*` step first selects the Settings top
     tab like the old sub-tab steps did; next/prev/back on the overview do nothing and report that (guarded steps), then `tab:backend` (replaces `tab:settings/backend`;
     `E2eBackendTab.TabStep` follows) immediately before every Backend-panel step (`section:ek-local:toggle`,
     `scroll:backend:end|start`, engine and OmniVoice dropdowns, `section:ek-local:toggle-back`), then Voices,
     Phonetics, Logs as today. Removed: `tab:settings/<sub>`, `section:reset-data:toggle`,
     `section:import-export:toggle`, the General/Storage scroll steps.
   - Slider control `3d-range` replaces `dialogue-3d`, `chat-3d`, `bubbles-3d`; reset dropdown as a `Pick` control
     `reset-target` (a view state). The shared-value check becomes: slide `3d-range`, reopen the window, the slider
     and `Voice3DAudibleRange` keep the value.
   - Part `ui:panel-ends` checks each Settings page opened, scrolled to the end: its
     last control text is inside the visible area (chat: the last channel checkbox). The API key input's text is
     never collected: the config window names it as a secret node and `AtkTextCollector` skips secret nodes, so
     it cannot reach `state.Texts`, a report or a log. Voices panels and EK local section stay covered.
   - The window opens on the overview (every section title and its summary shown); a page shows Back, its title and
     previous/next; next on the last page opens the first, previous on the first opens the last; Back returns to the
     overview; a changed setting shows in the summary after Back.
   - In Audio Files Only mode the chat row is not shown and the None-mode line is shown on the Backend tab for the
     active engine; back in Local the chat row is there again. This mode switch runs with the Backend tab
     active, followed by the focus-change check; without live generation next/previous skip the chat page.
   - Parts that used sub-tab steps (dev-off, controls, packages, lists, the Backend helper) use the new steps; the
     dev-off part finds the developer-mode checkbox on the Developer page and the dev-only controls on the Storage and
     Reset pages (mode off: not shown; mode on: shown).
9. **Localization**: new keys in EN/DE/FR/JA in `Loc.cs` ("3D audio", "Text", "Storage and sharing", "Developer",
   "Help", "Back", "Previous", "Next", the summary formats of Scope 2a, "on", "off", "Audible range", "Mapped NPCs", "Mapped players", "Mapped bubbles", "Reset mapping", "Confirm reset!",
   the None-mode line, the two sub-headings if new, the changed `GameDataToolsChatLine` text
   "... Settings > Developer > Developer mode."). Keys without any remaining reference are deleted; the check is a
   grep of the bare quoted key (indirect users exist: Logs tab labels via `LogTabLabel`, the First-Time wizard,
   `DeveloperModeView` constants, E2E title constants). Candidates: "Create directory if missing",
   "Clear mapped NPCs/players/bubbles", "Confirm clear NPCs!/players!/bubbles!", "In-Game Controls",
   "Battle Dialogue", "3D Space", "Chat channels", "No live generation. Echokraut will only play pre-existing audio
   files."; NOT deleted because still used: "General", "Dialogue", "Chat", "Backend"
   (Logs tabs), "Local audio directory path" (Storage field), "Local audio directory", "Download from Google Drive", "Alltalk Github" (wizard).

## Out of scope

- Main window shell, Home page, rerouted commands (wave 3); Characters, Voices, Engine pages (waves 4-6); renaming
  "Backend" to "Engine" (wave 6).
- Phonetics as a drill-down in the Text section (stays a top tab).
- The `ReSetVoiceRaces` debug log flood (separate backlog item).
- Removing any `Configuration` field or migrating config values.
- Merging the two player-choice checkboxes.
- Folder handling of the Drive download and the audio package import (unchanged); the "Settings -> Storage" wording
  in `AudioPackageService.cs:239` stays (the section name still starts with Storage).

## Acceptance criteria

- [x] Top tabs in order Settings, Backend, Voices, Phonetics, Logs (Voices/Phonetics only with live generation,
      Logs only with developer mode); `DeveloperModeViewTests` assert the exact lists for all four combinations
      (Backend index 4 in each).
- [x] The config window has no inner tab bar; Settings opens on the overview with the row and the sections of
      Scope 2 in that order, each with its summary; each section has its own page with Back and wrapping
      previous/next (E2E checks of Scope 8); the chat row and page are absent in Audio Files Only mode, skipped by
      previous/next, and present again after switching back to Local (E2E).
- [x] `SettingsPageView` tests: section list with and without live generation, wrapping neighbours (skipping chat
      without live generation), node conditions (dev-only, liveGen-only), and the summary of every section for a
      fixed configuration with exact strings (EN via `Loc.Translation`); every page change and condition change of
      the window goes through one method that sets `_collisionListStale` and re-flows the affected panel.
- [x] Exactly one control binds `Voice3DAudibleRange`; grep for `_dialogue3DSlider|_bubbles3DSlider|_chat3DSlider`
      in `Echokraut/` has no hit; `SettingsPageView` tests cover the enable rule (each of the three sources alone
      enables it, none disables it, chat without live generation does not enable it).
- [x] No checkbox for `CreateMissingLocalSaveLocation`; grep for `CreateMissingLocalSaveLocation` outside
      `Configuration.cs` has no hit; `LocalSaveFolder` tests: missing rooted folder is created (true), existing
      folder keeps its file (true), blank/whitespace and relative paths create nothing (false), the warning
      callback fires once for two failures of the same path and once more for a second path, a path below an
      existing FILE returns false without throwing, an invalid character path returns false (`[WindowsFact]`);
      `AudioPlaybackService` calls it only on the save path.
- [x] One reset dropdown + button; tests: target selection returns exactly the expected entries for NPCs, players
      and bubbles (a `BB`-prefixed name in each input list, result is a new list); confirm state: press within 5 s
      after arming runs, after 5 s re-arms, a pick between arm and press disarms (`FakeTimeProvider`).
- [x] The Backend tab shows the None-mode line for the active engine in Audio Files Only mode and has no folder,
      Google Drive or share-link control (E2E); the Storage folder input, Drive download checkbox and share link
      are dimmed while a batch runs.
- [x] No "Alltalk Github" button in the config window: grep for `ALLTALKGITHUBURL` in
      `Echokraut/Windows/Native/NativeConfigWindow*.cs` has no hit.
- [x] E2E part `ui:panel-ends` passes in the game with the Scope 8 per-section checks; stages `ui`, `gamevoice`,
      `engine` (part `engine-uninstall`) and `wrapper-mixed` are green on the gaming PC (or a part is skipped by the
      stage itself with its reason), with the Echokraut.dll hash on the PC equal to the plan build
      (`eke2e-tools\dllhash.ps1`); no game crash on focus change during the runs, including the new check that
      switches to Audio Files Only and back with the Backend tab active and then changes focus; the API key value
      appears in no E2E report (unit test of the collector's secret-node skip).
      Accepted by the developer on 2026-12-12: stage `ui` incl. `panel-ends` and the focus check green (run
      20261211-220253); `wrapper-mixed` and `engine` green, `engine-uninstall` skipped by the stage (wrapper 0.0.3.2
      has no engine list) (run 20261211-234026); `game-voice` crashes the game in AtkInputManager.SetFocus on a probe
      Open, pre-existing: same crash on main a599ac3 (run 20261212-014703), plan build runs 20261211-234026 and
      20261212-010553; re-checked in its own fix plan.
- [x] Every new Loc key has DE/FR/JA (Loc completeness test green); grep of every deleted key (bare quoted) has no
      hit in `Echokraut/` and `Echokraut.Tests/`; `NativeConfigWindowLogTabsTests` green.
- [x] Changelog v0.20.0.x EN/DE entries (IMPROVEMENTS) and `Testing/checklist.json` updated (ids unchanged, changed
      items `"new": true`); every line listed in "Doc artifacts to update" is changed, and
      `grep -nE 'Settings ?(>|->|→) ?(General|Dialogue|Chat|Backend|Storage([^ ]|$| [^a]))|Settings sub-?tab|[Ff]ive sub-tabs'`
      over those files has no hit (Logs source tabs may still be called sub-tabs); the Claude Design
      Settings screen (target state) shows the overview with summaries and the section pages with Back and wrapping
      previous/next, the same sections in the same order with the same controls as Scope 2 except the Enabled row and
      Help, which the design already shows on Home (wave 3), and `design-cli synced` ran.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green on the final plan tree.

## Post-merge checks

- `main` builds green with `VERIFY_LEVEL=quick node .claude/verify.js` after the squash merge (changelog files of
  other sessions kept on both sides).

## Risks

- The KamiToolKit "last controls vanish" defect: each Settings page has its own short list now; the longest is
  Storage and sharing (with the audio package). `ui:panel-ends` checks every page in the game in T4; if one fails:
  stop, report, ask the developer.

## Open questions

None.
