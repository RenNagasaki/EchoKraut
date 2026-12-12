# UI redesign wave 4: Characters page replaces Voice Clip Manager, clip detail and NPC Edit

Implementation plan: [2026-12-12-ui-characters-page](../plans/2026-12-12-ui-characters-page.md)

## Goal

The main window's Characters tab becomes the one place to see and edit characters: a list (level 1) and a
character page (level 2, same window, Back button) replace the Voice Clip Manager window, the Voice Clip
Detail window and the NPC Edit popup. All three windows are removed. Source: the local proposal
`.claude/ui-redesign/echokraut-ui-structure-proposal.md` (section "Characters", entry points table, wave 4) and
the Claude Design screens `Characters` and `CharacterDetail` (artifact "Echokraut UI Redesign").

## Starting point

- `main` at da3b247 (wave 3): main window `NativeConfigWindow` with tabs from `DeveloperModeView.MainTabs`
  (Home 5, Characters 6, Voices 1, Engine = Backend 4, Settings 0, Developer 3). The Characters tab is a
  placeholder (`NativeConfigWindow.Characters.cs`: hint line + "Open Voice Clip Manager").
- `NativeVoiceClipManagerWindow` (928 lines): NPCs/Players tab bar, quest-type dropdown, search (250 ms
  debounce), virtualized `TreeListNode<VcRow, VoiceClipRowNode>` built off the frame thread (`VcmTreeView`),
  footer "Generate All Unsaved" for the chosen quest type with progress bar, backend status label, gear icons.
- `NativeVoiceClipDetailWindow`: one quest-type group of one character, recycled
  `ListNode<VoiceClipEntity, VoiceClipDetailRowNode>` (play / regenerate per clip, source, timestamp, one line
  of text, click = full text), "Generate All Unsaved" / "Delete All Saved" / "Edit Character".
- `NativeNpcEditWindow`: race, gender, voice, volume, enabled with Save/Cancel; overrides through
  `INpcDataService.SaveCharacterWithIdentityOverride` (override only where it differs from the game value);
  game-voice line + developer button (`GameVoiceCharacterListView.PlanNpcEdit`: Open / Create / ShowConflict).
  Owned by `NativeWindowManager.OpenNpcEdit`; opened from the clip detail and Home's "Edit this character".
- Openers of the VCM: Characters placeholder button, Talk toolbar music-note button, Game Data Tools button.
- E2E stage `ui` sweeps the VCM and the detail window, walks the `npcs`/`players` trees, searches
  "Echokraut Selftest 01" (10 hits), reopens lists, checks languages, uses the VCM as the "other window" of the
  focus check; stage `game-voice` part `npc-edit` drives NPC Edit through `action:edit-character:<name>`.

## Scope

1. **Characters list** (Characters tab, level 1, design `Characters`): search (name or voice display name, 250 ms
   trailing debounce, client-side over the loaded rows), "Show" dropdown NPCs / Players and "Quests" dropdown
   (All, Main Scenario, Side Quest, Unlock / Class Quest, Beast Tribe, Repeatable, Seasonal Event, Non-Quest
   Dialog; both service-side: a change loads new rows), recycled list with columns Name | Race - gender | Voice |
   Clips `saved / total` (one row per mapped character of the language, `0 / 0` included; the Name column shows
   the name verbatim); a row click opens the character page. Rows are built off the frame thread; DB/clip events
   refresh coalesced (500 ms) and keep the first visible row; filter and search changes go to the top. Footer:
   "Generate all missing" (toggles to "Stop" while running) + progress bar + counter "saved / total clips" over
   the currently filtered list (search + Show + Quests; the old counter covered the whole language); disabled
   without live generation. No engine status label in the footer (Home shows the engine state).
2. **Character page** (level 2, design `CharacterDetail`): header Back, previous / next character (wraps over
   the filtered list as it was when the page opened), name + " - race - gender - NPC|Player", position
   "12 / 340" ("- / 340" when the character is not in that list). Left section: voice dropdown (options as NPC Edit
   filters them: `IsSelectable` for the effective race/gender/body type + the assigned voice; unique labels from
   `VoiceOptionList`, "(none)" first), volume slider, "Voice this character" checkbox (`IsEnabled`),
   game-voice line (always shown, as NPC Edit today: the resolution text, "off" without the opt-in; developer
   mode adds the existing Open/Create/conflict button; developer decision 2026-12-12), collapsed "Advanced"
   with race and gender dropdowns where the game's value is marked "(game)". Right section: "Voice clips -
   saved / total" with "Generate missing" (toggles to "Stop") and "Delete saved" for all groups of this
   character, a progress bar below them (text: waiting for live lines / generating / last batch summary / last
   single-clip result, as the detail window shows today); one recycled list with collapsible quest-type group
   header rows (quest-type icon, "[+]/[-] Main Scenario  180 / 200"; players have one group "Chat" as in the VCM)
   and clip rows (play, regenerate, source, one line of stored text with placeholders, timestamp; click on the
   text = full text popup) (Source column and icons kept: developer decision 2026-12-12). "Delete saved" asks
   first through `NativeConfirmWindow` ("Delete {0} saved clips of {1}?"; developer decision 2026-12-12); it
   stays usable without live generation (as today) and is dimmed while a batch runs or nothing is saved.
   Without live generation race, gender, voice, regenerate and the generate buttons are disabled (as today).
   A character that disappears while its page is shown (reset, E2E cleanup) returns the tab to the list.
3. **Immediate writes** (developer decision 2026-12-12): every change on the page is saved at once through
   one service (`ICharacterEditService`): voice, enabled, race/gender override (picking the game value removes
   the override). Volume: KamiToolKit's `SliderNode` has no drag-end event, so a trailing debounce of 300 ms
   (injected `TimeProvider`) keyed by the character id; a pending value is flushed for its own character before
   previous/next, Back, a tab change and close. Page controls are filled silently (no write on navigation);
   dropdown picks are applied in `OnUpdate` (KTK dropdown rule). The page and the service always act on the
   canonical `NpcMapData` (the mapped lists are rebuilt after spoken lines), so a code-driven voice change
   (`EnsureFittingVoice`) shows on the open page. Changing race/gender or a voice list reload rebuilds the
   voice options. No Save/Cancel.
4. **Batch generation** (developer decision 2026-12-12): list footer = every clip without local audio of the
   characters the filtered list shows (all their groups that match the Quests filter); page buttons = all
   groups of that character. One batch state per window, shared by footer and page: whichever started it, both
   show "Stop" and stop the same run, and it counts as running from the click on (before clips are collected).
   The clip data for a batch is collected off the frame thread by the service, not by window code.
5. **Entry points**: Talk toolbar music-note button -> main window, Characters, page of the current speaker
   (resolved like Home's last line); not resolvable -> the list with the filter reset and the search set to the
   speaker's name when there is one. Home "Edit this character" -> that character's page; Game Data Tools button
   -> Characters list (tooltip "Open the Characters list"). Opening a character from outside resets the list
   filter so the character is in it (search cleared, Show = its kind, Quests = All). These openers open or
   switch, never close the window. The Characters tab keeps its last level while the window stays open; a
   reopen of the window (`OnSetup`) starts on the list with groups collapsed to the default.
6. **Removal**: `NativeVoiceClipManagerWindow`, `NativeVoiceClipDetailWindow`, `NativeNpcEditWindow`,
   `VoiceClipRowNode`, `VoiceClipDetailRowNode`, `VcmTreeView` (its debounce members move to a shared
   `DebounceView`, used by the list and by the Game Voice Characters windows), `IWindowManager.ToggleVoiceClipManager`
   / `OpenNpcEdit`, `MainWindowOpener.VcmConfigButton`, `OwnedWindowIds.VoiceClipManager` / `VoiceClipDetail` /
   `NpcEdit`, the VCM-only actions, the placeholder (`HomeView.CharactersHint`, `OpenVoiceClipManagerLabel`) and
   every Loc key no code uses afterwards. `IVoiceClipManagerService` (business logic) stays.
7. **E2E** (developer decision 2026-12-12: 1:1): every VCM / detail / NPC Edit check moves to the Characters
   list and page of the main window, plus steps for Back, previous/next wrap, group collapse and the Talk
   toolbar route; page fields are read through read-only controls and changed through stage-owned actions that
   run the page's own pick path and restore the original value (they write at once). The VCM gear/status label
   check is removed with the VCM footer.
8. Docs, Claude Design screens `Characters` / `CharacterDetail` synced to the result (the "Play voice sample"
   button is removed from the design: not part of this wave; Source column and icons added), changelog,
   tester checklist.

## Out of scope

- "Play voice sample" next to the voice dropdown (developer decision 2026-12-12: comes with wave 5, built once
  for the Voices page and the character page).
- Waves 5-6 (Voices drill-down + voice sources, Engine page), the Logs source dropdown, rerouting `/ekdata`.
- Changes to the Game Voice Characters windows (list + detail stay their own windows) beyond switching their
  debounce calls from `VcmTreeView` to `DebounceView`; changes to `IVoiceClipManagerService` generation
  semantics (only data-collection methods are added).
- Any change to the files claimed by plan `2026-12-11-npc-identity-suggestions`.

## Acceptance criteria

- [x] The Characters tab shows the list with search, Show, Quests and the four columns; a row opens the
      character page in the same window; Back returns to the list at the same first visible row.
- [x] Previous/next on the page wrap over the filtered list (last -> first, first -> last) and the position
      text matches (`CharacterListView` / `CharacterPageView` tests).
- [x] Voice, enabled, volume, race and gender changes are stored without a Save button; picking the game's
      race/gender value removes the override (`CharacterEditService` tests against an in-memory DB).
- [x] List "Generate all missing" collects exactly the missing clips of the filtered list, the page buttons
      exactly those of the character (service tests with concrete clip ids); the footer counter equals the
      filtered totals.
- [x] Talk toolbar button, Home "Edit this character" and the Game Data Tools button open the routes of scope 5
      (`MainWindowRoute` tests: never `Close` for these openers).
- [x] "Delete saved" asks first and deletes exactly the character's saved clips; a pending volume is stored
      for the character it was dragged on, never for the one shown after previous/next (tests).
- [x] `grep -rnE "NativeVoiceClipManagerWindow|NativeVoiceClipDetailWindow|NativeNpcEditWindow|VoiceClipRowNode|VoiceClipDetailRowNode|VcmTreeView|ToggleVoiceClipManager|OpenNpcEdit|VcmConfigButton|OwnedWindowIds\.(VoiceClipManager|VoiceClipDetail|NpcEdit)\b" Echokraut Echokraut.Tests`
      is empty; `NativeWindowManager.OwnedWindows()` yields no removed window.
- [x] Every new UI string has DE/FR/JA in `Loc.cs`; unused keys from the removed windows are gone.
- [x] Quick verify green on the final plan tree.
- [x] In-game E2E stage `ui` green on the final build (sweep incl. the Characters list and page, controls,
      search `Echokraut Selftest 01` -> 10, reopen-lists, lang, panel-ends, developer-mode parts) and stage
      `game-voice` part `npc-edit` green or skipped for its documented reason.
- [x] Docs updated (doc artifacts list), design screens `Characters` + `CharacterDetail` synced
      (`design-cli synced`), changelog EN/DE and `Testing/checklist.json` updated.

## Post-merge checks

- Full verify on `main` (no-CI rule of the repo) once the session's work on `main` is done.

## Open questions

None.
