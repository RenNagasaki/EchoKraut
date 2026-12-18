# Windows - Characters tab: writes, batch, stored text

Moved verbatim from `characters-page.md` on 2026-12-14 (size budget). Does not load by itself - read it before changing what the Characters tab stores, generates or deletes.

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

## Stored text with placeholders
The page shows the STORED text, placeholders included: it must not substitute the local player's name into
`-PlayerFirstName-` & co. The row is player-independent, and the substitution silently no-ops while the player-name cache
is cold, so the same row used to read differently before and after the session's first dialog (which looked like the DB
row had been overwritten). See `docs/claude/services/dialog-pipeline.md` -> "Player-name placeholders".
