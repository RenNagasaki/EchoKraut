# Engine uninstall (engines and disk space)

Plan `2026-12-07-engine-uninstall`. Does not load by itself; read it before working on the engine
storage service, its window or the E2E part.

Naming: code `EngineStorage*` (service, view, window), E2E part and this file `engine-uninstall`.
User-facing the server is "EchokrauTTS", in code and docs "local wrapper".

## Contract (wrapper side)
Source of truth, never copy it here: `../echokrautts/docs/claude/http-api.md` > "Engine-Deinstallation"
and `../echokrautts/docs/claude/engine-uninstall.md` (wrapper commit 6173895, 2026-12-07).
Endpoints: `GET /engines`, `POST /engines/{id}/uninstall` with `{"confirm":"<id>"}`.

## Plugin side
- `IEchokrauTtsEngineStorageService` / `EchokrauTtsEngineStorageService`: the only caller.
  - **Local only.** Every request goes to `IEchokrauTtsInstanceService.LocalApiBaseUrl`
    (`http://127.0.0.1:<launched port>/`), never to `BaseUrl`. The wrapper refuses non-loopback
    callers, any `Origin` header and a `Host` that is not localhost/127.0.0.1/[::1], so keep the
    literal `127.0.0.1` (no hostname) and send no `Origin`. Auth through `EchokrauTtsAuth.Apply`
    (shared with `EchokrauTtsBackend` and `E2eWrapperHttp`).
  - The plugin only talks to a wrapper it tracks (`InstanceRunning`), same rule as `StopInstance`:
    a wrapper started by hand shows "start EchokrauTTS" in the window.
  - **Feature gate:** `/health.features` must contain `engines`; otherwise state `Unsupported`, and no
    request beyond `/health`. The Backend-tab button stays visible; the window shows the hint
    with `EngineStorageMinWrapperVersion` (`0.0.4.0`, the first wrapper release with the feature).
  - States: `Idle`, `NotRunning`, `Loading`, `Unsupported`, `Loaded`, `NotManaged` (`managed: false`,
    e.g. Docker), `Failed`. `Changed` fires on the calling thread; listeners only mark dirty.
  - Own `HttpClient` without a global timeout; per request: `/health` 5 s, `GET /engines` 2 min (the
    wrapper walks every model and venv tree), uninstall 10 min (it purges the trash synchronously).
    A timeout is refusal `timeout`, never `unreachable`.
  - Refusals: `detail.reason` when present; else 401 `unauthorized`, 404 `wrapper_too_old`, otherwise
    `http_<status>`; a 2xx body that does not parse is `invalid_response`. An uninstall refusal stays
    visible across the automatic follow-up refresh until the next uninstall; a refresh refusal is
    cleared by the next refresh.
  - One uninstall at a time (`Busy` stays true through the follow-up refresh). After every uninstall
    (ok, partial, refused) the list is reloaded; the wrapper invalidated its 60 s cache.
- **Never sum bytes over rows.** Two Qwen rows can report the same `models/qwen`, an orphaned group
  venv appears in every row of its group. Each row says what removing THAT engine frees.
- **`blocked_by` = paths** (relative to `models` or the wrapper folder) the wrapper's path guard
  refuses to delete. Never engine ids; shown verbatim.
- `EngineStorageView` (pure): row state active / installed / leftovers (not installed, bytes > 0) /
  not installed; why-not order active -> problem -> not managed -> blocked paths.
  `EngineUninstallText`: one localized text per refusal and `left[].reason`, unknown reasons generic
  with the raw reason.
- **Partial and the trash: two kinds of lock on Windows** (measured 2026-12-28). The wrapper renames each target into
  the trash, then deletes it there.
  - An open file handle, even one that shares delete, blocks the rename of its folder: `rename_failed`, the trash stays
    empty, a restart frees nothing. The window says `CloseAndRemoveFormat` ("close the program, then remove it again"),
    once per result and only for a root other than `cache` (a row with only its cache left is not removable).
  - A loaded DLL allows the rename and blocks the delete: `trash_pending`. The delete stops at the DLL, so files after it
    stay too and `trash_bytes` is more than the DLL. `freed_bytes` includes these bytes; the bootstrap purges the trash at
    start.
  - A memory-mapped data file whose handle is closed blocks neither.
- **Restart rule** (`EngineStorageView.ShowRestart`): "Restart EchokrauTTS"
  (`IEchokrauTtsInstanceService.RestartInstanceAsync`: false while installing/starting/stopping,
  starts a stopped wrapper too) only with `trash_bytes > 0` or a `trash_pending` entry in the last result, never for the
  status `partial` alone. The service records
  `trash_bytes` on `OnInstanceReady`; when a restart left it unchanged the window says the files are
  in use by another program instead of offering the restart again.
- **Known race:** the window refuses its own restart while an uninstall runs, but an engine switch or
  option change in the Engine tab restarts the wrapper regardless. The wrapper's renames are atomic,
  markers may already be gone; switching to that engine re-installs it on the next start.

## UI
`NativeEngineStorageWindow` (`EKEngineStorage`, confirm popup `EKEngineStorageConfirm`), opened by
the "Engines and disk space..." button in the Engine tab's EchokrauTTS local block (`StartStopRow`,
shown with `LocalInstall`; not in the wizard). Details: `docs/claude/windows/echokrautts-builder.md`.

## Mixed states
- New plugin + released wrapper without `engines`: window hint, only `/health` is called.
- Old plugin + new wrapper: nothing changes (endpoints unused).
- Remote mode: no button (the section is Local only), the API is loopback-only anyway.

## E2E
Parts `engine-storage-window`, `engine-uninstall`, `engine-reinstall` and `engine-storage-locked` (files in use) in stage `engine`: `docs/claude/services/e2e-run-release-parts.md` > Engine uninstall.
