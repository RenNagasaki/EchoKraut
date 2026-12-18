# Windows - Voices tab (list, voice page, voice sources page)

Does not load by itself - read it before working on the Voices tab. Plan: `docs/plans/2026-12-13-ui-voices-page.md`.

The main window's Voices tab (`DeveloperModeView.VoicesTab`, live generation only) has three levels in the same window
(`VoicesLevel { List, Voice, Sources }`, field `_voicesLevel`): the voice list, one voice's page and the voice sources
page. There is no voice popup any more (removed in wave 5).

| Part | File |
|---|---|
| List level, row writes, level switching | `Windows/Native/NativeConfigWindow.VoiceSelection.cs`, row view `VoiceListRowNode.cs` (+ `VoiceListRowContext`) |
| Voice page | `Windows/Native/NativeConfigWindow.VoicePage.cs` |
| Voice sources page (header, layout of the two panels) | `Windows/Native/NativeConfigWindow.VoiceSources.cs`; panel contents `.VoicePack.cs`, `.GameVoice.cs` |
| E2E steps, read-only controls, stage commands | `Windows/Native/NativeConfigWindow.VoicesE2e.cs` (ids in `.E2eSweep.cs`) |
| Sample button | `VoiceSampleButton.cs` (renders) + `VoiceSampleController.cs` (logic, tested) |
| Pure rules (tested) | `Helper/Functional/VoicePageView`, `VoiceListView`, `WrapNavigation`, `KeyedDebounce<TKey,TValue>` |
| Writes | `IVoiceEditService` / `VoiceEditService`; samples `IVoiceTestService` |

## List (level 1)
- Search (name or note) and the "Voice sources" button in one row, static header En | Voice name | Note | Volume, recycled
  `ListNode<EchokrautVoice, VoiceListRowNode>`; the narrator is marked "(Narrator)" (resolved by `NarratorVoicePolicy`).
- Rows keep the enabled checkbox and the volume slider (developer decision 2026-12-13). The row context carries keys and
  delegates only (`SetEnabled(key, bool)`, `SetVolume(key, int)`, `PendingVolume(key)`, `Configure(key)`): a recycled
  row never holds a voice object. A row with a pending volume shows the pending value.
- "Configure" opens the voice page with a KEY snapshot of the filtered list (previous/next walk it). Back rebuilds the
  list with the current filter and restores the first visible row clamped (a voice whose edited note no longer matches
  the search is then not in the list).

## Voice page (level 2)
- Header: Back, `<`, name with the narrator mark (`OneLineText` cut to the space between `>` and the position), `>`,
  position "3 / 42" ("- / 42" when the key is not in the snapshot). Previous/next wrap (`VoicePageView.NeighborKey`
  over `WrapNavigation`).
- Left (plain nodes): enabled, use as random NPC voice, use as narrator voice, adult / child / elder voice, note
  (`MaxCharacters = 80`), volume slider 0..200 + value text (`CharacterPageView.VolumeText`), sample button.
- Right: ONE `ScrollingListNode` with allowed genders (+ Reset genders), "All", the race grid (one `SimpleComponentNode`,
  3 columns, all of `Constants.RACELIST`) and Reset races. Labels `Loc.S(enum.ToString())`.
- The narrator checkbox mirrors `Configuration.NarratorVoice == key` (as the popup did); the header uses the resolved
  narrator. "All" = every `RACELIST` race allowed (`VoicePageView.AllRaces`).
- The page holds `_vpgKey` and the key snapshot, never voice objects. On `VoiceChanged` for the shown key or a
  `VoicesRevision` change it re-resolves (`VoicePageView.Resolve`) and refills every control silently (write-on-change
  caches), except the volume slider / note input while their debounce is pending for the shown key (else the slider
  jumps back). A key that no longer resolves returns the tab to the list.

## Immediate writes (no Save/Cancel)
- Every change goes through `IVoiceEditService` (key-addressed setters, `bool changed`). Each resolves the stored voice
  from `INpcDataService.GetEchokrautVoices()`, writes only on a change, persists with `SaveVoice` (DB upsert, bumps
  `VoicesRevision`) and `RefreshSelectables` (voice picking and the character page see it at once), logs one Info line
  and raises `VoiceChanged(key)`. The narrator is the config key `Configuration.NarratorVoice` (saved with
  `Configuration.Save()`, no DB write); unticking clears it only when it names this voice.
- ⚠ Voices live in SQLite. `GetEchokrautVoices()` maps NEW objects on every call and `Configuration.Save()` does not
  write them: before wave 5 the popup and the row edited throwaway copies and every change except the narrator was lost
  (`VoiceEditServiceTests.LostWrite_*`). Never write a voice field anywhere else.
- Volume (row and page) goes through `_voiceVolumeDebounce` (`KeyedDebounce<string, float>`, `DebounceView.VolumeDelay`),
  the note through `_voiceNoteDebounce` (`KeyedDebounce<string, string>`, `DebounceView.SearchDelay`), both
  `OrdinalIgnoreCase`. Both are flushed before every change of the shown voice: Back, previous/next, voice sources, a
  real tab change, `OnHide`, voice gone, outside opener.

## Voice sources page (level 2)
- Header Back + title "Voice sources" + the developer-only "Game voice characters..." button at the right end
  (`LayoutVoiceSourcesHeader(dev)`, called from `OnSetup` and `ApplyDevControls`).
- Section titles are fixed `TextNode`s ABOVE their panels, never inside them (the E2E band judge needs titles that do not
  scroll). `_vpPanel` (voice pack) above with a fixed height = sum of its node heights + spacing (the hidden target label
  is counted), `_gvPanel` (game voice) below with the rest. ⚠ The two stay separate `ScrollingListNode`s: one list with
  more controls made its last controls vanish (`game-voice-characters.md`).
- Both progress bars are `StatusProgressBarHeight` (34) tall: the bar's 14 px action label sits at y 14 but the drawn
  12 pt text needs ~17 px, so a shorter node gets its status text clipped at the scrolled game-voice panel's end (E2E
  panel-ends, 2026-12-13).
- Whisper + voice-actor-change checkboxes stay developer-mode only (`.DeveloperMode.cs`). Confirm popups unchanged.

## Sample button
- One `VoiceSampleButton` on the voice page and one next to the character page's voice dropdown (the dropdown is narrowed
  by the button width; key = the shown character's assigned voice, null for "(none)").
- `VoiceSampleController`: "Stop" while `IVoiceTestService.TestingKey` equals its key (from the click on, generation
  included), else "Play voice sample"; disabled without live generation or key. `TestStateChanged` only sets `Dirty`;
  node writes happen in the frame update, which also calls `IVoiceTestService.Refresh()`.
- `StopIfOwn()` at every leave point of each page, at a REAL top-tab change only (`index != _activeTopTab`), and on
  `OnHide`. Both buttons are disposed at the start of `OnSetup` and in `Dispose`.
- `VoiceTestService` (wave 5 fix): keyed by `BackendVoice`; stamps the current VoiceTest cancel epoch on the sample
  (without it, any `ClearQueue(TextSource.VoiceTest)`, e.g. the character page's clip Stop, made every later sample
  obsolete); tracks its own playback from `CurrentMessageChanged`; `StopVoice()` stops only its own stream, or makes a
  queued/generating sample obsolete through `ClearQueue(TextSource.VoiceTest)` (also drops a queued Characters clip play).
  A stopped sample still finishes generating on the engine; it is never played.

## Levels and openers
- The E2E list scroll (`ShowVoicesListForSweep`) applies a pending rebuild (`BuildVoicesIfPending`) first: a search
  typed while another tab was shown rebuilds on the next frame and would reset a scroll made now to row 0.
- The tab keeps its level while the window stays open; `OnSetup` (reopen) starts on the list with the search empty and
  every write-on-change cache reset. The tab disappearing (engine switch to Audio Files Only) resets the level and stops
  an own sample.
- No new dropdown on this tab: the `DropDownRegistry` count stays as it was (15 sites).

## E2E
Registered in this order after `tab:voices`: list `voices` (`LevelScrollView`, shows the list level), `type:voice-search`
(the input handler selects the tab and the list level), `page:voices/page` (guarded: a row exists), `button:voices:back`,
`button:voices:previous`, `button:voices:next`, `button:voices:sources`, `button:voice-sources:back`,
`scroll:voice-sources:end|start`. Read-only controls `voice-page-*` (header, position, key, each checkbox, all-races,
note, volume, genders, races in list order), button controls `button:voices:sample`, `button:characters:sample` (state
only, never clicked). Stage commands `action:voice-page-open:<key>` and `action:voice-page-set:<field>=<value>` run the
page's own handlers (`OwnedWindowActions.VoicePageOpen/VoicePageSet`). The sweep skips the page steps with a note when
no voice is listed. Parts and judges: `docs/claude/services/e2e-run-ui-pages.md`.
