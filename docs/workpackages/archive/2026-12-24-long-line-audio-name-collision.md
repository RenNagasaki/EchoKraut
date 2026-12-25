# Unique audio file names for long lines (no wrong cached audio)

Implementation plan: [2026-12-24-long-line-audio-name-collision](../plans/2026-12-24-long-line-audio-name-collision.md)

## Goal

Two dialogue lines of the same NPC that differ only after the first 120 normalized characters must get
their own clip row and their own WAV, so a cached line is never replayed for a different text. Users keep
their existing caches by default and can discard the possibly wrong ones themselves.

## Starting point

User report (v0.20.0.0, quest "Finding Your Voice"): Gerolt's line "... blacksmith. hyperconductive
Hvergelmir!" was generated; the next run's "... hyperconductive copy of the Draconomicon!" replayed the
Hvergelmir audio. Log 2026-12-23 23:42 and 23:52: the second line came from the cache in 3 ms.

Cause, verified in code:
- `AudioFileService.VoiceMessageToFileName` (and its twin `TalkTextHelper.VoiceMessageToFileName`)
  normalizes the text and truncates it to 120 characters. Both texts above normalize to 132 and 143
  characters with identical first 120.
- `DatabaseService.LogOrUpdateVoiceClip`: the exact `(CharacterId, NpcBaseId, OriginalText)` lookup misses
  the new text, then the orphan-resolve fallback matches `(CharacterId, WavFileName)` against ANY row, not
  only the text-less legacy rows it was written for. It overwrites the old row's text and returns its id;
  `VoiceMessageProcessor.TryLoadCachedAudio` finds that id's generation row and replays the old WAV. The
  same fallback merges `.ekpack` import entries (`AudioPackageService.ImportOne` passes `WavFileName`).
- Even with separate rows both variants share one path from `AudioFileService.GetLocalAudioPath`: the
  second generation overwrites the first, and the disk-adopt fallback (`TryFindExistingLocalAudio`)
  adopts the foreign file. Alias variants (`alias_gender` 1/2) whose gender-resolved text differs only
  after 120 characters collide the same way. Drive upload uses the same name.

## Scope

- One shared helper builds the audio file stem: texts whose normalized form is at most 120 characters keep
  exactly today's stem; longer texts get a 111-character prefix, `_` and the first 8 hex characters of the
  SHA-256 of the full normalized text (120 characters in total; `_` never occurs in a legacy stem because
  the normalization strips it). The helper also answers "is this stem a legacy truncated one for this
  text?".
- Every audio-file use goes through it: `AudioFileService` (local path, disk-adopt probe, Drive upload
  name), `VoiceMessageProcessor` (`WavFileName` of the live clip row), the duplicated normalization in
  `TalkTextHelper` stays only as the Echolines/VoiceLine text key.
- `LogOrUpdateVoiceClip`: the `WavFileName` fallback only matches rows whose `OriginalText` is empty.
- Settings > Storage and sharing: a button "Discard cached long lines" with a confirm window showing the
  number of affected clips. It deletes every generation row whose save path stem is a legacy truncated
  stem (all `alias_gender` variants included), deletes the WAV unless a kept generation row still points
  at the same file (paths compared after `Path.GetFullPath`, ordinal ignore case), and clears a clip row's
  `SavePath`/`SavedToDisk` when it pointed at a deleted file. The lines regenerate on next play or through
  batch generation. Greyed while batch generation or the discard runs.
- The discard question gets its own confirm window field (the config window already has several
  confirm windows; sharing one would drop an open question). The "close, dispose, create, open" step of
  `OpenGameVoiceConfirm` becomes one shared helper used by both.
- A new E2E scenario `local-save-long` proves two long lines of one speaker get two clips and two hashed
  WAVs in game.
- Changelog EN/DE with version bump, `Testing/checklist.json` item, Loc strings for every supported
  language checked by a test.

## Out of scope

- The Echolines payload hash (`EcholinesPayload.Hash`, `LineSubmissionService`) and `VoiceLine.GetFileName`:
  they keep the old truncated key (developer decision 2026-12-24, server key, no mixed state).
- Detecting or repairing clip rows that the buggy fallback already merged: not detectable from the DB; the
  discard button is the user's remedy.
- Renaming existing files on disk, a one-time prompt after the update, any automatic invalidation.
- Text-less backfill orphan rows whose WAV has a legacy truncated stem are no longer promoted by a live
  encounter (the live path now sends the hashed name). They stay orphans, the line gets its own row and
  regenerates; promoting them would guess which text owns the file.
- `DialogHarvestService` (claimed by the open plan `2026-12-11-npc-identity-suggestions`; harvest rows carry
  an empty `WavFileName` and are not affected).

## Acceptance criteria

- [x] A test with the two Gerolt texts from the report gives two different stems, both 120 characters,
      sharing the 111-character prefix; a text of at most 120 normalized characters gives exactly the old stem.
- [x] A test (red before the fix) shows that logging the second Gerolt text after the first through
      `LogOrUpdateVoiceClip` with the identical legacy 120-char `WavFileName` (old live path, old `.ekpack`
      manifests) creates a second clip row and leaves the first row's `OriginalText` unchanged.
- [x] The existing orphan-promotion tests (text-less legacy row matched by `WavFileName`) stay green.
- [x] A test shows `GetLocalAudioPath` gives different paths for the two Gerolt texts and the unchanged
      path for a short text.
- [x] A test shows an `.ekpack` import of two entries with the same `File` and legacy `WavFileName` but
      different texts creates two clip rows whose generations share the one file.
- [x] A test of the discard operation on a real in-memory SQLite DB: legacy-stem generations (player and
      alias rows, and an import name with `_2`) are removed and their files deleted; a short-text
      generation, a hashed-stem generation and a file still referenced by a kept row stay; a clip row
      pointing at a deleted file has `SavePath` cleared and `SavedToDisk = false`; the returned count is
      the number of distinct clips.
- [x] A generation whose text has exactly 120 normalized characters is discarded too (documented in
      `voice-clip-manager.md` and asserted in the discard test); the "short-text stays" case uses a text
      under 120.
- [x] The E2E scenario `local-save-long` exists, is registered after `local-save`, skips like `local-save`
      when local saving is off or has no folder, and its `RunAsync` tests (pass, same clip, second loaded
      locally, legacy stem, both clips and WAVs removed by cleanup) are green.
- [x] The Storage page shows the discard button with a confirm window; the button is registered as an E2E
      control (state only, no sweep step); the new strings live in a text helper whose test calls
      `LocAssert.Translated` for DE/FR/JP; the design artifact's Storage screen shows the button.
- [x] Changelog v{next}_EN/_DE in sync, version above the latest GitHub tag, embedded in the csproj;
      `Testing/checklist.json` has the new item with `"new": true` and the bumped version.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green on the final plan tree.

## Mixed states

| Combination | Behaviour |
|---|---|
| Old DB rows in a new client | Rows keep their legacy `WavFileName` and `SavePath`; the text hit still finds them and replays as before. Rows already merged by the old bug stay wrong until the user discards. |
| Old `.ekpack` into a new client | Two long entries of one NPC share one `File`; the import now creates two rows pointing at the same WAV (one plays the other's audio) until the user discards; discard catches both (legacy stem). |
| New `.ekpack` into an old client | Hashed `File` and `WavFileName` are unique, the old fallback finds nothing to merge. Safe. |
| Drive share with old and new clients | Old clients upload legacy names, new ones hashed names; a new client never adopts a legacy long file (disk probe uses the hashed name), so only a dead file remains. Old clients never look up hashed names. |
| Echolines server | Hash unchanged, no mixed state. |
| Discard with Drive download on | The next download brings the deleted legacy files back; nothing references them, so they only use disk space. |
| Downgrade to an old client | Old client probes legacy names: hashed WAVs are not adopted, rows with hashed `SavePath` still replay through the DB path; the old fallback may merge long lines again. |
| Old separate rows sharing one overwritten WAV | Both rows have legacy stems; discard catches both. |

## Post-merge checks

- After the next deploy to the gaming PC: an E2E run with the `scenarios` stage reports
  `scenarios:local-save-long` pass (no live click list on the real installation).

## Open questions

None.
