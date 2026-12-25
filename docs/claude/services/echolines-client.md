# Services - Echolines client

## Echolines community line database (client, phases 3 / 3b / 7)

`ILineSubmissionService` / `LineSubmissionService` reports dialogue lines to the Echolines service so
lines missing from the plugin's own data can be found. Server side lives in its own repo; the wire
format, limits and consensus rules are quoted in `docs/` of that repo, not restated here.

- **Base address is `RemoteUrlsData.EcholinesUrl`** (`RemoteUrls.json` → `echolinesUrl`), not a
  constant: the service can move without a plugin release, and **an empty value switches reporting
  off entirely** — that is the kill switch if the service has to go down.
- **Call site is step 3.5 in `VoiceMessageProcessor`**, *not* `LogVoiceClip`. `LogVoiceClip` sits
  behind four early returns, two of which fire in None mode — precisely the installations whose
  reports matter most, because they never generate audio and so never learn which lines exist.
- **The payload hash keeps the old truncated stem**: `EcholinesPayload.Hash` uses `TalkTextHelper.VoiceMessageToFileName` (120-char cut, no hash suffix) on purpose, so the server key stays stable while local WAV names hash long lines (`AudioFileName`).
- **`EcholinesRules` is the pure, tested half**: source whitelist, language code, suppression key,
  chunk maths, and the privacy guard. Anything decidable without a network or a game belongs there.
  - **Whitelist, never a blacklist.** The call site is passed by *every* source, so a source added to
    `TextSource` later must stay silent until someone adds it on purpose. `Chat_IsNeverReportable` is
    the test that matters — chat is player-authored text.
  - Reported sources: `AddonTalk`, `AddonBattleTalk`, `AddonBubble`. `AddonSelectString` /
    `AddonCutsceneSelectString` are deliberately out (user, 2026-09-07): candidates, but still buggy,
    and in a *shared* database a wrong line that reaches three votes becomes everyone's.
  - The privacy guard rejects text still carrying the player's name **including the first name alone**
    — FFXIV addresses the player by first name far more often than by full name. Name parts of two
    characters or fewer are skipped, or a character called "Yu Li" would silence half the dialogue.
- **Suppression set = "this installation already sent it"**, not "we know this line". Whether the line
  is in the local DB or has audio is irrelevant. Persisted to `echolines-sent.txt` in the plugin
  config directory, appended only after a successful send.
- **Live path**: buffered, flushed every 60 s or at 50 lines, ≤200 lines per request, on a timer
  thread — never the frame thread. A failed send is **dropped, not queued**: a retry queue grows
  without bound during an outage, and one lost report costs nothing when the database is fed by many
  installations.
- **Bulk import (3b)**: `SubmitHarvestAsync` walks the language's stored lines in pages of 1000, one
  request roughly every 11 s (the server's import budget is a few per minute — a harvest is meant to
  take hours). Resume position per language in `Configuration.EcholinesImportProgress`.
  - `GetVoiceClipsForLanguage` orders **by id, not by timestamp**: the run is resumable, so the order
    has to be stable across calls; a timestamp order reshuffles as new lines arrive mid-run and would
    silently skip or repeat pages.
  - `EcholinesRules.ResumeChunk` restarts from zero when the saved position no longer fits the current
    harvest. Skipping costs data and nothing downstream could detect it; restarting only costs time.
  - **Only an unfiltered harvest submits.** A quest-type-filtered run is a partial picture, and
    shipping it as if it were complete is worse than shipping nothing.
- **"Paged" flag** (`EcholinesLine.Paged`, wire `paged`, only written when true; 2026-11-23): the game
  shows long `quest/*`/`cut_scene/*` rows over several Talk boxes, the harvest reports them whole, live
  only the box texts — so the whole row never got a live vote. Server keeps it sticky and catches it up
  on known lines (server repo › `PagedFlagTests`).
  - **Harvest/import**: `EcholinesRules.LikelyPaged` = `AddonTalk` and > `PagedGuessMinChars` (300; DE
    box ≈ 260 chars, JA boxes hold fewer → only misses, never invents). A guess; the sheet has no marker.
  - **Live**: certain. `ContinuationResult.PagedRow` (set by `DialogContinuationService.ContinuePage`,
    i.e. `PagedRowFor`/`EndInRow` matched a row longer than the box) → `VoiceMessageProcessor` step 3.5b
    reports the box AND the whole row (`paged: true`). Only with `JoinSplitSentences` on — the index is
    not built otherwise.
  - **Suppression key** gets a `\0paged` suffix only when flagged: old keys in `echolines-sent.txt`
    stay valid, and a line already sent without the flag goes out exactly once more with it.
- **`installId` is created on first use**, not in the config initialiser — an existing config must not
  silently gain one before the user has seen the switch.
- **One switch, two places, one value**: `Configuration.ShareLinesWithCommunityDb`, default on, in the
  first-time wizard and Settings → Storage and sharing. Existing users never see the wizard again, so **the
  changelog entry is their disclosure**, not documentation.

### Phase 7 — what was actually dead
Only `UploadVoiceLine` (the per-line JSON upload to Drive) had no caller and was removed from
`IGoogleDriveSyncService`, `GoogleDriveSyncService` and `DriveUploadService`. ⚠ **`DriveUploadService`
itself stays** — the plan said to delete it, but it also hosts `UploadFile`, which `AudioFileService`
uses for the WAV upload. `DriveLinkHelper` and the whole download side stay too.
