## Voice Clip Manager Service (`IVoiceClipManagerService` / `VoiceClipManagerService`)
- Encapsulates voice clip actions and the clip data of the Characters tab, so the window stays thin
  (`docs/claude/windows/characters-page.md`).
- `PlayVoiceClip()` uses `TextSource.VoiceTest` to bypass dialog-closed check.
- `StopPlayback()` stops current message + clears VoiceTest queue.
- `DeleteAudioForVoiceClip()` calls `StopPlayback()` + `Thread.Sleep(100)` before delete (BASS holds file lock).
- `GetAudioPath()` uses `SavePath` from DB if available, falls back to computed path.
- `GenerateForVoiceClip()` stores the path through `LogVoiceClipGeneration`.
- **Characters tab data** (all run in `Task.Run` and honour the token, `OperationCanceledException` on cancel):
  - `LoadCharacterRows(CharacterRowQuery)`: one `CharacterRow` per mapped character of the kind and language that has a
    DB character, sorted by name. Without a quest filter `0 / 0` rows are included; with one only characters with clips
    of that type, and both counts cover only that type. Saved = clips with local audio; `Voice` = display label
    (`VoiceOptionList.LabelForKey`).
  - `LoadClipGroups(row)`: groups Main Scenario first, then ascending quest type, Non-Quest Dialog last; a player has
    one group (`QuestType.None`, shown as "Chat"); clips by text source, timestamp, text; per-clip `ClipFacts`
    (`HasAudio`, `IsGameVoice`) and the group's saved count.
  - `MissingClips(rows, questType)`: clips without local audio of the rows (row order, then group and clip order),
    restricted to the quest type when set (list footer: filtered rows + Quests filter; page: one row, all groups).
  - `SavedClips(row)`: clips with local audio over all groups ("Delete saved" count and input of `DeleteAllSaved`).
- `BuildVoiceMessage()` constructs `EKEventId` from base via `new EKEventId(baseId.Id, baseId.TextSource)`.
- **Auto alias generation**: when `Configuration.AutoGenerateShareableAliases` is on, every successful `GenerateForVoiceClip` for a clip with `HasPlayerPlaceholder` automatically calls `GenerateAliasVariant(clip, isMale: true)` and `GenerateAliasVariant(clip, isMale: false)` afterward. Each runs as its own backend call; alias-variant failure is logged at warning level and does not fail the main generation. The alias text is `TalkTextHelper.GetPlayerAlias(clip.Language, isMale)` — uses the **clip's** language, not the current client language. Audio file paths diverge naturally because the substituted text differs (alias name vs. real player name).
- **Results carry a reason, not a bool** (2026-11-26): `GenerateForVoiceClip` → `VoiceClipGenerationResult` (`Generated`/`NoVoice`/`UnresolvedPlayerName`/`BackendFailed`/`Disabled`/`Preempted`), `GenerateAllUnsaved` → `BulkGenerationSummary` (counts per reason, distinct speakers without voice, `BackendUnreachable`, `Stopped` — a stop via the token ends the run, it does not throw). Texts in `Helper/Functional/VoiceClipGenerationText` (localized, `Keys` checked by `LocAssert`); the Characters list footer and the character page show them in their progress bar. Before, "No voice assigned" was only a log warning and the clip counted as done.
- **Generation goes through `IBackendService.GenerateBatchVoiceAsync`, never `GenerateVoice` and never the voice message queue** (queue cancellation/epochs belong to live lines; `CancelBySource(Dialog)` would kill batch entries on every advance). Live first: it waits until the live queue (`PendingGeneration+Generating+ReadyToPlay+Playing`) has been empty for `LiveIdleGrace` (2 s; `IsWaitingForLive` → "paused for live dialogue"). On EchokrauTTS `ProcessGenerationAsync` calls `PreemptBatch` → `StopGenerating(batch job id)` (also when the id arrives after the live line, under the slot lock); the batch call buffers the whole stream in memory **inside** the in-flight window and returns `Preempted` without audio, because **the wrapper ends a cancelled stream cleanly** — a cut clip would look complete. `GenerateYieldingToLive` retries up to `MaxPreemptRetries`. AllTalk: no per-job cancel, so only the wait between clips; its global stop on a live skip marks a running batch request preempted. Tests: `BackendServiceBatchTests` (poll seam `PollDelayForTests`), `VoiceClipManagerServiceTests`.
