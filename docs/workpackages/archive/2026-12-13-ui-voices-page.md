# UI redesign wave 5: Voices page with drill-down and a voice sources page

Implementation plan: [2026-12-13-ui-voices-page](../plans/2026-12-13-ui-voices-page.md)

## Goal

The main window's Voices tab becomes list + drill-down like the Characters tab: level 1 is the voice list,
level 2 one voice's page (same window, Back, previous/next), and a second level-2 page "Voice sources" holds
the voice pack download and the game-voice reference. The Voice Config popup (`NativeVoiceConfigWindow`) and
the two `[+]` panels that cover the list are removed. The "Play voice sample" button deferred from wave 4 is
built once and used on the voice page and on the character page. Source: the local proposal
`.claude/ui-redesign/echokraut-ui-structure-proposal.md` (section "Voices", wave 5, per-wave rules) and
`.claude/ui-redesign/inventory-voices.md`; the Claude Design artifact "Echokraut UI Redesign" gets the new
screens.

## Starting point

- `main` at e3140e2: waves 1-4 merged (a599ac3, 70376b2, da3b247, 0167f7f), central dropdown collapse
  (`Echotools.UI.DropDownRegistry`, `ui:dropdown-close`) merged as e3140e2. Echotools pointer 8dbd19a (not yet
  pushed by the developer).
- Voices tab (`NativeConfigWindow.VoiceSelection.cs`): toggle row "[+] Game voice reference" / "[+] Voice pack"
  (+ dev-only "Game voice characters..." button on the same row), search (name/note), static header, recycled
  `ListNode<EchokrautVoice, VoiceListRowNode>` with rows enabled | name (+ "(Narrator)") | note | volume |
  "Configure". Expanding a panel (`_gvPanel`, `_vpPanel`, both `ScrollingListNode`) hides search and list;
  expanding one collapses the other.
- "Configure" opens `NativeVoiceConfigWindow` (`EKVoiceConfig`, 500x700, title "Voice: {name}", not
  localized): enabled, use as random, use as narrator (`Configuration.NarratorVoice`), adult/child/elder, note,
  volume 0..200, Play/Stop (label never returns to "Play" when playback ends), allowed genders (+ Reset genders,
  closes the popup), allowed races with "All" and a 4-column grid (+ Reset races, closes the popup). Writes go
  to the `EchokrautVoice` object + `Configuration.Save()` from lambdas in the window; the list row writes
  enabled/volume the same way.
- **Bug found while planning (pre-existing, shipped):** voices live in SQLite (`voices`,
  `voice_allowed_genders`, `voice_allowed_races`). `INpcDataService.GetEchokrautVoices()` maps fresh
  `EchokrautVoice` objects from the DB cache on every call, and `Configuration.Save()` does not write them.
  Nothing in the UI calls `INpcDataService.SaveVoice`, so every edit of the popup and the list row (enabled,
  volume, random, body type, note, genders, races) changes a throwaway copy: voice picking never sees it and it
  is gone after a reload. Only the narrator pick persists (it is a config key).
- `IVoiceTestService` keys the running sample by object reference (`TestingVoice == voice`), `StopVoice()` stops
  whatever `CurrentVoiceMessage` is playing (also an NPC line), and `TestStateChanged` is raised from the
  playback-end path (not the frame thread).
- Game-voice section (`NativeConfigWindow.GameVoice.cs`): opt-in with confirm dialog, rank on conversation
  start, remote hint, availability status, export hint, Whisper + voice-actor-change checkboxes (already
  developer mode only, `NativeConfigWindow.DeveloperMode.cs`), outdated-index hint, Build index / Cancel,
  progress. Known pitfall: in one `ScrollingListNode` with more controls the last controls stopped drawing
  (cause not found, `game-voice-characters.md`); the existing E2E panel-end check (`UiStage.Packages`) guards it.
- Voice pack section (`NativeConfigWindow.VoicePack.cs`): description, target folder, Download/Stop, confirm
  popup "Replace the voices?" (`EKVoicePackConfirm`), progress, status.
- E2E: `tab:voices`, list `voices`, `type:voice-search`, `section:game-voice:toggle`,
  `section:voice-pack:toggle`, `scroll:voices-panel:end|start`, `action:voice-pack-download|confirm`, controls
  `gv-build`, `voice-pack-download`; used by `UiStage.Controls/Search/Packages/DeveloperMode` and
  `GameVoiceStage.Windows` (after-reload build button). `OwnedWindows()` yields `VoiceConfigWindow`,
  `GameVoiceConfirmWindow`, `VoicePackConfirmWindow`.
- `DropDownRegistrationTests` counts 15 construction sites; the Voices tab has no dropdown.

## Scope

1. **Voice list** (level 1): search (name or note, as today), button "Voice sources" in the row above the list
   (opens scope 3), static header, recycled list with rows enabled | name (+ narrator mark) | note | volume |
   "Configure". Enabled and volume stay editable in the row (developer decision 2026-12-13); "Configure" opens
   the voice page in the same window (no popup). Row writes go through the new `IVoiceEditService`.
2. **Voice page** (level 2): header Back, `<` previous, voice name with the narrator mark, `>` next, position
   "3 / 42" ("- / 42" when the voice is not in the snapshot); previous/next wrap over the filtered list as it
   was when the page opened (developer decision 2026-12-13). Left column: enabled, use as random NPC voice, use
   as narrator voice, adult / child / elder voice, note, volume slider 0..200 % with value text,
   "Play voice sample". Right column: allowed genders (+ "Reset genders"), allowed races with "All" and the
   race grid in 3 columns (+ "Reset races"). Every change is stored at once through `IVoiceEditService` (no
   Save/Cancel, as the popup did); volume (page and list row) and note are written after a trailing debounce and
   flushed before every change of the shown voice (Back, previous/next, voice sources, tab change, hide, voice
   gone), as the character page does. After every write the page refills all controls from the stored voice
   (silent), so "Reset races" also updates adult/child/elder and "All" ("All" = every race of the list allowed).
   The note keeps its 80 character limit; the header name is cut to one line. Controls are filled silently on
   navigation (no write). Gender and race labels go through `Loc.S`. The page and the snapshot hold voice keys
   (`BackendVoice`), never voice objects; a voice that disappears while its page is shown (voice list remapped
   after an engine switch or reload) returns the tab to the list. Back rebuilds the list with the current filter
   (a voice whose edited note no longer matches the search is then not in the list) and restores the first
   visible row clamped.
3. **Voice sources page** (level 2, opened from the list's "Voice sources" button, header Back + title; developer
   decision 2026-12-13): section "Voice pack" (everything of today's panel) and section "Game voice reference"
   (everything of today's panel; Whisper + voice-actor-change checkboxes stay developer-mode only; developer
   decision 2026-12-13), plus the dev-only "Game voice characters..." button. The two sections stay two
   separate `ScrollingListNode`s (voice pack above with a fixed height, game voice below with the rest), never
   merged into one list (vanishing-controls pitfall). The confirm popups stay as they are.
4. **Play voice sample** (deferred from wave 4, built once): one `VoiceSampleButton` used on the voice page
   (plays that voice) and on the character page next to the voice dropdown (plays the shown character's
   assigned voice). The label is "Stop" from the click on while `IVoiceTestService` tests this voice (by
   `BackendVoice`, generation included) and "Play voice sample" otherwise, so it returns when playback ends.
   Disabled without live generation (`Configuration.HasLiveGeneration`) and, on the character page, while no
   voice is assigned ("(none)"). Leaving the page (Back, previous/next, other character/voice, a real tab change,
   window hide) stops a sample of this voice. `IVoiceTestService` is fixed for this: the running sample is keyed
   by `BackendVoice` and carries the current VoiceTest cancel epoch (today it does not, so after any VoiceTest
   queue clear, e.g. stopping a clip on the character page, every later sample is silently dropped and the button
   sticks on "Stop"); `StopVoice()` stops only the sample's own playback (never an NPC line) and makes a sample
   that is still queued or generating obsolete, so it is never played; the testing state ends when the own sample
   ends, fails or is dropped; `TestStateChanged` handlers only mark state (node writes happen in the frame update).
5. **Voice edit service**: `IVoiceEditService` / `VoiceEditService` (DI, constructor injection) with one setter
   per voice field (enabled, volume, random, narrator, adult/child/elder, note, allowed gender, allowed race,
   all races) plus reset genders / reset races, addressed by `BackendVoice`; each resolves the stored voice,
   writes only on a change, persists it through `INpcDataService.SaveVoice` (DB upsert) and
   `INpcDataService.RefreshSelectables` (so voice picking and the character page see it at once), logs one Info
   line and raises `VoiceChanged(backendKey)`. This fixes the lost-write bug of the starting point (changelog
   BUG FIXES line). The narrator setter keeps today's rule (one config key `Configuration.NarratorVoice`, saved
   with `Configuration.Save()`; ticking sets the voice's backend key, unticking clears it only when it names
   this voice). The list, the voice page and the character page's voice options refresh from `VoiceChanged`
   (UI refresh) and `VoicesRevision` (voice objects replaced).
6. **Shared wrap navigation**: one pure `WrapNavigation` helper (neighbor with wrap, position text) used by the
   voice page, the character page (`CharacterListView.Neighbor` / `PositionText`) and the Settings pages
   (`SettingsPageView.OverviewNeighbor`); behaviour of the existing two unchanged (their tests stay green;
   `CharacterListView.Neighbor` / `PositionText` stay as forwarding members). The character page's
   `VolumeDebounce` becomes a generic keyed debounce used by both pages.
7. **Removal**: `NativeVoiceConfigWindow`, `NativeConfigWindow.VoiceConfigWindow`, its `OwnedWindows()` yield,
   the toggle row and `[+]` panel logic (`VoicesToggleRowHeight`, `ToggleGameVoicePanel`, `ToggleVoicePackPanel`,
   `CollapseVoicePackPanel`, `_gvExpanded`, `_vpExpanded`), the E2E steps `section:game-voice:toggle`,
   `section:voice-pack:toggle`, `scroll:voices-panel:*`, and every Loc key no code uses afterwards.
8. **E2E**: sweep steps for the voice list, voice page (open first, Back, previous/next), voice sources page
   (open, Back, scroll end/start), controls for the page fields (read-only) and the sample buttons (state only,
   never clicked), stage actions that change page fields through the page's own handlers and restore them; every
   stage that used the removed toggles moves to the sources page; a new `ui` part `ui:voice-page` (scope of the
   part in the plan). `ui:loc` sees the new pages through the sweep. No new dropdown: no `DropDownCase`, the
   registration count stays 15 (see Acceptance criteria).
9. Docs, Claude Design screens (new `Voices`, `VoicePage`, `VoiceSources`; `CharacterDetail` gets the sample
   button), changelog EN/DE, tester checklist.

## Out of scope

- Wave 6 (Engine page aligned with the wizard), the Logs source dropdown.
- Splitting the over-budget docs sub-files (`e2e-run-ui.md`, `config-window-and-wizard.md`,
  `Windows/CLAUDE.md`, `kamitoolkit.md`, `characters-page.md`); this wave adds its detail to a new
  `docs/claude/windows/voices-page.md` and only short pointers to the others.
- Cosmetic VCM wording leftovers (wave 4 audit F5).
- Aborting the engine-side generation of a stopped sample (it finishes on the engine but is never played; an abort
  needs a cancel path through `IBackendService`, claimed by plan
  `2026-12-12-dialog-lag-bubble-thread`).
- Changes to voice pack download semantics, game-voice reference logic, `IGameVoiceReferenceService`, the Game
  Voice Characters windows, and any file claimed by plan `2026-12-11-npc-identity-suggestions` or
  `2026-12-12-dialog-lag-bubble-thread`.
- New voice fields or changes to voice selection rules (`IsSelectable`, `FitsNpcData`).

## Acceptance criteria

- [x] The Voices tab shows search, "Voice sources" button, header and list; "Configure" opens the voice page in
      the same window; Back returns to the list at the same first visible row.
- [x] Previous/next on the voice page wrap over the filtered list and the position text matches
      (`VoicePageView` / `WrapNavigation` tests with concrete voices); `CharacterListViewTests` and
      `SettingsPageViewTests` stay green unchanged.
- [x] Every voice page field and the list row's enabled/volume are stored in the database without a Save
      button through `IVoiceEditService` (tests on a real `NpcDataService` with in-memory SQLite read the value
      back through a fresh `GetEchokrautVoices()`; a test that is red on the old write path exists);
      narrator tick/untick sets/clears `Configuration.NarratorVoice`; reset genders/races store the values
      `INpcDataService.ReSetVoice*` computes and the page shows them incl. body type and "All".
- [x] Volume and note writes are debounced per voice key and flushed before every change of the shown voice
      (`KeyedDebounce` tests with `FakeTimeProvider`); the character page volume keeps its behaviour.
- [x] The voice sources page shows both sections with all their controls; the E2E panel-end check judges each
      section on its own (a cut last control of either section fails; unit test for each); Whisper +
      voice-actor-change checkboxes are visible only in developer mode.
- [x] "Play voice sample" on the voice page and the character page plays the right voice, shows "Stop" from the
      click until its own sample ends, is disabled without live generation (character page also without a voice),
      and a running sample of that voice stops when its page is left while an NPC line is never stopped
      (`VoiceSampleController` and `VoiceTestService` tests with concrete voice keys; E2E reads the states).
- [x] Code grep `grep -rnE "NativeVoiceConfigWindow|VoiceConfigWindow|EKVoiceConfig|VoicesToggleRowHeight|ToggleGameVoicePanel|ToggleVoicePackPanel|LayoutVoicesToggleRow|WithGameVoiceCollapsedAsync|section:game-voice:toggle|section:voice-pack:toggle|scroll:voices-panel" --include=*.cs Echokraut Echokraut.Tests`
      and doc grep `grep -rnE "NativeVoiceConfigWindow|VoiceConfigWindow|\[\+\] Voice pack|\[\+\] Game voice|voices-panel" CLAUDE.md Echokraut/Windows/CLAUDE.md Echokraut/Services/CLAUDE.md docs/claude Testing/checklist.json`
      are empty; `NativeWindowManager.OwnedWindows()` yields no removed window and still yields both confirm
      popups.
- [x] No new `DropDownNode` in the changed files; `DropDownRegistrationTests` still counts 15 sites and is green.
- [x] Every new UI string has DE/FR/JA in `Loc.cs` (`LocAssert.Translated` test per new key); unused keys of
      the removed popup/panels are gone.
- [x] Quick verify green on the final plan tree.
- [x] In-game E2E stage `ui` green on the final build (sweep incl. voice list, voice page, voice sources page,
      controls, `ui:voice-page`, search, reopen-lists, lang/loc, panel-ends, packages, developer-mode parts,
      `ui:dropdown-close`) and stage `game-voice` part `after-reload` green or skipped for its documented reason.
- [x] Docs updated (doc artifacts list), design screens synced (`design-cli synced`), changelog EN/DE and
      `Testing/checklist.json` updated.

## Post-merge checks

- Full verify on `main` (no-CI rule of the repo) once the session's work on `main` is done.
- Before the developer pushes Echokraut: `git ls-remote` against the Echotools submodule URL shows 8dbd19a (or
  newer) pushed.

## Open questions

None.
