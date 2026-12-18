# E2E run: host platform (plan 2026-12-15-e2e-host-platform-mac)

Split out of `e2e-run.md` and `e2e-run-ui.md` (size budget). Gate under test: `IHostPlatformService` /
`HostPlatformRules` (`docs/claude/services/engine-instances.md`).

## Run on a host without local hosting (XIV on Mac)
- **Host source:** `E2eCatalog` resolves `IHostPlatformService` and hands it to `preconditions`, `first-time` and `ui`;
  `E2eRunService` takes it as a ctor param. "Without local hosting" = `LocalHostingSupported == false` (today macOS).
- **Skip rule:** `E2eStage.NeedsLocalHosting` (true for `checks:local` via the `ChecksStage` ctor flag, `engine`,
  `wrapper-mixed`, `wrapper-http`, `game-voice`, `game-voice-index`). `E2eRunService.MissingNeed(state, stage, host)` checks
  it BEFORE `UnmetNeed` (several stages override that), so the skip reads `local hosting not supported on OSX` and
  `RunAsync` never runs. `scenarios` then skips through `needs checks:local`; `bubble-wait` runs.
- **Request on such a host:** `installRoot` may be omitted (parse allows an empty root). `preconditions` stays one
  Pass/Fail: empty root = `root guard not needed on OSX (no local install)`; a root fails `installRoot must be empty on OSX`;
  `testWrapper` / `wrapperVersion` / `keepModels` fail `<field> needs local hosting (OSX)`; `engines` is not judged
  (`Parse` fills it). With local hosting an empty root fails as before (`E2eRootGuard`, drive E:). The "previous E2E
  config" message names `tools/e2e/mac/restore.sh` instead of `restore.ps1`.
- **`first-time` Remote branch** (`FirstTimeStage.RemoteAsync`): no `remoteUrl` = Fail before the wizard is touched; after
  `ChooseEngine(EchokrauTTS)` the control `button:first-time:mode-local` must be Enabled 0, the hint
  `HostPlatformRules.LocalUnsupportedHint` shown and `ChooseMode(Local)` must leave mode and step 0; then Remote, the URL
  typed into `wizard-remote-url` (the input's own handler writes `EchokrauTts.BaseUrl`; errors only through
  `E2eLogFormat.Scrub`), `E2eWizardConnection.TestAsync` (shared with `ui:wizard`), save location
  `<E2E folder>/saves-<id>` + the community-DB tick from the backup (same M3 rule as Local), voices > 0, Next, Finish.
  `VerifyRemote`: closed, `FirstTime` false, changelog seen, EchokrauTTS Remote, saves in the E2E folder; no root, no
  install. `cleanup` deletes `saves-<id>` when the request has no root (only a `saves-*` folder inside the E2E folder);
  the E2E config still points there until restore, so live play before the restore can re-create it.
- **Reload wait:** request `reloadWaitSeconds` (30-900, default 60; a `state.json` without it reads 60).
  `E2eSelfReload.RequestReloadAsync` waits `Request.ReloadWait()` on its injected `TimeProvider` and logs, after the kept
  `reload-requested`, `reload requested (<mark>): reload Echokraut now if Dalamud does not reload it by itself (waiting
  <n> s)` (the Mac watch answers `reload Echokraut now`, see Reloads below). `E2eContext.Unloading` (the run service's token) tells a
  reload from a stage timeout: on a timeout the wait reverts to the phase it found (marks gone, save on Dispose allowed)
  and rethrows; on unload nothing is reverted, so the suppressed save keeps protecting the files phase B swaps [H6].
  Stage timeouts: `E2eStage.TimeoutFor(request)` (run service), backup/restore/ui/game-voice and scenarios (narrator via
  `E2eScenario.TimeoutFor`) add `E2eSelfReload.StageTimeoutFor(request)`; `Timeout` keeps the 60 s value. Every
  "No reload within N s" prints the request value.
- **Reloads on XIV on Mac** (measured 2026-12-15): Dalamud's dev watcher there reacts only when the DLL is deleted
  and written as a new file from macOS. The plugin's own touch, an overwrite by a build and a rename back do not
  reload. So `watch.sh` answers every `reload Echokraut now` line by recreating the DLL of the enabled Echokraut dev
  load location in `dalamudConfig.json` (`e2e_mac.py follow --dll`, by hand `reload.sh` = `e2e_mac.py reload`); without one it falls back to a notification and a
  manual reload. Per default Mac run: backup 1, restore 1 (a full `ui` adds the changelog's 2), so keep `watch.sh`
  running for the whole run.
  Start it with `--since`: backup asks within ~0.1 s of the start, before the tail follows; a catch-up that ends on
  a prompt answers it, and the tail's repeat of the catch-up's last lines is skipped (one recreate per prompt).
  `tools/e2e/mac/reload.sh` does the same once (e.g. after copying a new build). A reload after "No reload within
  N s" changes nothing (the phase was reverted). Port 8765 must be free on the Mac host (Wine shares the loopback).
- **Mac runner:** `tools/e2e/mac/` (`start.sh`, `watch.sh`, `fetch-report.sh`, `restore.sh`, `restore.sh --live`, `reload.sh`), no
  ssh. The run-end warning names both live restores (`E2eHost.LiveRestoreHint`).
- **Mac checks only what is Mac-specific** (user rule 2026-12-15, plan `2026-12-15-e2e-mac-specific-only`): `start.sh`
  defaults to `preconditions,backup,reset,first-time,ui:host-platform,restore` (`e2e_mac.py` `DEFAULT_STAGES`). The other
  ui parts, `remote`, `checks:remote`, `engine` and `scenarios` run on the Windows gaming PC (`tools/e2e/start.sh`).
  `--stages` still takes any list; `ui:<part>` selects single ui parts (Part selection below).

## Part selection (`ui:<part>`, plan 2026-12-15-e2e-mac-specific-only)
- A stages entry `ui:<part>` puts `ui` in the run with only the named parts (`E2eRequest.SelectedParts`, read only for a
  stage with `E2eStage.PartsSelectable`, today `UiStage`; `checks:local`/`checks:remote` stay whole stages). Plain `ui` or no
  stage list = all parts; `ui` next to `ui:<part>` = all parts. Case-insensitive; parts run in `Parts()` order.
- Unselected parts are absent from the report. An unknown or empty part name fails the stage before any part runs:
  `unknown ui part(s): <names>; known: <all part ids>.`
- Limit: a selected part gets nothing earlier parts set up (the list seed for `sweep`/`characters`/`voice-page`/
  `dropdown-close`, the texts `loc` judges, `search` removing the seed). Select self-contained parts such as
  `host-platform`. A typo shows only when `ui` runs (after `first-time`); a plugin build older than this ignores
  `ui:<part>` (no `ui` stage at all).

## Part `ui:host-platform` (`UiStage.HostPlatform.cs`)
- **Controls:** `button:engine:mode-local` / `button:engine:mode-remote` (`NativeConfigWindow.EngineModeLocalControl` /
  `EngineModeRemoteControl`, `AddClickableButton`: Value 1 = enabled, the guarded click = `OnModeClick`), the wizard's
  `button:first-time:mode-local` and the type target `wizard-remote-url` (`NativeFirstTimeWindow`).
- **`ui:host-platform`** (right after `dev-off`; detail starts `Host <OSPlatform>, LocalHostingSupported <bool>`): a
  leftover mark `ui-host-platform-original` is put back first; Engine tab; mode-remote Enabled 0 = Fail "mode locked by a
  running batch" (only the batch lock dims Remote). With local hosting: Local enabled, hint not shown, nothing clicked or
  written. Without: Local Enabled 0, `HostPlatformRules.LocalUnsupportedHint` shown, the Local click refused and the mode
  unchanged; on an E2E config then a stored Local (mark first, `InstanceType` = Local + Save): Home shows
  `LocalUnsupportedStatus` inside its title line (`EchokrauTTS - Local - <status>`, compared with `Contains`), the start/stop control is dimmed and its click refused, `StartInstance` leaves
  `LaunchFailure` = the status, nothing answers on the engine port within 5 s (probe = `E2eSelfReload.PortOpenAsync`,
  deadline on the stage's `TimeProvider`); `finally` restores the mode and removes the mark; reopened Home no longer
  shows the status.
- **Per-part outcome of a full `ui` on XIV on Mac** (`--stages ...,ui,...`, not the default; EchokrauTTS Remote after `first-time`): skip `local hosting not supported on OSX`
  (checked first in the part) = `engine-dropdown`, `voice-pack`, `omnivoice-steps`, `omnivoice-old-installer`. Run =
  `dev-off`, `host-platform`, `commands`, `alias`, `backend-reopen` (no Local section rules outside Local), `engine-choice`,
  `wizard` (Remote branch, mode put back), `gv-detail-first-tab`, `sweep` (the engine wait only for Local), `clamp`, `loc`,
  `lang` (the engine dropdown only with a local install), `changelog` (two reloads, answered by the watch), `controls`, `lists`,
  `reopen-lists`, `characters`, `voice-page`, `search`, `panel-ends`, `audio-package`, `dropdown-close` (its minimum drops
  `engine` and the engine option dropdowns: they sit in the EchokrauTTS local section, which such a host never shows).
- **Hints** are judged by `E2eUiChecks.HintProblem`: a label wraps the hint over lines, so whitespace and line breaks
  are collapsed before the compare; a miss names the text starting with the hint's first two words, if any.
