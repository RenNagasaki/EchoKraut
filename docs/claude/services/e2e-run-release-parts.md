## E2E: release test plan parts (plan 2026-12-07)

Parts that close open items of the release test plan (`docs/pre-release-ingame-checklist.md`, block
"Release-Testplan"). Each part is a standalone class with constructor seams (unit-tested without the game),
wired by `E2eCatalog`; parts that measure an engine run from `EngineStage.Extras.cs` right after the engine
passed (after its option part), once per run (`ctx.State.ResultOf` guards reloads).

**Engine parts** (`EngineStage.RunExtrasAsync`, budget `ExtrasTimeout` in `EngineStage.Timeout`):
- `options:pocket-language` (`E2ePocketLanguagePart`, after `engine:pocket` and `options:pocket-layers`): E2E-only
  client-language override `IEchokrauTtsInstanceService.SetClientLanguageOverride` (both launch paths send
  `ClientLanguageCode` as `--language`). fr + 6 layers -> Mode line `language=fr pocketLayers=6`, NDJSON key
  `pocket.layers_fallback` (`E2eInstallerLog.NdjsonKeys`), a French `/tts` with audio. ja -> stop first (the
  language block in `Launch` returns before its stop), then `StartInstance` must be refused: `LaunchFailure` =
  `LanguageBlockedStatus`, no new Mode line, port closed. Originals in mark `options-pocket-language-original`
  (same format as `options-pocket-original`, put back by `RestoreInterruptedOptions`); the override lives in
  memory (a reload clears it, `CleanupStage` clears it too). Proves the plugin's refusal, not how the JA text
  reads in a real JA client.
- `latency:qwen-0.6b` / `latency:qwen-1.7b` (`E2eLatencyPart`): 3 `no_cache` generations one after another
  through `IE2eWrapperHttp`; a `no_cache` request gets no `tts cache` line, so the job is not mapped by
  `X-Job-Id`: per generation `IE2eWrapperLog.Mark()`, then exactly one `tts request done ... first=<s>s` after
  the mark (`E2eInstallerLog.FirstAudioSeconds`). Median <= 1.0 s passes (user decision 2026-12-07: with the game rendering at 60 fps the GPU is
  shared, measured 0.89 / 0.92 s; with the game throttled 0.39 / 0.41 s, so run it with the background FPS limit off). Texts: equal length, no digits, unique per run by a word suffix.
- `fps:xtts` / `fps:qwen-0.6b` / `fps:qwen-1.7b` (`E2eFpsPart`) + `fps:compare` after the loop: idle window, then a
  fixed 4-sentence dialog (unique per run and engine, `E2eDialogSpeaker` = self-test speech path, waited until
  played, traces removed) with frames + GPU; telemetry `E2eTelemetry.Fps` (`E2eFpsTelemetry`), `E2eFrameStats`
  carries `MinFps` (1000 / max frame) and `OnePercentLowFps`. Idle <= 20 fps = throttled game (background window,
  inactive FPS limit) -> Skip, never Pass. Fails only on a freeze, missing frames/audio or fewer than 4
  `tts request start` lines; no fps threshold (the "feels choppy" verdict stays manual). `fps:compare` skips with
  fewer than 2 measured engines. The wrapper console takes the foreground on every engine start and the game drops to
  its background FPS limit (17 fps idle in run 20261207-095006); refocusing from the plugin did not work. The part
  therefore reads the game option `SystemConfigOption.FPSInActive` (`IGameConfig`) first and skips with that reason
  when it is on. ⚠ Switch "limit FPS in the background" off on the test PC for FPS runs.

**Scenarios** (`E2eCatalog.Scenarios`):
- `dialog-voice-dropdown` (after `reload-voices`): the Talk-toolbar dropdown's data decision is the pure helper
  `Helper/Functional/DialogVoiceDropdown` (`Key` = speaker, `VoicesRevision`, assigned voice; `Build` = selectable
  voices + the assigned one, selection by key), used by `DialogTalkController`. The throwaway self-test speaker has no game object (no gender/race, so no pack voice
  fits it): the scenario first gives it Male Hyur and a fitting random-pool voice. It then copies a fitting
  voice-pack WAV (`<seg0>_<seg1>_EkE2EDropdown<run>.wav`, `wav:` id first), reloads voices -> offered; deletes,
  reloads -> gone, selection unchanged; another voice via `SaveCharacter` (the character page's write path) -> key and selection follow.
  `CleanupStage` deletes a leftover copy and then reloads voices (its DB row goes too). The real Talk toolbar
  (rendering) stays with the tester checklist.
- `alltalk-switch` (before `alltalk-off`): no AllTalk can be installed any more, so `E2eAllTalkStub` writes
  `<root>\alltalk_tts\` with `EkE2E.marker`, `alltalk_environment\conda\condabin\conda.bat` (puts the wrapper's
  `.venv*\Scripts` python on PATH), an empty `env` and `script.py` (stdlib server on the AllTalk port, prints
  `Server Ready`, answers ONLY `GET /api/ready`: a 200 empty `/api/voices` would make `MapVoices` delete every voice
  row). Started through the real `IAlltalkInstanceService.StartInstance` + installer `start` mode; then
  `SwitchEngine(EchokrauTTS)` and judged BEFORE any EK start (an installer start sends `shutdown` to every running
  installer and the wrapper sweep kills owned pythons, so a later check could never fail): AllTalk not running, port
  closed, `E2eAllTalkProcessCounter` (one `WindowsProcessTable` snapshot: python by stub folder in its command line,
  `cmd.exe` by installer parent, installers by image under `EchokrautLocalInstaller`) = 0. Then EK started + ready.
  Skips: install root with a space or non-ASCII (unquoted `python -u` path, OEM code page), non-loopback AllTalk URL,
  no wrapper python, an `alltalk_tts` folder without the marker. Nested AllTalk options in mark
  `alltalk-switch-original` (`RestoreAllTalkOptions`, also from `CleanupStage`), `BackendSelection` via
  `touchedOptions`, created id `dir:alltalk-stub` (`CleanupStage` stops AllTalk, removes the stub only with the
  marker and the stale `Ready.txt`). VRAM is not judged (the stub uses no GPU).

**Engine uninstall** (plan 2026-12-07-engine-uninstall, `EngineStage.Uninstall.cs`, budget `E2eEngineUninstallPart.Timeout`
in `EngineStage.Timeout`):
- `engine-uninstall` (`E2eEngineUninstallPart`, judgements in `E2eEngineUninstallChecks`): after the switch back to the
  last passed engine, once per run (a stored result is never repeated after a reload, so a second engine is never removed).
  Id without the `engine:` prefix on purpose (`IsPassedEngine` would count it as an engine). Skips: switch back failed,
  no engine passed, not the E2E config on the run's install root with EchokrauTTS Local, wrapper without the `engines`
  feature (`Unsupported`) or `managed: false` (never Pass), no candidate. Candidate = an engine passed in this run whose
  `GET /engines` row is installed, not active, removable and has bytes; the smallest. Driven through the UI like a user:
  Engine tab `action:engine-storage-open`, the row control `engine:<id>` enabled, `action:engine-remove:<id>`, popup
  `EKEngineStorageConfirm` open, `action:engine-confirm`, then a deadline wait on `IEchokrauTtsEngineStorageService` (not
  busy, a new result or refusal). Pass: status `ok` (or `partial` with only `trash_pending`, noted), `freed_bytes > 0`,
  `engine-<id>.done` among `markers`, reloaded row not installed and without removable bytes, active row unchanged; then
  (judged first, the call overwrites `LastResult`) `UninstallAsync(<active>)` through the service must be refused with
  `active_engine`, and `/health` answers with the same `backend`. Detail: engine id + freed bytes.
- `engine-storage-window` (`E2eEngineUninstallPart.RunWindowAsync`, before `engine-uninstall`, plan
  2026-12-28-e2e-release-0-21-parts): waits until another passed engine's row reads enabled (a window that has not applied
  the list dims every row), then the active row is dimmed, the window shows `EngineUninstallText.Refusal("active_engine")`
  and `action:engine-remove:<active>` opens no popup. `Unsupported` wrapper: Pass when the window shows the "newer
  EchokrauTTS" hint. No other removable engine or `NotManaged`: Skip.
- `engine-reinstall` (`EngineStage.Uninstall.cs`, after `engine-uninstall`): switches to exactly the removed engine; the start
  installs it, generation and pipeline check must pass, the row must read installed and active; then back to the last passed
  engine (a failed switch back fails the stage). Skips: nothing removed, row still installed, low system drive.
- Marks: `engine-uninstalled` (saved before the confirm: a reload never removes a second engine, the reinstall still runs)
  and `engine-reinstall-started` (saved before the activation: a reload resumes it instead of judging the row again).
- `engine-storage-locked` (`E2eEngineLockedPart`, after `engine-reinstall` and its switch back, Windows only, plan
  2026-12-28-engine-storage-locked): removes the reinstalled engine again while its files are in use. (a) `E2eEngineLocks`
  holds every file below `models` open: `rename_failed`, close hint inside the visible area, no restart. (b) Files released, a
  copy of the system `version.dll` loaded from the engine's folder: only `trash_pending`, restart offered. (c) Restart with
  the DLL loaded: same `trash_bytes`, "still in use" text, no restart. (d) DLL released, restart: trash empty, row "not installed".
  `/health` keeps its backend. Locks are released in every end, on an unload through `E2eContext.Unloading`. Mark
  `engine-storage-locked-started` (saved before the first request): a reload skips the part. It drops the active-engine mark
  before the first restart, so a failure makes the stage switch to the active engine again.
  Window steps shared with `engine-uninstall`: `E2eEngineStorageUi`. Cost: two engine starts, no download; the
  victim stays removed.
- `remote:engine-storage-button` (`RemoteStage`, after a passed `remote:switch`): the Engine tab shows "Remote connection" and no
  "Engines and disk space..." text. Judged by the texts; the control only says enabled, not shown.
- Cost: `engine-reinstall` adds two engine starts and downloads the removed engine's models again in the same run (pocket:
  about 1.6 GB per run with the engine stage and two engines), also with `--keep-models`. Needs wrapper 0.0.4.0 or newer
  (older ones skip) and at least two engines (`--engines`), one of them small. No request field of its own.
- Stage `ui` sweeps `EKEngineStorage` too (`UiStage.SweptWindows`; only step `refresh`), so text fit and `loc` cover it.
