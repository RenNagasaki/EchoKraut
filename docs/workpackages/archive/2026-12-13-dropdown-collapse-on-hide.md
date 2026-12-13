# Central collapse of open dropdowns before hide and page switch, with E2E ui part

Implementation plan: [2026-12-13-dropdown-collapse-on-hide](../plans/2026-12-13-dropdown-collapse-on-hide.md)

## Goal

Closing or hiding an own native window, or leaving a page/tab/level, while one of its dropdowns is open must never leave
the dropdown's popup, its full-window collision node or its `AdditionalFocusableNodes` entry behind in the addon. That
leftover state is the suspected cause of the v0.20.0.0 crash (Config window closed with the Engine tab's engine dropdown
open: `SafeClose -> NativeAddon.Hide -> AtkInputManager.SetFocus -> HandleFocus -> AddonRequestUpdateById`, reference
machine 2026-12-11 15:17). Open dropdowns are collapsed through ONE registry for every dropdown Echokraut owns (own
windows and the Talk toolbar) at the collapse points (hide, close, finalize) and the switch points (page/tab/level
changes), instead of local `CollapseDropDown` calls, and an E2E `ui` part plus an architecture test keep it from coming
back. UI redesign wave 5 (Voices page) builds on this.

Terms used in both documents:
- **collapse points**: before an own addon hides (PreHide), before it finalizes (PreFinalize), in `SafeClose`.
- **switch points**: places that hide or dispose a container holding a registered dropdown while the addon stays open.
- **close paths**: `SafeClose path` (the plugin's own close: commands, close-all, probe `Close`), `game close callback`
  (the window X button and Escape: the game's window component fires the addon's close callback; with
  `RespectCloseAll = false` KamiToolKit passes it to the game, which runs the `Hide` vfunc).

## Starting point

- KamiToolKit `DropDownNode<T>.Uncollapse` reattaches `PopupContainerNode` and `DropDownFocusCollisionNode` (sized to
  `ParentAddon->RootSize`) to the addon's `RootNode` and writes the popup into BOTH free `AdditionalFocusableNodes` slots
  (`SetFocusable` has no break). Only `Collapse()` undoes this; it sets `IsCollapsed` BEFORE `ReattachNode` (which can
  throw, see `NativeConfigWindow.ProcessBackendSelection`) and returns early while `NodeFlags.Enabled` is not set.
  `Dispose` clears the slots only off the native destructor path. `IsDisposed`, `ChildNodes`, `CreatedNodes` and
  `ParentAddon` are not public, so dropdowns cannot be found by walking the managed tree and a registry cannot ask a node
  whether it is disposed: dropdowns are registered at creation and forgotten when their addon is set up again or
  finalizes. KamiToolKit is a submodule and is never edited.
- All own windows rebuild their nodes in `OnSetup` on every open, so nothing can be asserted on a reopened window's
  dropdowns: the evidence is read inside the close probe and on the still open window after a switch.
- `OwnedAddonFocusGuard` (a06a8e9) listens to PreOpen/PreHide/PreFinalize and cleans `FocusList`, `FocusNode`,
  `FocusedNode`, `IntersectingCollisionNode` for own addons; `SafeClose` calls `ClearFor` (framework thread, waits off
  thread) before `Close()`. It does not touch dropdowns. Not verified in the game whether it already prevents the crash.
- Dropdowns today (15 construction sites: the builder makes 4 per window): main window (Engine tab `backend`; EK local `engine`, `pocket-layers`,
  `pocket-steps`, `omnivoice-steps` from `NativeEchokrauTtsBuilder`; Settings `reset-target`; Settings > Storage and
  sharing `package-language`; Characters list `characters:show`, `characters:quests`; character page `page-voice`,
  `page-race`, `page-gender`), First-Time wizard (the builder dropdowns), Game Data Tools (`quest-type`), game-voice
  character detail (`context-language`), Talk toolbar (`talk-voice`, on the game's `Talk` addon, `DialogTalkController`).
  Local collapse calls: `NativeConfigWindow.Characters/.CharacterPage/.CharactersE2e`, `ProcessBackendSelection`,
  `DialogTalkController` (pick, outside click, disabled voice).
- E2E: `E2eSweepSteps.DropDown` gives `dropdown:<name>:open/close` steps for some dropdowns; pick-only dropdowns
  (`reset-target`, `package-language`) are controls only. Waves 1-4 shipped without a close-while-open part. No E2E stage
  opens a real `Talk` addon.
- Soft hide (`Hide2`: UI hidden for cutscenes/GPose) keeps the addon and its nodes alive; KamiToolKit passes it through
  without `OnHide`. Out of scope (nothing is freed while the addon lives; its next real hide or finalize collapses).
- Echotools (`../echotools`, branch `master`, pointer 9b3f553 here) holds shared UI code (`Echotools.UI.NodeState`) and
  its tests; its own KamiToolKit submodule is on the same commit (ed99707).

## Scope

- Echotools: `Echotools.UI.DropDownRegistry` (register per owner, collapse all open ones of an owner even when disabled,
  registered/open names, forget an owner) with tests and a README section; committed in `../echotools`, then the
  `Echotools` pointer here moves to that commit.
- Echokraut: one registry instance through DI; every dropdown of every window in `NativeWindowManager.OwnedWindows()`
  and the Talk toolbar dropdown registered at creation; each window calls `Forget(this)` first in `OnSetup`; disposal
  outside the addon lifecycle unregisters first. An architecture test fails for an unregistered construction site.
- Collapse points (central): `OwnedAddonFocusGuard` collapses on PreHide/PreFinalize of an own addon before its focus
  cleanup and inside `ClearFor` (so `SafeClose` and hot-reload dispose get it on the framework thread); PreFinalize
  forgets the owner. Talk toolbar: a small testable listener on `Talk` PreHide/PreFinalize, plus the toolbar's visibility
  transition and node disposal.
- Switch points: one `CollapseOpen(this)` call at each, only on the transition (never per frame); the local
  `CollapseDropDown` helpers go away.
- Probe kinds: `DropDowns` (per window: registered, open, visible-and-open, used `AdditionalFocusableNodes` slots, focus
  collision node still on the addon root), `Close` and `CloseCallback` returning that state read right after the close call.
- Per dropdown in the sweep: a self-navigating open step and its own declared switch actions (side-effect-free ones), or
  a declared skip with a reason.
- E2E `ui` part `dropdown-close` (after the seed parts): per dropdown, 3 rounds of switch check, SafeClose path,
  game close callback path, each followed by opening another own window; all failures collected; per-window minimum
  of checked dropdowns. Talk sub-check only while a `Talk` addon is open.
- Red-first run of the part on the build with registry + probe but WITHOUT the central collapse points and switch points
  (the shipped local collapse calls of the Characters tab stay, so its switch checks are expected green there; game
  crash accepted by the developer), then the green run with them.
- Changelog bullet (v0.20.0.1, EN/DE), tester checklist item, docs.

## Out of scope

- UI redesign wave 5 (Voices page) and wave 6.
- Audit F5 of wave 4 (cosmetic VCM wording leftovers).
- Any change inside `KamiToolKit/` or a KamiToolKit bump; any edit inside the `Echotools/` submodule folder (work happens
  in `../echotools`).
- Bumping Echotools in other plugins (echosync etc.); renaming Echotools' `master` branch.
- A per-frame visibility safety net (rejected by the developer); soft hide (`Hide2`).
- E2E coverage of switch points that change a setting (Engine tab Local/Remote/None, AllTalk/EchokrauTTS, developer mode
  flip, `ShowExtraOptionsInDialogue`): they get the switch point code and the audit, not an E2E switch action.
- A `/ektest` self-test step: the E2E part is the in-game check (no manual click lists on a live installation).

## Acceptance criteria

- [x] `../echotools` has a commit with `DropDownRegistry`, its tests and the README section; `node .claude/verify.js`
      there is green on that tree; the `Echotools` pointer in the plan branch names exactly that commit.
- [x] Architecture test `DropDownRegistrationTests` is green and counts every dropdown construction site under
      `Echokraut/Windows/**` (expected 15 today: the 11 dropdowns plus the builder ones counted per construction site) with a `Register` in the same method.
- [x] No `CollapseDropDown`/`CollapseCharacterDropDowns`/`CollapsePageDropDowns` remains; no collapse call sits on a
      hide, close, finalize or switch path outside the registry. Allowed direct collapses: E2E close steps, pick
      handlers (`ProcessBackendSelection`, `E2eSweepSteps.Pick`), the Talk toolbar's pick, outside-click and
      disabled-voice collapse.
- [x] Every window calls `Forget(this)` first in `OnSetup`; no registry call reaches a node of a finalized addon
      (`ClearFor`/collapse only for a live, open addon, on the framework thread).
- [x] Unit tests from the plan's "Tests to add" exist and are green.
- [x] `ui:dropdown-close` fails for a registered dropdown without an open step or skip, and for a window that checks
      fewer dropdowns than its minimum; it collects every failure instead of stopping at the first.
- [x] Red-first run on the build without collapse/switch points recorded in the plan (run id, per-sub-check result,
      crash yes/no). If nothing failed, the plan says the part is kept as the regression part.
- [x] Green in-game run: stage `ui` all parts passed incl. `ui:dropdown-close` (3 rounds per dropdown: switch,
      SafeClose path, game close callback, other window after each), no `dalamud_appcrash` file, `watch.sh` exit 0;
      stage `game-voice` passed. Run ids in the plan. The state assertions (not "no crash") are the evidence. Talk
      sub-check passed or reported "not checkable (no Talk addon)".
- [x] `v0.20.0.1_EN.txt`/`_DE.txt` carry the bug-fix bullet in sync; `Testing/checklist.json` has the new item with `"new": true`.
- [x] Docs listed in the plan updated; green `VERIFY_LEVEL=quick node .claude/verify.js` on the final plan-branch tree.

## Post-merge checks

- The Echotools commit is pushed by the developer and reachable at the submodule URL before the Echokraut push;
  otherwise a fresh `git submodule update` fails. Check with `git ls-remote` against the submodule URL.
- No-CI rule: one full `node .claude/verify.js` run on `main` at the end of the session's work.

## Open questions

None. Q1 decided 2026-12-13: a `Talk` hide or finalize that collapses an open toolbar voice dropdown while the line's
audio was paused for the dropdown stops that paused audio (the box is gone); the next click is not swallowed.
