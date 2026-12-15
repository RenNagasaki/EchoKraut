# E2E: the XIV on Mac run checks only Mac-specific behaviour (ui part selection)

Implementation plan: [2026-12-15-e2e-mac-specific-only](../plans/2026-12-15-e2e-mac-specific-only.md)

## Goal

The E2E run on XIV on Mac checks only what is Mac-specific; everything else stays on the Windows gaming PC
(user rule 2026-12-15). Mac-specific: `preconditions` (host rules), `backup`/`reset`/`restore` (reload by recreating
the dev DLL under Wine), `first-time` (Remote branch on macOS) and the ui part `ui:host-platform`. Not on the Mac:
the other ui parts, `remote`, `checks:remote`, `engine`, `scenarios`.

## Starting point

- `E2eRequest.Stages` selects whole stages only; `UiStage.RunAsync` runs every part of `Parts()` (26, with
  two self-reloads for `ui:changelog`). A run cannot pick `ui:host-platform` alone.
- `tools/e2e/mac/e2e_mac.py` `DEFAULT_STAGES` = `preconditions,backup,reset,first-time,ui,remote,checks:remote,restore`;
  `start.sh` documents the same list; `test_e2e_mac.py` pins it.
- Stage ids already contain colons (`checks:local`, `checks:remote` are stages of their own, not parts of `checks`).

## Scope

- Request: a stages entry `ui:<part>` selects single parts of the ui stage (decision 2026-12-15). Plain `ui` (or no
  stage list) keeps all parts; when both `ui` and `ui:<part>` are listed, plain `ui` wins (all parts).
  The prefix is read only for stages that opt in (`E2eStage` flag, `UiStage` only), so `checks:remote` still
  selects the stage `checks:remote` and never the stage `checks`.
- `UiStage`: runs only the selected parts in their normal order; unselected parts are absent from the report
  (no skip line); an unknown part name fails the stage at once, before any part runs, naming the unknown and the
  known part ids (decision 2026-12-15).
- Mac runner: default stages `preconditions,backup,reset,first-time,ui:host-platform,restore`; `start.sh` usage
  text; `test_e2e_mac.py`.
- Docs: `docs/claude/services/e2e-run-host-platform.md` (Mac runner, request rules), `docs/claude/services/e2e-run-ui.md`
  (part selection), `docs/plans/ingame-e2e.md` R4 XIV on Mac row.

## Out of scope

- The Mac game-voice decode failure (`remote:game-voice`), the slow remote `/samples` endpoint.
- Part selection for other stages (`remote`, `engine`, `scenarios`, `game-voice`): only `ui` opts in.
- The Windows runner `tools/e2e/start.sh` (it passes `--stages` through unchanged, so `ui:<part>` works there too
  without a change).
- A changelog entry: E2E harness only (`(no changelog: E2E harness)`).

## Acceptance criteria

- [x] `E2eRequest`: `ui:host-platform` in the stages list makes the ui stage part of the run and selects exactly that part;
      `ui` alone, or no stage list, selects all parts; `ui` plus `ui:x` selects all parts; `checks:remote` does not
      include a stage `checks`; `UI:Host-Platform` selects `host-platform` (unit tests with concrete values in
      `E2eRequestTests`).
- [x] `UiStage` with `ui:host-platform` runs only that part: the state holds exactly the result `ui:host-platform`, no
      other `ui:*` result, no command was processed by another part; the same with `UI:Host-Platform`
      (tests in `UiStageTests.PartSelection.cs`).
- [x] `UiStage` with an unknown part (`ui:nope`) fails before any part runs; the detail names `nope` and lists the
      known part ids; no `ui:*` part result is written (test).
- [x] Two selected parts run in `Parts()` order regardless of the order in the request (test).
- [x] A ui stage restarted with a selection keeps the selected part it already reported and runs only the rest (test).
- [x] `e2e_mac.py build_request` default stages = `preconditions,backup,reset,first-time,ui:host-platform,restore`;
      `start.sh` usage text says the same; `python3 -m unittest discover -s tools/e2e/mac -p "test_*.py"` green.
- [x] Docs updated: `e2e-run-host-platform.md` (Mac runner default + what stays on Windows, `ui:<part>` selection
      rules and the missing-setup limit of single parts; `e2e-run-ui.md` points there), `ingame-e2e.md` R4 XIV on Mac row
      (new default list); the reload count and the per-part list in `e2e-run-host-platform.md` no longer describe the
      Mac default as a full `ui`.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green on the final tree.

## Post-merge checks

- A Mac run with the default stage list after a deploy to XIV on Mac (`tools/e2e/mac/start.sh`, then
  `tools/e2e/mac/watch.sh <id> <minutes> --since` with enough minutes to answer the `restore` reload; the watch must not
  end before `done`). Expected: `preconditions`, `backup`, `reset`, `first-time` pass, `ui:host-platform` pass, `ui` pass
  (1 part), `cleanup`, `restore` pass, and no other `ui:*` part, no `remote`, `checks:remote`, `engine` or `scenarios`
  line. If `first-time` fails on the slow remote `/samples` (out of scope, known 2026-12-15), `ui` reports
  `skip needs first-time`: the check is then reported as not checkable, not as failed. Only when no E2E run is active.

## Open questions

None. (Selection syntax and report behaviour decided by the developer on 2026-12-15.)
