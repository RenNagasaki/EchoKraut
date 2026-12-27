# Fix dialog freezes, bubble thread errors and voice re-picks

Implementation plan: [2026-12-12-dialog-lag-bubble-thread](../plans/2026-12-12-dialog-lag-bubble-thread.md)

## Goal

Opening an NPC dialog must not freeze the game, speech bubbles must be voiced again, and an NPC must keep
its voice across lines. Source: a player dalamud.log of 2026-12-12 (v0.20.0.1, about 7,700 characters in the
database).

## Starting point

- **Freeze (3.3 to 5.5 s per Talk start, 21:38-21:44 in the log):** every character write in
  `DatabaseService` outside `BulkMode` calls `RefreshCharacterCaches()`, which reloads ALL characters
  with their contexts twice (npc + player query). `NpcDataService.SaveCharacter` does 2-3 such writes, on
  the framework thread for Talk lines. With 7,659 characters each block took about 2 s; the log shows no
  other line inside it.
- **Bubbles silent:** `AddonBubbleHelper.OpenChatBubbleDetour` dispatches `ProcessSpeechAsync` via
  `Task.Run` on purpose (DB work off the game thread). The processor then reads the live object off the
  framework thread: `speaker.ObjectKind` (throws `Not on main thread!` on every bubble), `BaseId`,
  race/gender through `ICharacterDataService`, `Position` in `GetBubbleName` (error swallowed: unnamed
  bubble NPCs collapse into one `BB-<zone>` character), `SpeakerObj.Position/BaseId` in `LogVoiceClip`
  (error swallowed: clip never logged), `_gameObjects.LocalPlayer` and `GetSpawnedNpcBaseIds`. The chat
  path swaps the speaker to LocalPlayer and then awaits language detection over HTTP, so it reads
  off-thread today as well.
- **Voice re-pick:** for an existing character ("Vath keeneye", Gnath) `BackendService.EnsureFittingVoice`
  judged the stored voice unfitting on every line (11 times in 6 minutes), picked a new random one and
  saved it, which triggers the freeze above each time. Female voices for this male Gnath are expected
  (Gnath is an ungendered race); the repeated replacement is the bug. Candidate causes, not yet proven:
  `NpcMapData.Voice` resolves the key against the entry's own `Voices` list, which `Plugin.cs` seeds from
  the legacy `Configuration.EchokrautVoices` and which misses voices added later (voice pack), while the
  pick comes from `_db.GetVoices()`; `EnsureFittingVoice` runs before the body-type correction in
  `GetOrCreateNpcDataAsync`, so a body type left wrong on the shared entry (e.g. by
  `VoiceClipManagerService.BuildVoiceMessageInternal`) makes a fitting voice look unfitting;
  `EnsureFittingVoice` blanks the shared `voice` field while picking, which a concurrent line (bubbles
  run on worker threads again after this plan) can observe.

## Scope

- Speaker data (identity, position, local player, spawned NPC base ids) captured once on the framework
  thread into an immutable `SpeakerSnapshot`; the processor reads only the snapshot for these.
- Character cache in `DatabaseService` updated per written character instead of a full reload.
- The cause of the voice re-pick proven by a test and fixed: voice key resolved against the current voice
  list, body type corrected before the fit check, no blanking of the shared voice field during a pick.
- `VoiceClipManagerService.BuildVoiceMessageInternal` no longer writes a clip's `BodyType` onto the
  shared cache entry (decided 2026-12-14: same defect class as the re-pick).
- Changelog bullets (EN/DE) for the three user-visible fixes (see open question).

## Out of scope

- Game-voice batch build keeps calling `AsrCheckAsync` after the engine stopped
  (`GameVoiceReferenceService.cs`, claimed by `2026-12-11-npc-identity-suggestions`): handed to that plan.
- Speaker prefix `(-Name-)` stored by the harvest and spoken by the pre-generation: files claimed by
  `2026-12-11-npc-identity-suggestions`; follow-up plan after its merge.
- Removing `NpcMapData.Voices` (written by `VoiceClipManagerService` and E2E files of another plan).
- Backlog only: `GetENpcBase` ArgumentOutOfRangeException in BattleTalk, `RunInstance`
  ObjectDisposedException (disposed DbContext).
- Moving `SaveCharacter`/`LogVoiceClip` writes off the framework thread in general.

## Acceptance criteria

- [x] Bubble path: with an `IGameObject` that throws `InvalidOperationException` on every member and a
      snapshot captured beforehand, the message is queued with the snapshot's ObjectKind, BaseId, race
      and gender, `GetBubbleName` receives the snapshot's Position, and the logged voice clip carries the
      snapshot's NpcBaseId (test red before); the pure bubble-name overload gives distinct names for
      distinct positions (`TalkTextHelperTests`).
- [x] `IVoiceMessageProcessor.CaptureSpeaker(IGameObject?, EKEventId)` (the event id carries the TextSource and ties the race/gender log lines to the line) is called inside the bubble detour
      before `Task.Run`; the chat path captures the swapped speaker before its first await; no code that
      runs inside the snapshot-only core method (or is called from it) reads an `IGameObject` member or the
      object table. Checked by reading the diff plus `grep -n "speaker\.\|SpeakerObj\.\|_gameObjects\."
      Echokraut/Services/VoiceMessageProcessor.cs`: remaining hits are only in the capture method, in
      `SpeakerObj =`/`SpeakerFollowObj =` assignments, on `NpcMapData` locals, or on cached
      `IGameObjectService` members that do not touch the object table (`LocalPlayerName`,
      `GetEffectivePlayerContentId`).
- [x] A first-time NPC gets its body type from the snapshot before its first voice pick, so a child NPC is
      not given an adult voice and then re-picked (test).
- [x] After each character writer (`UpsertCharacter`, `UpsertContext`, `EnsureContext`,
      `SetIdentityOverride`, `DeleteCharacter`, `DeleteCharacterIfEmpty` and any other caller of
      `RefreshCharacterCaches` outside bulk/wipe) the cached npc and player lists equal a fresh full reload
      (test per writer on a real in-memory SQLite DB); after a wipe the lists are empty, and the end of bulk
      mode still ends with a full reload; `DeleteCharacterIfEmpty` does no cache work in `BulkMode`.
- [x] No character writer outside `BulkMode` calls the full `RefreshCharacterCaches()` any more.
- [x] A test reproduces the re-pick through the public API (an existing character whose stored voice fits
      gets a new voice on the next line), red before, green after; the stored voice stays and nothing is
      saved.
- [x] A stored voice that is missing from the current voice list or truly unfitting is still replaced
      with a fitting one; an ungendered race may get voices of any gender (test).
- [x] Building a voice message for a clip whose body type differs from the cached character's leaves the
      cached entry's `BodyType` and voice unchanged; the message itself uses the clip's body type; a
      cached entry without a voice still receives the pick (test in `VoiceClipManagerServiceTests`).
- [x] Changelog bullets EN/DE in sync for the current post-bump version.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green on the final tree.

## Post-merge checks

- In-game on the reference installation with the large database: the frame gap at a Talk start for a
  known NPC is below 100 ms in dalamud.log (YesAlready per-frame lines), no `Not on main thread` for
  AddonBubble, no `EnsureFittingVoice ... replaced unfitting` repeats for the same NPC.

## Open questions

None. Decided 2026-12-12: this plan starts only after `2026-12-12-ui-characters-page` is merged (it
claims `Echokraut/Resources/Changelogs/**`). Before the claim: rerun the GitHub tag lookup from CLAUDE.md
and set `shared` to the changelog files of the then-current post-bump version.
