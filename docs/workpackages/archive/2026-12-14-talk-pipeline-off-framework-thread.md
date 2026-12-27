# Talk, BattleTalk, SelectString and chat speech processing off the framework thread

Implementation plan: [2026-12-14-talk-pipeline-off-framework-thread](../plans/2026-12-14-talk-pipeline-off-framework-thread.md)

## Goal

A dialogue line no longer blocks the game's frame while Echokraut works on it. Today Talk, BattleTalk,
SelectString, CutSceneSelectString and chat lines run the whole speech pipeline on the framework thread up to
the queue enqueue, including the first EF Core queries of the session. Bubbles already run it off the framework
thread on a `SpeakerSnapshot` (plan archive `2026-12-12-dialog-lag-bubble-thread`); the other sources follow.

## Starting point

In-game measurement 2026-12-14 (reference installation, large database, build 056b026 / 98f9dfc):
- First Talk after the plugin loaded: the frame was blocked 482 ms; about 330 ms of it between the
  `ProcessSpeechAsync` debug line (voice message info) and `ProcessVoiceMessage`, i.e. `LogVoiceClip`,
  `GetMutedBaseIds` and `TryLoadCachedAudio` = the first EF Core queries on the framework thread.
- Warm Talk starts of known NPCs: 23-30 ms. A new NPC (voice pick + character save): 125 ms.
- `VoiceMessageProcessor.ProcessSpeechAsync(eventId, IGameObject?, ...)` captures the snapshot synchronously and
  calls `ProcessCoreAsync`. For Talk/BattleTalk/SelectString the core never really awaits (`CleanTextAsync` and
  `GetOrCreateNpcDataAsync` complete synchronously for NPCs), so everything up to `_backend.ProcessVoiceMessage`
  runs inside the caller's `HandleChange` on the framework thread. Chat awaits language detection and already
  continues off-thread.
- `AddonBubbleHelper.OpenChatBubbleDetour` captures the snapshot in the detour and runs the snapshot overload in
  `Task.Run`.
- Constraints already in the core: the cancel epoch is stamped first; the sentence continuation (`_continuation.Apply`)
  must see boxes in display order (before the first await); a box that is only the end of the previous sentence
  raises `AlreadySpoken`, whose handler (`AddonTalkHelper.AdvanceAlreadySpoken`) marshals its click to the framework
  thread itself. `LipSyncHelper.HoldGameLipsWhile` awaits the returned task and only cancels a CTS on release.

## Scope

- `VoiceMessageProcessor`: after a synchronous prefix the rest of `ProcessCoreAsync` runs on the thread pool, for
  every source and the self-test. Prefix = cancel epoch stamp, `IsBackendAvailable` check (unchanged order, so
  `AlreadySpoken` still only fires with a backend), sentence continuation, the already-spoken early return, and
  the game-state reads the rest needs: voice volume (`IVolumeService.GetVoiceVolume`: native SoundManager +
  `IGameConfig`) and the zone (`ILuminaService.GetTerritory`: `ClientState.TerritoryType` + an unsynchronised
  cache), carried on `SpeakerSnapshot` as plain values (`GameVoiceVolume`, `ZoneName`,
  `TalkTextHelper.MapParameters?`), never as a Lumina row.
- Serial lane for the dialogue sources Talk, BattleTalk, SelectString, CutsceneSelectString (synchronous and
  so ordered today): the off-thread part of a line starts only after the previous line of the same source has
  finished it, so alias tie-breaks (`WasSpeakerResolved`/`MarkSpeakerResolved`), `EnsureFittingVoice` and the
  queue see lines one by one in arrival order, as today, just not on the framework thread. Different sources
  do not wait for each other. Chat and bubbles
  keep today's unordered behaviour (chat already continues off-thread after language detection; bubbles already
  run in their own `Task.Run`), so a slow language detection (5 s timeout) or a new NPC never holds later lines.
- Obsolete lines: a line whose source epoch was bumped (advance, close) neither publishes
  `CurrentVoiceMessage` / `MarkSpeakerResolved` nor reaches the queue. Checked right after the switch (before DB
  work, see Open questions for logging) and again right before publishing.
- Cancel by the caller's source: `IAddonCancelService.Cancel` takes the source of the addon the click/close came
  from (each helper passes its own), and on an advance also flushes the message's source when it differs; it no
  longer derives what to flush from `CurrentVoiceMessage` alone, which is published late now. The close path
  flushes only the given source (AddonTalk), as today.
- `AddonBubbleHelper` drops its own `Task.Run` (the processor owns the switch).
- Every event raised after the switch and every native/game read after it is listed in the plan ("Event
  handlers") with "thread-safe (why)" or the fix; fixes outside the claims are reported, not made.
- Changelog v0.20.0.1 EN/DE (BUG FIXES), docs `docs/claude/services/dialog-pipeline.md`.

- Audit F-6 (developer decision 2026-12-14): a line whose Talk dialog closed meanwhile (closing does not bump
  the epoch while "Cancel voice on text advance" is off) still plays but is not published or marked;
  `IDialogStateService.EndDialog` replaces `ClearResolvedSpeakers` and counts `DialogNumber`.

## Out of scope

- Speeding up the DB queries themselves or pre-warming EF Core.
- The voice pick / character save of a new NPC beyond what moving off-thread gives.
- Ordering for chat and bubbles (kept as today).
- Lip sync, playback, the toolbar; the addon helpers only change their cancel call (own source).
- `DialogStateService`: `CurrentVoiceMessage` is already `volatile`, no change.
- Files claimed by plan `2026-12-11-npc-identity-suggestions`.

## Acceptance criteria

- [x] `ProcessSpeechAsync` returns to its caller before `LogVoiceClip`, the mute lookup, `TryLoadCachedAudio` or
      `ProcessVoiceMessage` run (manual scheduler: none has run when the call returns, all after running it;
      fails or does not compile on the unchanged code).
- [x] Continuation and `AlreadySpoken` stay synchronous in call order (scripted continuation mock: box 1 appends
      a head, box 2 has it stripped; `Apply` ran for each box before its call returned; the queued `Text` values
      are the scripted ones; a sentence-end-only box raises `AlreadySpoken` before the call returns and queues
      nothing).
- [x] Serial lane: of two Talk (and two BattleTalk) lines, the second's off-thread part starts only after the
      first finished (with the manual scheduler run in reverse order, queue and last `CurrentVoiceMessage` follow
      arrival order); a Talk line is not held by a pending BattleTalk line; a faulted first line does not hold
      the second; a line that stops in the prefix (no backend, already spoken) or whose start throws takes no
      lane slot, so the next line of that source still runs.
- [x] A line whose epoch is bumped between the call and the scheduler run neither publishes
      `CurrentVoiceMessage` nor reaches the queue; the same when the bump happens after DB work but before publish.
- [x] Cancel by source: with a published SelectString message, a Talk advance through `AddonCancelService`
      calls `ClearQueue` for AddonTalk and AddonSelectString (mocked playback); the close path only for
      AddonTalk. Combined with the processor test "epoch bumped -> not queued" this covers the skipped line.
- [x] Volume and zone are read in the prefix: after the call returns, changing the mocked volume / zone name no
      longer changes the queued message's volume or the logged zone; after the switch neither
      `GetVoiceVolume` nor `GetTerritory` is called (mock verify on the processor's own dependencies).
- [x] The rest starts on the injected scheduler even when the caller runs inside another `TaskScheduler`
      (self-test / E2E call through `RunOnFrameworkThread`); tests await the returned tasks.
- [x] Bubbles go through the processor's switch without their own `Task.Run`; existing bubble tests green.
- [x] "Event handlers" section filled (each row thread-safe with reason, or fixed, or reported).
- [x] Changelog v0.20.0.1 EN/DE entry, `dialog-pipeline.md` updated; `v0.20.0.1` still above the latest GitHub tag.
- [x] Green `VERIFY_LEVEL=quick node .claude/verify.js` on exactly the final tree.

## Post-merge checks

- In-game on the reference installation after the next deploy (no E2E active): first Talk after a plugin reload
  and warm Talk starts below 100 ms frame gap in dalamud.log (YesAlready per-frame lines), no "Not on main thread".

## Open questions

- Q1 (developer): a line that became obsolete (player advanced past it or closed the dialog) before its
  off-thread part ran: should it still be logged to `voice_clips` (`LogVoiceClip`) and reported to the line
  submission? Today a Talk line is always logged because it is processed synchronously.
  Answer (developer, 2026-12-14): yes for both (the line was shown in game; the Characters page and the community
  database learn it); an obsolete line skips only publish (`CurrentVoiceMessage`, `MarkSpeakerResolved`) and queue.
