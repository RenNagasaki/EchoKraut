# Uninstall one non-active EchokrauTTS engine from the plugin

Implementation plan: [2026-12-07-engine-uninstall](../plans/2026-12-07-engine-uninstall.md)

## Goal

A Local EchokrauTTS user can see which TTS engines are installed and how much disk space each one
would free, and remove one installed, non-active engine from inside the plugin, without a shell and
without restarting the wrapper. The plugin uses the wrapper API merged in echokrautts on 2026-12-07
(commit 6173895, plan `2026-12-07-engine-uninstall` there; wrapper release not tagged yet).

## Starting point

- Wrapper contract (source of truth, read it before changing anything here):
  `../echokrautts/docs/claude/http-api.md` > "Engine-Deinstallation" and
  `../echokrautts/docs/claude/engine-uninstall.md`.
  - Feature detection: `GET /health` -> `"features": ["engines"]`. Older wrappers lack the field;
    the Backend-tab button stays visible, the window shows a "needs a newer EchokrauTTS" hint and
    sends no request beyond `/health`.
  - `GET /engines` -> `{managed, active, trash_bytes, engines: [{id, name, group, installed, active,
    model_bytes, venv_bytes, removable, blocked_by, problem}]}`, cached 60 s server-side,
    invalidated by an uninstall. `blocked_by` lists paths (relative to their root) the wrapper's
    path guard refuses to delete, never engine ids. Per row the bytes answer "what removing THIS engine frees"; rows can
    count the same bytes twice (shared `models/qwen`, an orphaned group venv), so they are never summed.
  - `POST /engines/{id}/uninstall`, `Content-Type: application/json`, body `{"confirm":"<id>"}`,
    API key header when one is configured, loopback only, any `Origin` header refused.
  - Response `{engine, status: ok|partial, freed_bytes, disk: [{path, free_before, free_after}]
    (values may be null), removed: [{path, root, bytes}], left: [{path, root, reason, bytes[, error]}],
    markers}`. `freed_bytes` includes bytes still in the trash (`trash_pending`).
  - Refusals `{"detail": {"reason", "message"}}`: 401; 403 `not_local`, `cross_origin`,
    `confirm_mismatch`; 415 `json_required`; 404 `unknown_engine` (a 404 WITHOUT `detail.reason` =
    wrapper too old); 409 `not_managed`, `unsafe_models_dir`, `invalid_config`, `active_engine`, `busy`.
  - `left[].reason`: `rename_failed`, `trash_pending`, `foreign_trash`, `marker_failed`,
    `outside_models_dir`, `shared_root`, `contains_shared`, `trash_failed`.
  - The active engine can never be removed. Switching to a removed engine re-installs it on the next
    start (the wrapper does that; its markers are gone). The bootstrap purges the trash at start.
- Plugin side today: `EchokrauTtsBackend.GetHealthAsync`/`ParseHealth` parse `/health` into
  `EchokrauTtsHealthResponse` (no `features` field yet). `EchokrauTtsInstanceService` knows the
  launched local port (`_launchedPort`, `LocalShutdownUrl`) and probes the LOCAL `/health`, never
  `BaseUrl`. The Backend tab's EchokrauTTS Local section is built by `NativeEchokrauTtsBuilder`; the
  Backend tab has a documented KamiToolKit bug where one more control hid the last controls
  (`Echokraut/Windows/CLAUDE.md`, game-voice row). `NativeConfirmWindow` exists for confirm dialogs.
- The repo has no `docs/ROADMAP.md`; the plan is linked with `--roadmap none`.

## Scope

- Health feature flag: `features` on `EchokrauTtsHealthResponse`; the feature is offered only when
  the local wrapper reports `engines`.
- A service `IEchokrauTtsEngineStorageService` (interface + implementation, DI) that talks only to
  the local wrapper (`http://127.0.0.1:<launched port>`), never to `BaseUrl`: probe the feature,
  load `GET /engines`, run `POST /engines/{id}/uninstall` with the exact request shape, parse the
  result and every refusal; one uninstall at a time; exposes state for the UI and raises an event on
  change (no setter wiring).
- Pure helpers (`Helper/Functional/`): the per-row view (label, "frees X" = `model_bytes +
  venv_bytes` of that row only, button enabled only when `removable`, why not removable from
  `active`/`problem`/`managed`/`blocked_by`, the
  latter shown as the protected paths), byte formatting, the localized text for every refusal
  reason and every `left[].reason`, the result summary (`ok` vs `partial`, `freed_bytes`, disk free
  before/after when not null, `trash_pending` bytes called out as "freed after restart").
- A new native window `NativeEngineStorageWindow` ("Engines and disk space"), opened by ONE button in
  the EchokrauTTS Local section of the Backend tab (not in the first-time wizard). The button is shown only for
  Local mode with a local install; in the window: one row per engine (name, installed/active state,
  "frees X", Remove button), the trash line when `trash_bytes > 0`, a refresh button, a hint when the
  wrapper is not running, too old (no `engines` feature) or not managed (`managed: false`).
- Remove asks through `NativeConfirmWindow` (engine name, the bytes it frees, that switching back
  re-installs it). After the answer the list is reloaded (the wrapper invalidated its cache).
- Partial result or `trash_bytes > 0`: show the `left` entries with localized reasons and offer a
  "Restart EchokrauTTS" button (stop + start through `IEchokrauTtsInstanceService`, off the UI thread).
- All new user-facing strings localized for EN/DE/FR/JP (`Loc`).
- In-game E2E part on the separate E2E install root: list, uninstall one installed non-active engine
  the run installed, judge response, list and markers afterwards (decision 2026-12-07).
- Target: the plugin release after 0.20.0.0 (decision 2026-12-07). The plan is merged only after
  the 0.20.0.0 tag, together with that version's changelog entry; while it waits for the tag its
  claims are released (`plan-cli release`) so the 0.20.0.0 release work on `main` is not blocked.
- Release test plan items in `docs/pre-release-ingame-checklist.md` > Release-Testplan, tester
  checklist items in `Testing/checklist.json`, changelog EN/DE, version handling per the repo rules.

## Out of scope

- Any wrapper change (done in echokrautts), the installer (ELI) trigger, the wrapper 0.0.3.2 release
  follow-up, CI standardisation.
- Uninstall for Remote mode or a wrapper on another machine (the API is loopback only by design).
- Marking removed engines as "not installed" in the engine dropdown of the Backend tab or wizard.
- `engines.json` (needs no change) and `RemoteUrls.json`.
- Live tests against the user's running wrapper; live checks only on the separate E2E/test install,
  and only on the user's wrapper after asking.

## Acceptance criteria

- [x] `EchokrauTtsHealthResponse` carries `features`; with a `/health` body without `features` (older
      wrapper) the service reports the feature unavailable and sends no request to `/engines`
      (unit test with a fake handler counting requests).
- [x] `GET /engines` is parsed into the full row shape; the window's per-row "frees" value is
      `model_bytes + venv_bytes` of that row, and no code path sums bytes across rows (unit test with
      two Qwen rows sharing `models/qwen`: each row shows its own value, no total is shown).
- [x] The uninstall request goes to `http://127.0.0.1:<launched port>/engines/<id>/uninstall`, is a
      POST with `Content-Type: application/json`, body exactly `{"confirm":"<id>"}`, the API key header
      when configured and none otherwise, and no `Origin` header (unit test on the captured request).
- [x] Every refusal reason (401 and all `detail.reason` values listed in the work package) and every
      `left[].reason` maps to its own localized text; a 404 without `detail.reason` maps to "wrapper
      too old"; an unknown reason maps to a generic text that names the raw reason
      (unit tests; `LocAssert.Translated` for every key in EN/DE/FR/JP).
- [x] Requests use their own timeouts (`/health` 5 s, `GET /engines` 2 min, uninstall 10 min); a
      timeout maps to its own `timeout` text, not "unreachable" (unit test with `FakeTimeProvider`).
- [x] `status: partial` shows the `left` entries and offers "Restart EchokrauTTS"; `trash_bytes > 0` in the
      list offers it too; `null` disk values never crash or print "null" (unit tests on the view).
- [x] Remove is enabled only for rows with `removable: true`; the active engine row shows why it
      cannot be removed; a row with `blocked_by` shows the protected paths verbatim; a second uninstall while one runs is refused by the service (unit tests).
- [x] After an uninstall (ok, partial or refused) the list is reloaded from the wrapper (unit test:
      second `GET /engines` after the POST).
- [x] The Backend tab gains exactly one button in the EchokrauTTS Local section (which is only shown
      in Local mode); it is visible only with a local install (`LocalInstall`), opens
      `NativeEngineStorageWindow`, and Start, Stop and the new button are all visible in the game
      (E2E `ui` stage or the in-game run of verification step 2).
- [x] E2E part `engine-uninstall` (stage `engine`, after the switch back to the active engine) passes on the separate E2E root with a
      test-wrapper build that has the `engines` feature, and skips (never passes) on a wrapper without it.
- [x] A new release block for the version after 0.20.0.0 in `docs/pre-release-ingame-checklist.md`
      has the uninstall items incl. the mixed states (new plugin + old wrapper: window hint, only
      `/health`) and Linux/Wine, `Testing/checklist.json` has the tester items (`"new": true`),
      changelog EN/DE of that version has the entry. Written only once 0.20.0.0 is tagged; the plan
      is not merged before.
- [x] Docs updated: `docs/claude/services/engine-uninstall.md` (new), `Echokraut/Services/CLAUDE.md`
      and `Echokraut/Windows/CLAUDE.md` tables, the E2E part in `docs/claude/services/e2e-run-release-parts.md`.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green on the final plan tree.

## Post-merge checks

- After the wrapper release with the `engines` feature is tagged: the release test plan items for
  uninstall are run once in the game against a test install before the plugin release that ships
  this (until then every released wrapper only gets the "needs a newer EchokrauTTS" hint).

## Open questions

None. Decided 2026-12-07: own window (not inline in the Backend tab, not in the wizard), partial =
hint + restart button, E2E uninstall on the E2E root, `--roadmap none`, ships with the plugin
release after 0.20.0.0.
