# Windows — DialogTalkController: toolbar dropdown, click suppression

Moved verbatim from `Echokraut/Windows/CLAUDE.md` on 2026-11-20 (file was over the 15k budget). Does not load by itself — read it before working in this area.

## In-dialog toolbar voice dropdown (`DialogTalkController`)
- Options are built via `VoiceOptionList.BuildLabels` (`Helper/Functional/`), **not** `voices.ConvertAll(v => v.VoiceName)`. `EchokrautVoice.VoiceName` is a display name derived from the sample filename, so two samples can produce the same label (`Male_All_NPC001.wav` / `Male_All-Elder_NPC001.wav` → both "NPC001") and a filename made only of grammar tokens produces an empty one. Duplicates get the sample filename appended; empty ones fall back to it.
- The offered voices are cached in `_dropDownVoices` and the picked label is resolved with `VoiceOptionList.Resolve` against **that** snapshot. The old name lookup in a freshly fetched list returned the first same-named entry, so picking the second voice silently applied the first — the selection looked ignored.
- The "did it actually change?" test compares `BackendVoice` against `Speaker.voice` (the persisted key), not object references: `NpcMapData.Voice` resolves through the per-instance `Voices` list and yields null when that list was never populated.
- The dropdown needs `DialogState.CurrentVoiceMessage` to have a `Speaker` — see the dialog-lifecycle section in `docs/claude/services/dialog-pipeline.md` for why that is published before the mute/no-voice/volume skip checks.
- ⚠ **The rebuild cache key is three values, not just the speaker** (fixed 2026-09-26). `OnUpdateInner`
  runs every frame, so the option list is only rebuilt on a change — but keying that on
  `speaker.ToString()` alone missed both ways the content can change under a *constant* speaker:
  - the voice **list** changes (voices reloaded / added / removed). Tracked by
    `INpcDataService.VoicesRevision` → `IDatabaseService.VoicesRevision`, a counter bumped on every
    replacement of `DatabaseService._cachedVoices`. Needed because `GetVoices()` hands out a cache:
    a caller cannot otherwise tell a reloaded list from the one it already has.
  - the speaker's **assigned** voice changes elsewhere — the character page (`ICharacterEditService`)
    writes the canonical `NpcMapData`, which can be the very instance the toolbar reads, and
    `ToString()` covers gender/race/name only.
  So the key is `speakerKey + VoicesRevision + speaker.voice`.
- **Preselect with `VoiceOptionList.LabelForKey(voices, speaker.voice)`, never `LabelFor(voices, speaker.Voice)`.**
  The `NpcMapData.Voice` getter resolves the key through that character's own `Voices` snapshot and
  answers null for a voice that only arrived with the latest reload — the dropdown then shows no
  selection although the voice is right there in the list.
- **The assigned voice is force-added to the options** when the race/gender filter would reject it
  (a voice picked before a gender correction, a narrator). Otherwise the selection reads as empty and
  picking something else is the only way out of it. Same rule as the character page's voice dropdown
  (`CharacterPageView.VoiceOptions`).
- **The music-note button** (tooltip "Open character in Echokraut") runs the window manager's
  `OpenCharacterForCurrentDialog`: main window, Characters tab, the page of the current speaker
  (`CharacterTarget.Resolve` on `DialogState.CurrentVoiceMessage`); not resolvable -> the list searching
  for the speaker's name (`docs/claude/windows/characters-page.md` > Openers).

## Clicks in our own windows must not advance the dialogue
FFXIV's Talk addon advances on a click, and a click in one of our native windows reaches it unless we
suppress it. `DialogTalkController.SetWindowHitTest()` takes the hit-test. ⚠ **`AddonTalkHelper.OnPreReceiveEvent`
is the only Talk click listener**: it asks `IDialogStateService.ConsumesTalkClick` (the controller's
`ConsumesTalkClick`: owned window, toolbar row/background, open or just-collapsed voice dropdown; decision in the
pure `TalkDropDownState.RouteClick`) and on true calls `eventArgs.PreventOriginal()` and does not cancel the line;
otherwise it cancels (setting `AtkEventType = 0` is **not** enough — Dalamud forwards the modified event to the
original handler). The controller used to have its own listener: Dalamud does not order two listeners, and the
helper did not know the toolbar, so a click on Auto-advance/Mute/the dropdown cancelled the line (2026-12-14).
After every change here run the opt-in E2E stage `talk-click` (`docs/claude/services/e2e-run-talk-click.md`): it checks this path with
the real mouse.

The test lives in `NativeWindowManager.IsInsideWindow` + the pure `Helper/Functional/WindowHitTest`.
Both ways it silently under-reported were fixed 2026-09-26 — and a miss does not look like a UI bug,
it **skips dialogue lines**:
- ⚠ **The game draws an addon at `Size * Scale`, not at `Size`.** Comparing the click against the
  configured `NativeAddon.Size` made the rectangle too small at any HUD scale above 100%, and clicks
  in the missing right/bottom strip advanced the dialogue. Use the addon's own
  `GetScaledWidth(true)`/`GetScaledHeight(true)`, with `Size * addon->Scale` as the fallback for the
  frames before it has measured itself (it reports 0 between open and first layout).
- ⚠ **Every owned window has to be in the list, popups included.** `NativeWindowManager.OwnedWindows()`
  is the single source of truth. The confirm popups are created on
  demand by their parent window, so the manager cannot hold a reference of its own — they are reached
  through `NativeConfigWindow.CharactersConfirmWindow` / `GameVoiceConfirmWindow` / `LongLineConfirmWindow` / `VoicePackConfirmWindow` /
  `EngineSwitchConfirmWindow` and `NativeFirstTimeWindow.EngineSwitchConfirmWindow`. A new
  `NativeAddon` that is not yielded there is a dialogue-skipping bug waiting to be reported.

## Mute checkbox keys on `NpcBaseId`, never on `SpeakerObj` (fixed 2026-12-10)
- `VoiceMessageQueue.ReleaseGameReferences` sets `SpeakerObj = null` once an entry is terminal. Ticking Mute
  stops the line, so the toolbar lost its speaker in the same frame: the box went greyed out and dead until the
  next dialogue (the same happened after every line that finished playing). Measured with temporary logging.
- The toolbar reads `DialogMuteControl` (`Helper/Functional/`), keyed by `VoiceMessage.NpcBaseId`, which
  `VoiceMessageProcessor` sets when it builds the message. Never read `SpeakerObj` for toolbar state.

## Toolbar dropdown through the registry (plan 2026-12-13-dropdown-collapse-on-hide)
- `_voiceDropDown` is registered as `talk-voice` with owner = the `DialogTalkController` (why: `window-teardown.md` >
  Open dropdowns). `DisposeNodes` starts with `CollapseOpen(this)`, then `Forget(this)`: KamiToolKit's
  `AddonController` runs its Talk PreFinalize listener (the node disposal) before any other listener.
- `TalkDropDownCollapse` (created and disposed by the controller) listens to Talk PreHide + PreFinalize and collapses the
  owner's open dropdowns. Flags go through the pure `TalkDropDownState` (`TalkDropDownCollapse.cs`, tested in
  `TalkDropDownCollapseTests`):
  - pick / outside click (`OnCollapsed`): `AfterClickCollapse` = closed, `_suppressNextAdvance` true (unchanged).
  - Talk hide / finalize / `DisposeNodes` (`OnCollapsedByHide`): `AfterHideCollapse` = all flags false (the next
    dialogue's first click advances); audio paused for the dropdown is stopped, lip sync too (Q1, 2026-12-13).
  - Talk row switch-off (`ShowExtraOptionsInDialogue` off while open, `CollapseForRowHide`): `AfterRowHideCollapse` =
    all flags false, the dialogue box stays, so paused audio RESUMES (developer decision 2026-12-13).
- E2E: `SweepSteps` declares `DropDownCase("talk-voice", ...)`, or `SkipDropDown` while the row is hidden; the probe
  target `OwnedWindowIds.Talk` answers `DropDowns`/`SweepSteps`/`RunStep` (`docs/claude/services/e2e-run-ui-dropdowns.md`).
