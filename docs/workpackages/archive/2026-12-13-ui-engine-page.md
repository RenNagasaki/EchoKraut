# UI redesign wave 6: Engine page aligned with the first-time wizard

Implementation plan: [2026-12-13-ui-engine-page](../plans/2026-12-13-ui-engine-page.md)

## Goal

Wave 6 of the UI redesign (`.claude/ui-redesign/echokraut-ui-structure-proposal.md` > "Engine", item 6 of
"Implementation waves"): the Engine tab of the main window follows the "Engine" screen of the Claude Design artifact
"Echokraut UI Redesign" and shares one layout with step 0/1 of the first-time wizard. A player sees the few settings
that matter (engine, mode, install folder, TTS model, install/update, start/stop, auto-start; or URL + Test) and finds
the rest under one collapsed "Advanced" fold, in the Engine tab and in the wizard alike.

## Starting point

- Main (1ad579a, waves 1-5 merged). Engine tab = `NativeConfigWindow` panel `DeveloperModeView.BackendTab` (4),
  built in `BuildBackendPanel` (`NativeConfigWindow.cs`): engine dropdown with every `TTSBackends` value, a
  Local/Remote/Audio-files-only button row where the selected mode is shown DIMMED (dimming disables, `NodeState`),
  four collapsible sections ("Local instance", "Remote connection" for AllTalk; "EchokrauTTS local instance",
  "EchokrauTTS remote connection"), the None-mode hint `NoneModeHint` (done in wave 2/3).
- `NativeEchokrauTtsBuilder.LocalInstanceNodes.AllNodes` is one flat list: install path, validation, auto-start,
  response cache, engine description/caption/dropdown, FP16/Qwen (CUDA only), Pocket and OmniVoice options, dev-only
  custom data rows + hint, install row (Install/Reinstall, Install Test (dev), Check for updates/Update), version line,
  Start/Stop row (+ "Engines and disk space..." in the Engine tab only).
- Wizard (`NativeFirstTimeWindow`): step 0 has AllTalk + EchokrauTTS engine buttons (selected one dimmed) and the
  Local/Remote/None choices; step 1 shows the same builders as the Engine tab (flat, no fold); footer links "Join
  discord server" + "Alltalk Github". Its remote test shows localized "Connection successful" / "Error: {0}"; the
  Engine tab shows unlocalized "Testing..." / "Result: <token>" / "Error: <message>".
- Developer decisions of 2026-12-13 (session file): developer engine extras stay on the Engine page (developer mode
  only); wizard: AllTalk only when current, shared Advanced fold, AllTalk GitHub link removed, localized test result;
  the selected mode/engine button is highlighted like the design (no longer dimmed), a click on it does nothing;
  the wizard's audio-files-only step keeps its folder and Google Drive fields. After the plan review (same day):
  with only EchokrauTTS offered the wizard hides its engine label/row and the Engine page shows a plain
  "Engine: EchokrauTTS" line instead of the selector; switching away from AllTalk asks for confirmation first;
  developer custom-data rows live inside the Advanced fold; the local header shows the engine state (design).
- Terms used below: **engine selector** = AllTalk/EchokrauTTS (`DropDownNames.Backend`, wizard engine buttons);
  **TTS model dropdown** = the EchokrauTTS sub-engine (XTTS, Qwen, Pocket, OmniVoice; `DropDownNames.Engine`).

## Scope

1. **Engine selector** (`Helper/Functional/EngineChoiceView`, pure): AllTalk is offered only while it is the current
   engine (`BackendSelection == Alltalk`, legacy).
   - Engine page: while AllTalk is current, the selector dropdown lists [AllTalk, EchokrauTTS]; otherwise a plain
     line "Engine: EchokrauTTS" (`Loc` caption + product name) replaces it (no dropdown, sweep `SkipDropDown(Backend,
     reason)`). Options are rebuilt only while the dropdown is collapsed (pending flag, like the builder's
     `RefreshEngineOptions`). `ProcessBackendSelection` ignores a not-offered or unchanged pick and puts the label back.
   - Wizard step 0: with AllTalk current, both engine buttons; otherwise the engine label, row and separator are hidden.
   - Switching from AllTalk to EchokrauTTS (wizard button or Engine page pick) first opens a confirm popup
     (`NativeConfirmWindow`, one per window, yielded by `NativeWindowManager.OwnedWindows()`): the switch is final in
     the UI. Cancel keeps AllTalk.
   - `FirstTimeWizardController.ChooseEngine` refuses a not-offered engine; a separate `RestoreEngine(engine)` puts a
     saved engine back without the rule (E2E restore paths only).
2. **Selected choice highlighted**: Engine page mode buttons and wizard engine buttons show the selected one
   highlighted (gold text, full alpha; no background tint: the KTK button timeline rewrites AddColor on every state), the others normal; a click on the selected one is a no-op. Disabled wins
   over highlight: during a batch or install all are dimmed and none is gold. The look is written only on a change.
3. **Flat sections with headers** on the Engine page: the four collapsible section toggles go away. The shown block
   gets a plain header ("Local instance" / "Remote connection", same keys for both engines); the local header carries
   the engine state on the right (text + color of the `EngineStatus` Home uses, written only on a change).
4. **Builder order and Advanced fold** (`NativeEchokrauTtsBuilder`, used by both windows): install path, validation,
   TTS model description/caption/dropdown, install row, version line, Start/Stop row, auto-start, custom-data hint, then
   an "Advanced" toggle (`[+]`/`[-]`, collapsed whenever the window is set up, also after close + reopen) holding
   response cache, FP16/Qwen, Pocket and OmniVoice options and the developer-mode custom data rows (custom model URL,
   custom voices URL, "Install only custom data"). Install Test stays in the install row (developer mode). Closing
   the fold collapses the owner's open dropdowns on that transition. The Engine page re-flows on `LayoutKey` (which
   includes the fold state); the wizard re-flows through its `ListLayoutSignature`.
5. **Remote test** (`Helper/Functional/RemoteTestText`, pure, localized): one rule decides success (`Ready` token) and
   the text ("Testing...", "Connection successful", "Error: {0}"); used by the wizard controller and the Engine page
   for both engines. The Engine page writes the label on the framework thread through a pending field drained in
   `OnUpdate` (no `IFramework`), drops a result that arrives after `OnSetup`, and remaps voices only on success.
6. **AllTalk legacy sections** (Engine page, only while AllTalk is current): same flat header treatment; no new
   controls.
7. **Wizard footer**: "Alltalk Github" button, its `Loc` entry and `Constants.ALLTALKGITHUBURL` removed.
8. **E2E**: sweep steps and `DropDownCase`s of the Engine page and the wizard rewritten (section toggles gone; set-style
   steps `section:ek-advanced:open` / `section:ek-advanced:close`; switch `ek-advanced-collapse` replaces
   `ek-local-collapse`; fold dropdowns keep a `DropDownCase` whose navigate opens the fold). Every `ui`/`engine`/
   `wrapper-mixed` caller of the removed section toggle follows the fold. `:backend-reopen` now expects the fold
   collapsed after close + reopen. New checks: engine selector per `EngineChoiceView`, the AllTalk confirm, a click on
   the selected mode button dispatches nothing.
9. **Design**: the "Engine" screen of the Claude Design artifact updated to the shipped layout.
10. All new strings DE/FR/JP; changelog entry EN/DE; tester checklist, pre-release checklist, GUIDE and the windows
    docs updated, including the radio-selector rule in `Echokraut/Windows/CLAUDE.md`.

## Out of scope

- Moving the developer engine extras to the Developer tab (developer decided they stay).
- New AllTalk features or AllTalk install paths; the AllTalk builder only loses its collapsible wrapper.
- The wizard's audio-files-only fields (kept), the wizard step 2 summary, the install progress bar.
- Renaming the code's `Backend*` identifiers.
- Splitting over-budget docs sub-files beyond what this plan touches (e2e-run-ui.md stays as it is), cosmetic VCM
  wording leftovers, the open plans npc-identity-suggestions and dialog-lag-bubble-thread.

## Acceptance criteria

- [x] `EngineChoiceView`: `Offered(EchokrauTTS) == [EchokrauTTS]`, `Offered(Alltalk) == [Alltalk, EchokrauTTS]`,
  `NeedsConfirm(from: Alltalk, to: EchokrauTTS) == true`, false for every other pair; unit-tested.
- [x] Engine page: selector dropdown only while AllTalk is current, else the "Engine: EchokrauTTS" line;
  `ProcessBackendSelection` ignores a not-offered pick (the engine stays); wizard step 0 hides label/row/separator
  without AllTalk. `ChooseEngine(Alltalk)` on an EchokrauTTS config refused; `RestoreEngine(Alltalk)` works
  (controller tests; existing tests reworked to set AllTalk directly).
- [x] Switching from AllTalk asks first in both windows; Cancel keeps AllTalk, Confirm switches (re-checked at run
  time); the confirm popups are in `OwnedWindows()`; the in-game wizard part covers both answers (AllTalk set
  briefly through `RestoreEngine`, restored afterwards).
- [x] Selected mode/engine button highlighted and enabled, click on it dispatches nothing (E2E: no
  `instance type:` log line from `SwitchInstanceTypeAsync` after the click); all dimmed and none gold during a batch or
  install; the pure look rule (`ChoiceLook`) unit-tested with concrete colours.
- [x] Engine page has no collapsible section toggles; the shown block has its header, the local header shows the
  engine state.
- [x] Builder: node order as in Scope 4; fold collapsed after every window setup; fold nodes hidden while collapsed in
  both windows; developer custom-data rows only in developer mode AND fold open; custom-data hint visible outside the
  fold; `AddSweepCases` declares a `DropDownCase` for fold dropdowns while the fold is collapsed; `LayoutKey` differs
  for open/closed (unit tests).
- [x] `RemoteTestText` decides and words the result for wizard and Engine page (unit tests incl. DE through
  `Loc.Override` in `[Collection(LocOverrideCollection.Name)]`); the Engine page label is written on the framework
  thread.
- [x] "Alltalk Github" button, its `Loc` key and `Constants.ALLTALKGITHUBURL` removed; no `section:ek-local`,
  `EkLocalToggle`, `EkLocalCollapse`, `ek-local-collapse`, "EchokrauTTS local instance", "EchokrauTTS remote
  connection" left in `Echokraut/`, `Echokraut.Tests/`, `docs/claude/` (checked after the docs step; archives excluded).
- [x] All new strings in DE/FR/JP; `VERIFY_LEVEL=quick node .claude/verify.js` green for the merged tree.
- [x] In-game E2E run (stages `first-time`, `ui`, `engine`, `wrapper-mixed`) on the reference machine green with this
  build (`ui:sweep`, `ui:dropdown-close`, `ui:backend-reopen`, `ui:engine-dropdown`, `ui:wizard`, `ui:dev-off`, panel
  end check, language rounds); run id noted in the plan (runs 20261214-104516 40/0/1, 20261214-110423 13/0/0).
- [x] Claude Design "Engine" screen matches the shipped layout; `design-cli synced` run.
- [x] Changelog EN/DE entry, `Testing/checklist.json` (changed items `"new": true`), the release block of
  `docs/pre-release-ingame-checklist.md`, GUIDE and the docs of the plan's doc section updated.

## Post-merge checks

- Main checkout clean, `plan/ui-engine-page` worktree and branch gone (`git worktree list`, `git branch`).
- Echotools 8dbd19a still has to be pushed before any Echokraut push: report `git -C ../echotools status -sb` and
  `git -C ../echotools ls-remote origin master`.

## Open questions

None.
