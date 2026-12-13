# Windows - Characters tab (list + character page)

Does not load by itself - read it before working on the Characters tab. Plan: `docs/plans/2026-12-12-ui-characters-page.md`.

The main window's Characters tab (`DeveloperModeView.CharactersTab`) is the one place to see and edit characters: level 1
is the list, level 2 one character's page with a Back button, both in the same window. There is no separate clip
manager, clip detail or NPC edit window. Harvesting is not triggered here (Game Data Tools owns the data pipeline).

| Part | File |
|---|---|
| List level, filters, footer batch, openers | `Windows/Native/NativeConfigWindow.Characters.cs` |
| Character page | `Windows/Native/NativeConfigWindow.CharacterPage.cs` |
| E2E steps, read-only fields, stage actions | `Windows/Native/NativeConfigWindow.CharactersE2e.cs` (ids in `NativeConfigWindow.E2eSweep.cs`) |
| Row views | `CharacterListRowNode.cs` (+ `CharacterListRowContext`), `CharacterClipRowNode.cs` (+ `CharacterClipRowContext`) |
| Off-thread load, newest wins | `CharacterLoad<T>` (`CharacterLoad.cs`) |
| Shared batch state | `CharacterBatchRunner` (`CharacterBatchRunner.cs`) |
| Pure rules (tested) | `Helper/Functional/CharacterListView`, `CharacterPageView` (+ `PageRow`, `CharacterVoiceOptions`, `IdentityOptions<T>`, `PendingPick`), `CharacterTarget`, `KeyedDebounce<CharacterRow, float>` (comparer `CharacterListView.ByCharacterId`), `DebounceView`, `ClipRowView` |
| Data | `DataClasses/CharacterRows.cs` (`CharacterRow`, `ClipFacts`, `ClipGroup`, `CharacterRowQuery`); services `IVoiceClipManagerService` (`LoadCharacterRows`, `LoadClipGroups`, `MissingClips`, `SavedClips`), `ICharacterEditService` |

## List (level 1)
- Controls: search (`TextInputNode`, "Search name or voice..."), "Show" (NPCs / Players) and "Quests" (All, Main
  Scenario, Side Quest, Unlock / Class Quest, Beast Tribe, Repeatable, Seasonal Event, Non-Quest Dialog;
  `CharacterListView.QuestFilters`) dropdowns, static column header Name | Race - gender | Voice | Clips, the recycled
  `ListNode<CharacterRow, CharacterListRowNode>`, footer button + `StatusProgressBar`. No engine status in the footer.
- **Show and Quests are service-side**: a change builds a new `CharacterRowQuery(Players, QuestType, ClientLanguage)` and
  reloads (to the top). `LoadCharacterRows` returns one row per mapped character of that kind and language that has a
  DB character; without a quest filter characters with `0 / 0` are included, with one only characters with clips of that
  type, and the counts cover that type. Saved = clips with local audio. `CharacterRow` is identity only (id, name, game
  gender, game race, language, voice display name, saved, total, kind), never an `NpcMapData` reference.
- **Search is client-side**: `CharacterListView.Filter` matches `Name` or `Voice` (trimmed, case-insensitive), sorted by
  name; trailing debounce `DebounceView.SearchDelay` (250 ms, injected `TimeProvider`), goes to the top.
- **Off-thread build**: `RequestCharacterBuild` snapshots the query on the frame thread and starts the load through
  `CharacterLoad<T>` (a new start cancels the old one, an older result or error is dropped, a cancel leaves nothing).
  `OnUpdate` takes the newest result: Race - gender texts from the canonical entries (effective values,
  `CharacterListView.RaceGenderTexts`, passed as `CharacterListRowContext`), one `Options` set, one scroll through the
  scrollbar path (first visible row read before `Options`).
- **Refresh coalescing**: `VoiceClipUpdated`, `VoiceClipLogged`, a page write, a batch end and a change of the mapped
  counts only set a dirty flag (any thread); the frame thread starts a 500 ms window from the first flag
  (`DebounceView.RefreshDelay`) and then reloads keeping the first visible row. A filter change during a running load
  keeps its "to the top". Events are subscribed in the ctor and unsubscribed in `Dispose`.
- Row click (`EnableSelection = true`, no interactive children, Name verbatim) stores the row; `OnUpdate` opens its page
  with the filtered list as it is now (previous/next walk that snapshot).
- **Footer**: "Generate all missing" = every clip without local audio of the filtered rows, restricted to the Quests
  filter (`MissingClips(rows, questType)`); counter "saved / total clips" over the filtered list
  (`CharacterListView.TotalsText`). The button reads "Stop" while the batch runs; disabled without live generation
  (`CharacterPageView.CanUseGenerateButton`).

## Character page (level 2)
- Header: Back, `<` previous, name + " - race - gender - NPC|Player" (effective values, `CharacterPageView.HeaderText`),
  `>` next, position "12 / 340" ("- / 340" when the character is not in the snapshot). Previous/next wrap; an id not in
  the snapshot goes to the first row (`CharacterListView.Neighbor`).
- Left: voice dropdown (`CharacterPageView.VoiceOptions`: "(none)" first, voices `IsSelectable` for the EFFECTIVE gender,
  race and body type plus the assigned voice, unique labels from `VoiceOptionList`) with "Play voice sample" to its right (`voices-page.md` > Sample button; key = the assigned voice, none for "(none)"), volume slider 0..200 % with text,
  "Voice this character" (`IsEnabled`), game-voice line and developer button (see Game voice), "[+] Advanced" with race
  and gender dropdowns (`IdentityOptions<T>`: every enum value, the game's value marked "(game)").
- Right: "Voice clips - saved / total", "Generate missing" (reads "Stop" while the batch runs) and "Delete saved" for all
  groups of the character, a progress bar (action text: waiting for live lines / generating / last batch summary / last
  single-clip result, `VoiceClipGenerationText`), static header (play column, Source, Text, Timestamp) and ONE recycled
  `ListNode<PageRow, CharacterClipRowNode>`.
- **Groups and clips in one list**: `LoadClipGroups` (off the frame thread) returns groups Main Scenario first, then
  ascending quest type, Non-Quest Dialog last; a player has one group labelled "Chat". Clips inside a group by text
  source, timestamp, text. `CharacterPageView.Flatten` makes header rows (`PageRow.Clip == null`: quest-type icon,
  "[-] Main Scenario  180 / 200") followed by their clips unless collapsed. One fixed `ItemHeight` for both kinds.
  Default collapse = every group but the first (`DefaultCollapsed`); a click on a header's text toggles it, then
  `Options` is set again and the list scrolls back to that header.
- Clip rows: play/stop (generates first when the file is missing), regenerate, source, one line of the stored text
  (`[Game voice]` mark for clips from a game reference, `ClipRowView.Text`), timestamp; a click on the text opens the full
  text in `NativeTextViewWindow` (tooltip "Click for the full text"). Per-clip `ClipFacts` come from `LoadClipGroups`
  (plus the page's own marks after a regenerate or delete), never queried in `SetNodeData`. `ApplyState` re-derives icons
  and enabled state from `ItemData`; header rows keep both buttons hidden and disabled (`ApplyEnabled`), and a change of
  the enabled state marks the collision list stale. Clip clicks are deferred to `OnUpdate`.
- **Page refresh**: `VoiceClipUpdated` / `VoiceClipLogged` / batch end / single-clip result mark the page dirty;
  `LoadClipGroups` reruns coalesced (`RefreshDelay`, first event starts the window). Collapse state and the first
  visible row are kept (clamped by the scroll view).
- Enabled rules: without live generation the voice, race and gender dropdowns, regenerate and the generate buttons are
  disabled (dropdown picks are dropped then). "Delete saved" needs saved clips and no batch running, not live
  generation (`CharacterPageView.CanDeleteSaved`). Handlers re-check the same state.

## Immediate writes (no Save/Cancel)
- Every change is stored at once through `ICharacterEditService` (`SetVoice`, `SetEnabled`, `SetVolume`, `SetIdentity`).
  Each setter resolves the CANONICAL `NpcMapData` from `INpcDataService` by the row's identity (name, game gender, game
  race, language, kind), writes only on a change, logs one Info line and returns the stored entry (null = gone).
  `SetIdentity` takes the picked effective values; a value equal to the game's clears that override
  (`CharacterPageView.OverrideFor`, `SaveCharacterWithIdentityOverride`).
- **Dropdown picks** (voice, race, gender, and the list's Show/Quests) are only stored by the callback in a `PendingPick`
  and applied in `OnUpdate` (the KTK dropdown must not change from inside its own event); the last pick wins.
- **Silent fill**: page controls are filled only with `SetDropDownSilent` (option + label), `CheckboxNode.SetValueSilent`,
  `SliderNode.SetValueSilent`; the slider's `Range` is set before `OnValueUpdate`. Navigation never writes. Each control is
  written only when its value changed (mirror keys: voice options by id, `VoicesRevision`, effective gender/race, voice,
  body type; identity by id + effective race/gender). A dropdown is not refilled while it is open. A race/gender change
  or a voice list reload rebuilds the voice options.
- **Volume** (`SliderNode` has no drag-end event): `KeyedDebounce` (keyed by character id) holds one pending value bound to the row it was dragged
  on, due after `DebounceView.VolumeDelay` (300 ms). `Set` for another row hands back the old row's value, which is
  written for that row. `FlushPageVolume` runs before EVERY change of the shown character: open another page,
  previous/next, Back, outside opener, character gone, tab change and `OnHide`. A pending value is never re-targeted.
- **Canonical re-resolve**: the mapped lists are replaced (copy-on-write) after spoken lines, so the page keys the shown
  character by `CharacterRow` and re-resolves `CharacterListView.Canonical` whenever the list reference changed or after a
  write. A code-driven change (`EnsureFittingVoice`) therefore shows on the open page. A write that returns null, or a
  re-resolve that finds nothing (reset, E2E cleanup), returns the tab to the list.
- After a write the list is marked dirty and Home's last-line block re-renders.

## Batch generation and delete
- One `CharacterBatchRunner` per window, shared by the list footer and the page: it counts as running from the click on
  (before `MissingClips` has collected the clips), both levels show "Stop" and either button stops the same CTS. Collect
  and `GenerateAllUnsaved` run off the frame thread; the window takes the end once (`TakeEnded`) for the summary text and
  the refresh. A stop before generating or an error leaves no summary.
- Page "Generate missing" = `MissingClips([row], null)` (all groups of the character).
- "Delete saved": `SavedClips(row)` off the frame thread, then `NativeConfirmWindow` "Delete {0} saved clips of {1}?"
  (`InternalName` `EKCharactersConfirm` = `NativeConfigWindow.CharactersConfirmId`, exposed as `CharactersConfirmWindow`
  and yielded by `NativeWindowManager.OwnedWindows()`); confirm runs `DeleteAllSaved` on the thread pool. A result for
  another character than the shown one is dropped.

## Openers
- `IWindowManager.OpenCharacter(CharacterTarget, MainWindowOpener)`: `MainWindowRoute.Decide` with
  `NeverCloses(opener)` (true for `TalkToolbarCharacter`, `HomeEditCharacter`, `GameDataToolsCharacters`: open or switch,
  never close), then `NativeConfigWindow.OpenCharacterAt(target, tab)`. The target is stored and applied in `OnUpdate`
  (survives the `OnSetup` of a closed window): filter reset by `CharacterListView.FilterFor` (Show = its kind, Quests =
  All, search empty for a mapped character, else the speaker's name), back to the list, reload; once the rows arrive the
  target's row (`CharacterListView.RowFor`) opens its page. Unresolved or not in the rows -> the list stays.
- `CharacterTarget.Resolve(message, mappedNpcs, mappedPlayers)`: players for a `Pc` speaker, else NPCs, same name and
  language; `Npc` null when not mapped (Home shares this resolution).
- Talk toolbar music-note button -> `NativeWindowManager.OpenCharacterForCurrentDialog()` =
  `OpenCharacterFor(dialogState.CurrentVoiceMessage)`; Home "Edit this character" -> `HomeEditCharacter` (only for a
  resolved character); Game Data Tools button -> `CharacterTarget.None` with `GameDataToolsCharacters` (the list).
- The tab keeps its level while the window stays open. A reopen (`OnSetup` builds new nodes) starts on the list, groups
  collapsed to the default (`ResetCharactersState`), search empty and Quests on All (as the VCM did since 0.20.0.0,
  `ui:reopen-lists`); only Show (NPCs/Players) survives the close.

## Game voice line and developer button
- Always shown: `GameVoiceCharacterListView.ResolutionText` ("off (the game-voice reference is turned off)" without the
  opt-in). Resolve off the frame thread (DB instance ids + `IGameVoiceLookupService`; no game audio is read), restarted on
  every change of the shown character and on `IGameVoiceCharacterService.Changed`; a result for another character id is
  dropped. Developer mode adds the button (`PlanNpcEdit`: Open / Create / ShowConflict); details in
  `game-voice-characters.md`.

## KamiToolKit pitfalls that apply here
- List and page nodes are top-level nodes of the Characters panel, shown by level (`ApplyCharacterLevelVisibility`). Both
  `ListNode`s are hidden through `SetRecycledListVisible` (a hidden `ListNode` keeps `HasCollision` and swallows clicks).
- Every level, visibility or layout change (Advanced section, developer button) sets `_collisionListStale`; the window
  re-flows once in `OnUpdate`.
- Dropdowns are added last so their open lists draw over the rest. All five (`characters:show`, `characters:quests`,
  `page-voice`, `page-race`, `page-gender`) are registered in `DropDownRegistry`; switch points call
  `_dropDowns.CollapseOpen(this)`: `ShowCharactersList` (Back), `OpenCharacterPage` for another character or from the
  list, `OpenCharacterAt` (opener target), Advanced closed (`LayoutPageLeft`), and the top tab change (`ShowTopPanel`).
  No local collapse helpers (`kamitoolkit.md` > Open dropdowns).
- Write-on-change caches (`_charButtonText`, `_charProgressShown`, page mirror keys and texts) and the level are reset in
  `OnSetup`, else the new nodes are never written (the cache still holds the value of the old nodes).
- Measuring `TextNode`s (label and Source widths) are disposed at once, never attached.

## Stored text with placeholders
The page shows the STORED text, placeholders included: it must not substitute the local player's name into
`-PlayerFirstName-` & co. The row is player-independent, and the substitution silently no-ops while the player-name cache
is cold, so the same row used to read differently before and after the session's first dialog (which looked like the DB
row had been overwritten). See `docs/claude/services/dialog-pipeline.md` -> "Player-name placeholders".

## E2E
Steps (`tab:characters`, `list:characters:end|start`, `page:characters/page`, Back, previous/next, group toggle, Advanced,
`list:clips:end|start`, `text:clips:open-first`), controls (Show/Quests picks, search, generate-all state, read-only page
fields through `E2eSweepSteps.ReadOnly`) and stage actions are registered in `NativeConfigWindow.E2eSweep.cs` and
implemented in `NativeConfigWindow.CharactersE2e.cs`. Page steps are `Guarded` (refused while the list has no row, the group toggle also until the groups are loaded);
`LevelScrollView` shows the right level before a list scroll. The set actions run the page's own pending-pick / slider
path, never the service directly. Dropdown cases for part `ui:dropdown-close`: list dropdowns switch `top-tab`,
`character-page`, `open-other-character`; page dropdowns `top-tab`, `character-back`, `open-other-character`, race/gender
also `advanced-closed`. Details: `docs/claude/services/e2e-run-ui.md`.
