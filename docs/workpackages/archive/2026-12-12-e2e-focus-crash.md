# Fix the stale-focus game crash when an own window opens right after another was destroyed, and kill the orphaned E2E wrapper after a game crash

Implementation plan: [2026-12-12-e2e-focus-crash](../plans/2026-12-12-e2e-focus-crash.md)

## Goal

Opening an own native window right after another own window was closed and finalized must never crash the game.
The E2E stage `game-voice` crashed three times (parts `npc-edit` and `after-reload`) inside `AtkUnitBase.Open ->
NativeAddon.Show -> AtkInputManager.SetFocus -> HandleFocus`, because the game's focus state still pointed at a destroyed
own addon. Second goal: after a game crash during an E2E run, the E2E wrapper tree under the E2E install root does not
keep running (it held the port and VRAM for over 50 minutes).

## Starting point

Read-only diagnosis 2026-12-12 (crash logs `dalamud_appcrash_20261211_235257`, `_20261212_011025`, `_20261212_015245`
on the reference Windows machine; runs 20261211-234026, 20261212-010553 on plan/ui-settings-merge, 20261212-014703 on main a599ac3):
- All three stacks: `NativeWindowManager.OnProbe` (probe Open) -> `NativeAddon.Open` -> `AtkUnitBase.Open` -> `NativeAddon.Show`
  -> `AtkInputManager.SetFocus` -> `HandleFocus` (-> `sub_14068E970` -> `AtkUnitManager.AddonRequestUpdateById` in two of them).
- In crashes 1 and 2 the dereferenced object only carries the base vtable `Component::GUI::AtkEventListener`, the state of a
  destructed addon; crash 2 reads null+0x1E4, crash 3 reads 0x5000000AC (freed memory). So a focus list
  (`AtkInputManager.FocusList` and/or `RaptureAtkUnitManager.FocusedUnitsList`/`FocusedAddon`) still references an own
  addon that was already closed and destroyed, and the next `SetFocus` walks it.
- In every case an own window had been closed and fully finalized just before (`E2eUiDriver.CloseAsync` waits until
  `!Alive`): Game Data Tools in `AssignWindowAsync`'s finally before `npc-edit` opens the VCM; all windows closed and the
  plugin reloaded before `after-reload` opens Config. E2E sends no mouse input in between (a user click normally replaces
  the focus). E2E typing (`E2eSweepSteps.Type`) never sets focus, so a text-input focus is ruled out.
- KamiToolKit pin `ed99707` already contains the old upstream focus fixes (`cf319b0`, `ec4704b`); upstream has nothing
  newer on NativeAddon close/focus.
- A plain "close, wait until destroyed, open another window at once, no input" does NOT crash: `ui:commands`
  (`UiStage.cs`, /ek close -> `!Alive` -> /ekconfig) and `ui:backend-reopen` do exactly that and pass, and `game-voice` itself
  passed in run 20261211-133936. Something specific to the crashing runs leaves the stale entry.
- Lead (from code, not measured): KamiToolKit's `AtkStageExtensions.ClearNodeFocus` (called by `NodeBase.Dispose`) clears
  only `AtkEventTarget`/`FocusParam` of a `FocusList` entry and leaves `AtkEventListener` pointing at the addon. Once that
  addon is destroyed, an entry with target null and a dangling listener stays; the game cannot match it by node any more.
  This fits crash 2 (null + 0x1E4).
- Not yet known: which list and which event leave the stale entry, which window/node made it, and whether users hit it
  (the `after-reload` path = plugin update/reload, then open a window, is plausible for real users).
- Wrapper orphan: the wrapper's parent watchdog (`echokrautts` `server.py` `_parent_watchdog`/`_pid_alive`) is correct.
  The game process hung inside the Dalamud crash dialog and only exited at 02:52:26 (crash handler log, exit 0xc0000005)
  when the dialog was closed, so its pid was really alive. The installer log shows the bootstrap exiting with code 1 at
  01:53:42 while the server chain (uv -> venv stub -> bootstrap with the kill-on-close job -> server stub -> server)
  kept running. `tools/e2e/orphans.ps1` already lists such leftovers (read-only), nothing kills them automatically.

## Scope

- Diagnosis in the game on the known-crashing sequence: dump the focus state at every lifecycle point of own windows and
  name the list, the event and the node that leave the stale entry; check the `ClearNodeFocus` lead.
- A pure helper that computes, from plain data, the focus cleanup for a closing own addon (entries by listener or target,
  stale remembered `FocusNode`s of live own addons, scalar focus slots), with unit tests.
- A focus guard that runs that cleanup for every own window at the points T1 names (decided after T1: PreOpen/PreHide
  of any addon sweeps stale `FocusNode`s, PreHide/PreFinalize of an own addon clears its entries), whatever closed it (X/Escape, toggle,
  `SafeClose`, `CloseAll`, developer-mode close, plugin dispose), identifying own addons by pointer at event time.
- An E2E regression part in stage `ui` with the sequence T1 finds, repeated.
- E2E tooling: the run tail notices a Dalamud crash file written since the run started, reports it as an `EKTEST` line and
  kills the process tree under the E2E install root.
- Docs (`docs/claude/windows/kamitoolkit.md`, `docs/claude/services/e2e-run.md`, `e2e-run-ui.md`,
  `echokrautts-install.md`) and a changelog bug-fix entry with the matching `Testing/checklist.json` item, unless T1 proves
  users cannot reach it.

## Out of scope

- UI redesign waves 3-6, the `ReSetVoiceRaces` log flood, the engine-uninstall skip with wrapper 0.0.3.2.
- Changes to the wrapper repo `echokrautts` (its watchdog is correct) and to the KamiToolKit / Echotools submodules.
- Restructuring the `game-voice` stage order (the crash is fixed at the window layer, not worked around in the stage).
- Processes outside the E2E install root (ComfyUI, the user's real EchokrauTTS install) are never touched.

## Acceptance criteria

- [x] Diagnosis result written into the plan (section "Diagnosis result"): list(s) holding the stale pointer, the event
      after which it is stale, the node/window that created the entry, verdict on the `ClearNodeFocus` lead, whether users
      can reach it, and the changelog decision that follows.
- [x] Red before the fix: the crash is reproduced on a build without the guard, either by `ui:reopen-after-close` or, if
      that sequence stays green, by the `game-voice` command below; the crash file is named in the plan.
- [x] `AddonFocusCleanupTests` check concrete results: entry whose listener is the closing addon cleared even when its
      target is null; entry whose target is a node of the closing addon cleared; entries of other addons kept; several
      entries of the same addon all cleared; a remembered `FocusNode` of a live own addon reset when it is not in that
      addon's live node tree and kept when it is; scalar slots reset only when they point into the closing addon; empty
      input and closing pointer 0 change nothing.
- [x] The guard identifies own addons by pointer at event time (testable seam with a unit test: own pointer -> cleanup,
      foreign -> only the FocusNode sweep, 0 -> none), sweeps the remembered `FocusNode` of every live own addon on
      PreOpen and PreHide of any addon, and also runs synchronously in `SafeClose` and in `NativeWindowManager.Dispose` before
      `CloseAll()`; it is disposed only after the dispose wait loop.
- [x] `ui:reopen-after-close` passes on the guarded build, or, when it stayed green without the guard, it is removed and
      the plan says so.
- [x] E2E `tools/e2e/start.sh --engines xtts --keep-models --stages preconditions,backup,reset,first-time,game-voice --restore`
      on the guarded build (DLL hash on the PC equals the local build) passes `game-voice` end to end including
      `assign-window`, `npc-edit` and `after-reload`, without a crash file; run twice.
- [x] `tools/e2e/crash-watch.test.ps1` passes on the Windows machine: a planted crash file yields exactly one line
      `EKTEST <id> crash <file name>: <first line>`, a `crash-cleanup` line, exit code 4, a dummy process tree under a temp install root is gone,
      a dummy process outside it still runs; a crash file older than the run start is ignored.
- [x] Temporary diagnosis logging is removed; the guard logs at Debug only when it cleared something.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green on the final plan tree; docs listed in the plan updated.

## Post-merge checks

- After the merge, one `game-voice` E2E run on `main` (same command as above) passes without a crash file.

## Open questions

None. Decided 2026-12-12: the crash watch never terminates the game (the developer restarts it from the crash dialog);
it only kills the process tree under the E2E install root and reports the crash.
