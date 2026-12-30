# Windows: threading

Moved verbatim from `Echokraut/Windows/CLAUDE.md` on 2026-11-26 (size budget). Never loads by itself.

## Backend calls must not run on the frame thread
`IBackendService.RefreshBackend` / `SetBackendType` → `ITTSBackend.GetAvailableVoices`
is a **blocking** HTTP call (`.GetAwaiter().GetResult()`; EchokrauTTS waits up to 60 s for the answer and 5 s for the
connection, AllTalk 5 s in all). Every UI path that triggers
it therefore wraps it in `Task.Run`: the deferred remap after a connection test
(`_pendingRemapAfterConnect` in `OnUpdate`), the "Reload voices" button, the engine-switch dropdown
(`ProcessBackendSelection` → `ITtsVoiceSyncService.SwitchEngine`), and `Plugin.StartActiveEngineInstance`
(reached from `HandleStartup`, which is bounced onto the framework thread). Without that, an
unreachable backend freezes the game for the full timeout. `SwitchInstanceTypeAsync` is safe on the frame thread: it
starts the load on the pool itself and does not wait for it.

This is safe for the UI because `VoicesMapped`/`CharacterMapped` handlers only set `_vsXxxNeedRebuild`
flags — no ATK node is touched off-thread; the node work happens in `OnUpdate`. Anything in those
handlers that *does* touch nodes must go through `IFramework.RunOnFrameworkThread` (see below).
⚠ Note this does **not** make `NpcDataService`'s mapped-NPC lists thread-safe — they are plain
`List<>` and already raced before this (see the audit doc's B5).

## Async callbacks touching ATK nodes
- Any `Task.ContinueWith` / `await` continuation that mutates KamiToolKit nodes (string properties, visibility, position, …) must be bounced back to the framework thread via `IFramework.RunOnFrameworkThread(...)` before touching the node. ATK is not thread-safe; mutating from a thread-pool thread can corrupt state or crash later.
- Pattern: `task.ContinueWith(t => _framework.RunOnFrameworkThread(() => { /* ATK mutations */ }))`. See `NativeFirstTimeWindow.TestConnection()` for the canonical example.

## Building list data off the frame thread (Characters tab)
Loading every character's clips is too much for the frame thread. Pattern (`NativeConfigWindow.Characters.cs` /
`.CharacterPage.cs` with `CharacterLoad<T>`): snapshot the inputs on the frame thread (query, rows, every `Loc.S` label:
`Loc.Override` can change between frames); the service method (`IVoiceClipManagerService.LoadCharacterRows`,
`LoadClipGroups`, `MissingClips`, `SavedClips`) does the DB work in `Task.Run` (methods that take `_writeLock`; cached
lists copied); `CharacterLoad<T>` cancels the previous start and keeps only the newest result, which `OnUpdate` applies
with one `Options` assignment. No node is touched off the frame thread. The page's per-clip facts are a
`ConcurrentDictionary` for the same reason (written by pool-thread continuations, read by `SetNodeData`).
