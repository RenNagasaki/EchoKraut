# macOS: disable local hosting until the wrapper supports it; GPU check that works inside Wine

Implementation plan: [2026-12-15-macos-disable-local-hosting](../plans/2026-12-15-macos-disable-local-hosting.md)

## Goal

Echokraut runs on macOS through XIV on Mac (Wine), but the EchokrauTTS wrapper and AllTalk cannot run there yet.
Until the wrapper gains macOS support, local hosting must be unavailable on macOS, clearly explained in the UI,
and never started by any path. Remote and Audio Files Only keep working. Separately, the GPU (CUDA/ROCm) check
must stop starting the host binary `which` from inside Wine: it throws on macOS (ERR in every plugin start) and
can never succeed on Linux, so Linux users with a GPU never see the GPU-only engine options.

## Starting point

- `AlltalkInstanceService.IsCudaInstalledCheck` runs `Process.Start("which", "nvcc")` whenever
  `Dalamud.Utility.Util.GetHostPlatform() != Windows`. Inside Wine `Process.Start` resolves only Windows
  executables, so it throws Win32Exception (2) "File not found" (log from XIV on Mac, 2026-12-15) and returns false.
  Wine starts host binaries only via `start.exe /unix` without a handle or output (`EchokrautLocalInstaller/WineLaunch.cs`).
- `IsCudaInstalled` feeds `NativeEchokrauTtsBuilder` (`CudaAvailable`: fp16 / Qwen GPU options) from
  `NativeConfigWindow` and `NativeFirstTimeWindow`.
- There is no platform gate for local hosting. Local starts come from: `Plugin` auto-start
  (`StartActiveEngineInstance`), `EchokrauTtsInstanceService.Launch` (Install, Start, Update, TestInstall, Restart),
  `InstallCustomData`, `AlltalkInstanceService.StartInstance`, `FirstTimeWizardController` (AllTalk start), the
  Start buttons (`EngineStartStop`, guards in `EngineStatusView`).
- Mode switches go through `IBackendService.SwitchInstanceTypeAsync` (Engine tab, E2E) and
  `IFirstTimeWizardController.ChooseMode` (wizard). A dimmed KamiToolKit node still delivers its click, so a greyed
  button alone is no gate.
- Host detection under XIV on Mac is evidenced: the Dalamud injector log of 2026-12-15 says "Heuristically
  determined host system platform as OSX", and `GetHostPlatform()` returns that start-info platform.
- Existing gate to mirror: `ConfiguredEngineBlockedByLanguage` (service refuses, `EngineStatusInput.LanguageBlocked`
  disables Start, builder dims Install).

## Scope

- One pure helper `Helper/Functional/HostPlatformRules` (host platform and a path-exists probe injected):
  `LocalHostingSupported(host)` (false only for macOS), `GpuAvailable(host, exists)` (Windows true as today, macOS
  false without any probe, Linux true when one of the Wine Z: paths exists: `Z:\proc\driver\nvidia\version`,
  `Z:\dev\nvidia0`, `Z:\sys\class\kfd`, `Z:\dev\kfd`; other hosts false), the localized hint/status keys.
- `IHostPlatformService` / `HostPlatformService` (DI, values computed once at construction from
  `GetHostPlatform()` and `File.Exists || Directory.Exists`), registered in `ServiceBuilder`. It replaces
  `IAlltalkInstanceService.IsCudaInstalled` / `IsCudaInstalledCheck` (removed; no process start anywhere).
- Service gates on macOS: `EchokrauTtsInstanceService.Launch` (every mode) and `InstallCustomData` refuse with a
  Warning log and set `CurrentInstallStatus` / `LaunchFailure` to the localized "not available on macOS" text;
  `AlltalkInstanceService.StartInstance` refuses with a Warning log (its `IsWindows` now comes from
  `IHostPlatformService`, so the class is constructible in tests); `RestartInstanceAsync` returns false on macOS; `BackendService.SwitchInstanceTypeAsync(Local)`
  and `FirstTimeWizardController.ChooseMode(Local)` refuse (config unchanged; Info log in the backend, the wizard
  controller has no logger and refuses silently behind its dimmed button). Leaving Local stays allowed.
- Existing configs on Local stay Local (no migration); `TtsVoiceSyncService.SwitchEngine` may make a stored Local of
  the other engine active, which is fine because every start path is gated. They never start; the engine status says local hosting is
  not available on macOS.
- `EngineStatusView`: new input `LocalHostingUnsupported`; Local mode then shows the localized state text, colour
  Offline, `StartEnabled = false`; the Start guard is false in every mode with the flag (the host cannot run a local engine),
  the texts change only in Local mode. Fed by `EngineStartStop` (both engines) for Home, Engine tab and wizard.
- UI on macOS: the "Local TTS" mode button greyed out (`ApplyChoiceState` enabled = false; disabled wins over
  selected per `ChoiceLook`, also for a stored Local mode) in the Engine tab (`ApplyChoiceState`) and the wizard step 0 (its mode buttons use `Dim`), with the hint: in the Engine
  tab a word-wrapped label below the mode buttons, in the wizard in place of the Local description line (only on macOS). EchokrauTTS builder: Install, Update, Test install, Install
  custom data dimmed. AllTalk builder: Start dimmed via the status guard.
- `HostPlatformService` logs host, local support and GPU result once at Info level.
- `IHostPlatformService` is a required constructor parameter of every gated service (no null default that would
  silently mean "supported").
- `CMDHelper.OpenUrl` (Discord buttons on Home and in the wizard): inside Wine `RuntimeInformation` reports Windows,
  so on a macOS/Linux host no branch matched and nothing opened. It always opens through the Windows shell
  (`ProcessStartInfo(url) { UseShellExecute = true }`; Wine hands it to winebrowser, which uses the host browser),
  start info built by a pure, tested method.
- Loc entries DE/FR/JP for every new string; changelog EN/DE; `Testing/checklist.json` item; design artifact screens Engine tab + wizard step 0.

## Out of scope

- macOS support in the EchokrauTTS wrapper or the EchokrauTTS local installer (later, other repo).
- Migrating stored Local configs to Remote/None (user decision 2026-12-15: stays Local).
- Changing `EchokrauTtsInstanceService.IsWindows` or the installer's Linux launch path.
- E2E stages: they run on the Windows reference machine; no macOS E2E.
- The root `CLAUDE.md` size split (already over budget; not touched by this plan).

## Acceptance criteria

- [x] No code path starts `which` or any other process for the GPU check (grep `"which"` in `Echokraut/` finds nothing).
- [x] `HostPlatformRulesTests` pin: Windows -> GPU true and local supported; macOS -> GPU false with the probe never
      called, local not supported; Linux -> GPU true for each of the four paths alone, false for none; Linux and
      Windows -> local supported.
- [x] macOS: `EchokrauTtsInstanceService` launch in every `WrapperLaunchMode` and `InstallCustomData` start no
      process (test with the injected `startProcess` never called) and set `LaunchFailure` to the macOS text.
- [x] macOS: `AlltalkInstanceService.StartInstance` starts nothing (test).
- [x] macOS: `SwitchInstanceTypeAsync(Local)` and `ChooseMode(Local)` leave the stored mode unchanged; switching away
      from Local still works (tests with concrete stored values).
- [x] `EngineStatusView` with `LocalHostingUnsupported` in Local mode: macOS state text, Offline colour,
      `StartEnabled` false; unchanged output when the flag is false (tests).
- [x] macOS: `RestartInstanceAsync` returns false and starts nothing (test).
- [x] Engine tab and wizard: Local button enabled state and hint visibility come from pure rules in
      `HostPlatformRules` (tested); the windows only apply them (audit).
- [x] New strings translated DE/FR/JP, pinned by a `LocAssert.Translated` test for both keys.
- [x] Changelog `v{version}_EN/DE.txt` updated in sync, version bumped per the CLAUDE.md rule; `Testing/checklist.json`
      updated (version, new item marked `"new": true`).
- [x] Docs updated: `docs/claude/windows/engine-page-and-wizard.md`, `docs/claude/services/engine-instances.md`,
      `docs/claude/dataclasses/tts-engine-config.md` (CUDA line), `docs/claude/windows/echokrautts-builder.md` (GPU line),
      `Echokraut/Services/CLAUDE.md` (new service row).
- [x] Design artifact: the Engine screen shows the macOS hint state (the design has no wizard screen; the Engine
      screen note covers the wizard line too); `design-cli synced` run.
- [x] `CMDHelper` builds the same shell-execute start info for every host platform (test pins file name = url,
      `UseShellExecute` true); no `RuntimeInformation` branch left.
- [x] Green `VERIFY_LEVEL=quick node .claude/verify.js` for exactly the merge tree.

## Post-merge checks

- XIV on Mac with a dev build: the Info line shows host OSX, no `IsCudaInstalledCheck` ERR in the log, Local TTS greyed with the hint, the stored
  Local mode shows "not available on macOS" on Home, Remote works.
- XIV on Mac: the Discord button on Home opens the browser.
- Linux/Wine with an NVIDIA or ROCm GPU: GPU options visible. Not checkable here (no Linux GPU machine); report as such.

## Open questions

None. Decided 2026-12-15 by the developer: greyed button + hint (not hidden); stored Local stays Local and never
starts; Linux GPU check included in this plan. Later the same day: ROCm detection stays in (kfd paths),
and the `CMDHelper.OpenUrl` fix belongs to this plan.
