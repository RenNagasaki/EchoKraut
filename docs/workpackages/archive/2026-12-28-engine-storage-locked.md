# Engine storage window: a file in use gets a hint instead of a restart, E2E part engine-storage-locked

Implementation plan: [2026-12-28-engine-storage-locked](../plans/2026-12-28-engine-storage-locked.md)

## Goal

Removing an engine while one of its files is in use must end with advice that works, and an E2E part proves both kinds
of lock on Windows. This closes item U1 of the 0.21.0.0 release test plan.

## Starting point

- The wrapper moves each target into its trash with one rename and then empties the trash (`uninstall.py`).
- Measured on Windows 2026-12-28 in a temp folder: a directory with an open file cannot be renamed, even when the handle
  shares delete -> `rename_failed`, the trash stays empty. A loaded DLL allows the rename and blocks the delete ->
  `trash_pending`. A memory-mapped data file blocks neither.
- `EngineStorageView.ShowRestart` offers "Restart EchokrauTTS" after every partial result. For `rename_failed` the restart
  frees nothing: the target never reached the trash. The markers are gone, so the row reads "Leftovers"
  and stays removable while model or venv bytes are left. With only the response cache left (`root: cache`) it is not removable.
- `EngineStorageViewTests.ShowRestart_AfterAPartialResult` pins the old rule; the developer changed it (2026-12-28).
- The test plan and the tester checklist describe only the trash case.

## Scope

- Restart offered only while something can be in the trash: `trash_bytes > 0` or a `trash_pending` entry in the last result;
  the rule after a restart (unchanged trash = "still in use", no second offer) stays.
- A result with `rename_failed` for models or venv (`root` is not `cache`) gets one localized line (EN/DE/FR/JA) above the
  `left` lines: close the program, then remove the engine again. Cache only: no such line, the row cannot be removed again.
- E2E part `engine-storage-locked` in stage `engine`, Windows only, E2E install root only.
- The v0.21.0.0 changelog sentence (EN/DE) that promises the restart for every file in use, test plan U1, tester checklist item `be-engine-storage-partial`, reference docs.

## Out of scope

- Wrapper changes, a retry inside the wrapper, naming the program that holds the file.
- Advice for `foreign_trash`, `trash_failed`, `marker_failed` and protected paths: their lines name the reason, and the
  restart is no longer offered for them either.
- The batch progress bar (own small change), U3, U6, U7.

## Acceptance criteria

- [x] A partial result with only `rename_failed` and an empty trash: no restart offered, the result shows the
  "close the program, then remove it again" line in all four languages; not for a cache-only entry (unit tests, red before the fix).
- [x] A result with `trash_pending`, or trash bytes: restart offered as before; an unchanged trash after a restart still shows
  the "still in use" text and no restart (unit tests).
- [x] E2E part `engine-storage-locked` itself reads pass (not skipped) on the gaming PC with wrapper 0.0.4.1: open handle, then DLL, restart, release,
  restart, trash empty; run id in the test plan, the run has no failed part.
- [x] Any end of the part (fail, timeout, unload) releases the handles and the DLL (unit tests).
- [x] The changelog (EN/DE) names both cases without promising a restart for an open file.
- [x] Test plan U1 names both cases and is ticked; `be-engine-storage-partial` describes both.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green.

## Post-merge checks

- None beyond the verify step `plan-cli` names.

## Open questions

None. Decided by the developer 2026-12-28: hint instead of the restart for a file in use.
