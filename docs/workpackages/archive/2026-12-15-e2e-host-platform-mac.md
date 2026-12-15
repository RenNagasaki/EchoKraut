# E2E: host-platform checks for the macOS local-hosting gate and an E2E starter for XIV on Mac

Implementation plan: [2026-12-15-e2e-host-platform-mac](../plans/2026-12-15-e2e-host-platform-mac.md)

## Goal

The checks of plan `2026-12-15-macos-disable-local-hosting` run as E2E parts on both hosts, never as a click list
on the live install:

- Engine tab: Local button and hint.
- First-time wizard: Local button and hint.
- Stored Local mode on Home; start refused.
- Remote works.

The E2E harness runs on XIV on Mac (Wine on macOS) as well as on the Windows gaming PC. Both hosts use an
isolated config (backup, reset, restore).

## Starting point

- The gate is merged (commit 9b4b3bf, v0.20.0.2).
  - The startup Info line `Host platform: OSX, local hosting supported: False, GPU available: False` was seen
    in the XIV on Mac dalamud.log after a manual reload (2026-12-15 11:12).
  - The old `IsCudaInstalledCheck` error is gone.
- No E2E part checks the gate. In practice the harness only runs on Windows:
  - `tools/e2e/*.sh` drive the PC over ssh and PowerShell.
  - `E2eRootGuard` requires `installRoot` on drive E:.
  - `first-time` always picks Local and installs EchokrauTTS. On a host without local hosting that is
    refused, so every stage that needs `first-time` is skipped.
- Config isolation depends on `E2eSelfReload`: it touches the own DLL and waits 60 s for Dalamud's dev-plugin
  auto-reload.
  - Stages and parts that reload: backup, restore, the ui changelog sweep (twice), the narrator scenario,
    game-voice.
  - The wait is a ctor value fixed at plugin load. Stage timeouts are parameterless and add it up
    (backup: 150 s).
  - A timeout that cancels the wait skips `Revert`.
- Spike on XIV on Mac (2026-12-15):
  - Dalamud did not reload the dev plugin after a touch from macOS (`touch -m`).
  - The touch from inside the Wine prefix was never measured: `wine cmd` from the macOS shell does not run
    there (rc 1). The plugin's own touch (backup, run 20261215-124057) did not reload either, nor an overwrite
    or a rename away and back.
  - Deleting the DLL and writing it as a new file from macOS reloads within ~20 s (measured 2026-12-15). The
    Mac watch does that on every reload prompt (`tools/e2e/mac/reload.sh` by hand); `/xlplugins` stays the
    fallback.
  - `pgrep -f 'ffxiv_dx11\.exe //'` matches only the game process. The plain `ffxiv_dx11.exe` also matches
    Dalamud's crash handler.

## Scope

- **Plugin side (E2E code plus E2E step registrations in two windows):**
  - The host (`IHostPlatformService`) is handed to the stages through `E2eCatalog`.
  - Local-only stages and parts skip on a host without local hosting.
  - New part `ui:host-platform`, which runs on every host.
  - A `first-time` branch for hosts without local hosting: Remote through the wizard's own URL input, no
    install, E2E-only save location.
  - Request rules on such hosts.
  - Request-driven reload wait and stage timeouts, through an injected `TimeProvider`. `Revert` on a timeout.
  - A reload-request EKTEST line (answered by the Mac watch, see the spike above).
  - Host-aware run-end and precondition messages.
- **Shell side:**
  - Mac runner under `tools/e2e/mac/`: start, watch, fetch-report, restore (live and offline).
  - One report summary script, shared with the PC runner.
  - Python unit tests for the testable cores.
- **Docs:** the E2E run, the stage `ui` and its part order, and the coverage table in `docs/plans/ingame-e2e.md`.

## Out of scope

- Making Dalamud's auto-reload work under Wine, or reloading through Dalamud internals (reflection).
- E2E on Linux/Wine. Linux GPU detection (Z: probes) stays unchecked without a Linux GPU machine.
- Checking that the Discord button really opens a browser: the start info is unit-tested, and opening an external
  app cannot be observed from the plugin.
- Engine-bound stages in Remote mode on the Mac (engine, wrapper-http, game-voice, scenarios).
- Running the Python tests in CI (`.gitlab-ci.yml` untouched; they run in the local `verify.js`).
- macOS support in the EchokrauTTS wrapper or installer; tagging or releasing 0.20.0.2.
- Any plugin behaviour change outside `SelfTest/E2e` and the E2E step registrations.

## Acceptance criteria

Unit-tested (green in `VERIFY_LEVEL=quick node .claude/verify.js` and the Python tests):

- [x] Reload wait and timeouts:
  - `reloadWaitSeconds` is parsed: absent -> 60; 30 and 900 accepted; 29, 901 and non-integers -> parse
    error naming the field.
  - `E2eStage.TimeoutFor(request)` of backup, restore, ui, game-voice and scenarios grows with it.
  - A reload wait that times out runs `Revert` (phase back, marks removed, save on Dispose allowed again),
    also when the stage timeout cancels it; an unload cancels without a revert (the save stays suppressed).
  - Every reload request logs one progress line containing `reload Echokraut now`.
- [x] Host rules on a host without local hosting:
  - an empty `installRoot` passes preconditions with a detail naming the host;
  - a non-empty one fails;
  - `testWrapper`, `wrapperVersion` and `keepModels` fail before anything is touched.
  - On a host with local hosting an empty `installRoot` fails as before.
- [x] Local-only stages skip, never fail, on a host without local hosting: `checks:local`, `engine`,
      `wrapper-mixed`, `wrapper-http`, `game-voice`, `game-voice-index`.
  - Their skip detail is `local hosting not supported on OSX`, and their `RunAsync` is never called.
  - On Windows they run.
- [x] `first-time` Remote branch (fakes):
  - Local control Enabled 0 and the hint shown; `ChooseMode(Local)` leaves mode and step 0.
  - The request URL is typed into the remote URL input, the shared connection test runs, voices > 0, Next,
    Finish.
  - Verify: `InstanceType == Remote`, the save location is under the E2E folder, no root, install or
    `PrepareRoot` call.
  - A missing `remoteUrl` fails before the wizard is touched.
  - The Windows tests are unchanged and green.
- [x] `ui:host-platform` (fakes):
  - Windows: Local Enabled 1, no hint, no config write.
  - No local hosting: Local Enabled 0, refused click, hint shown; a stored Local mode makes Home show the
    status; start/stop Enabled 0 and refused; `StartInstance` sets `LaunchFailure` to the status; no listener on
    the engine port.
  - Each check that goes wrong fails the part, and the mode is back to the captured original afterwards.
- [x] `tools/e2e/mac`:
  - Request building and the refusal rules: game process, open run (`Phase` not `finished`/`aborted`),
    pending `request.json`, missing `remoteUrl`, port 8765 taken.
  - EKTEST line matching and the `done` detection, including the catch-up scan.
  - `restore.py`:
    - Wine path mapping (`Z:`, `C:`, other drive refused);
    - backslash manifest paths;
    - hashes compared case-insensitively;
    - entries leaving `pluginConfigs` refused;
    - nothing changed on a bad hash;
    - `selftest/` kept, `state.json` deleted.

In game, on the plan branch build, before the merge (deploys follow the rule: never while an E2E run is active):

- [x] XIV on Mac: `tools/e2e/mac/start.sh` with the default Mac list passes `preconditions`, `backup`, `reset`,
      `first-time` (Remote branch), `ui` (`ui:host-platform` included), `remote` and `restore`. Manual reloads
      are given when prompted.
  - After the run the real config is back (`ActiveInstanceType` as before, `state.json` at `Phase` finished with
    `ConfigIsE2e` false: the live restore keeps it).
  - The run's dalamud.log shows the `Host platform: OSX, local hosting supported: False` line after each reload
    and no `IsCudaInstalledCheck` error.
  - Evidence (user decision 2026-12-15: per stage across runs on the plan build): `ui` incl. `ui:host-platform`
    and `first-time` in 20261215-134349, -141923, -163131; `remote:pipeline` + `checks:remote` in -164103 (played).
    Red runs had causes outside the gate: game sound off in the background (-141923), the remote `/samples`
    taking 13 s against the 5 s client timeout (-163131, -164103 `first-time`), and `remote:game-voice` failing to
    decode on the Mac in every run (own topic). Windows: 20261215-135337, 40/0/2.
- [x] Windows gaming PC: a run with the default stage list passes `first-time` (Local install path unchanged)
      and `ui:host-platform` (Local enabled, no hint).

## Post-merge checks

- Report the results of the merged gate plan's own post-merge checks from the two runs above.
- Report Linux GPU detection as not checkable.
- Report the Discord button as covered only by the unit test.

## Open questions

None.
