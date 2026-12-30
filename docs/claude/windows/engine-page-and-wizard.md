# Windows - Engine page and first-time wizard

Does not load by itself: read it before working on the Engine tab of `NativeConfigWindow` (code names `Backend*`)
or on `NativeFirstTimeWindow`. The EchokrauTTS local block itself (node order, Advanced fold, sweep cases):
`echokrautts-builder.md`. E2E judgements: `docs/claude/services/e2e-run-ui.md`.

## Shared rules
- **`Helper/Functional/EngineChoiceView`** (pure): `Offered(current)` = AllTalk only while it is the current engine
  (legacy, no new AllTalk installs), EchokrauTTS always; `IsOffered(engine, current)`; `SelectorShown(current)` = more
  than one engine offered (otherwise a plain engine line replaces the selector); `NeedsConfirm(from, to)` = AllTalk ->
  EchokrauTTS only (final: AllTalk is not offered afterwards); `ClickApplies(selected)` = `!selected`; `Label(engine)`
  = "AllTalk" / "EchokrauTTS" (product names, not localized).
- **Choice look**: `EngineChoiceView.ChoiceLook(selected, enabled)` -> `ChoiceButtonLook(TextColor?, Enabled)`.
  Selected + enabled = gold text `SelectedTextRgba` (#d4b06a), not selected = null (themed colour), disabled wins
  (never gold). No background tint: KamiToolKit's button hover/press timeline rewrites the background AddColor on the
  next state change (developer decision). `NativeNodeFactory.ApplyChoiceState(button, selected, enabled)` applies it
  every frame from `OnUpdate`: the text colour is written only when the look changed, null restores the button's own
  colour (remembered on the first call), enabled goes through `Dim` (`NodeState`). Used by the Engine tab mode buttons
  and the wizard engine buttons. The selected choice stays enabled; its handler returns early through `ClickApplies`.
- **`Helper/Functional/RemoteTestText`**: `Testing` and `FromAnswer(answer, error)` -> `(Success, Text)`. Success only
  for the trimmed token "Ready" (case-insensitive) without an exception; otherwise "Error: {detail}" with the inner
  exception's message, the answer, or "no answer". Localized; shared by the wizard controller and the Engine tab, for
  both engines.

## Engine tab (`NativeConfigWindow.cs`, `BuildBackendPanel` / `OnUpdate`)
Always present (it holds the mode switcher). One `ScrollingListNode`, no collapsible sections. Node order:
1. **Engine selector** `_backendDropDown` (registered `backend`) while `SelectorShown`, else the line `_engineLine`
   "Engine: EchokrauTTS". `UpdateEngineSelector` flips them on a transition only (re-flow; open dropdowns collapse when
   the selector goes away). Options = `Offered(current)`, rebuilt only while the dropdown is collapsed and the current
   engine changed. Dimmed during a batch.
2. **Mode buttons** Local TTS / Remote Server / Audio Files Only: `ApplyChoiceState` each frame, the selected mode
   highlighted, all three dimmed while `ModeLocked()` (batch active, or EchokrauTTS installing). `OnModeClick`: no-op
   on the selected mode or while locked, else `SetActiveInstanceType` -> `IBackendService.SwitchInstanceTypeAsync`
   (the method the E2E run uses; leaving Local stops the local instance first). It also loads the voice list of the new
   connection on the pool, no "Test connection" needed (not for Audio Files Only).
   **No local hosting (macOS, `IHostPlatformService.LocalHostingSupported` false):** Local TTS is disabled
   (`HostPlatformRules.LocalModeEnabled`, disabled wins over selected, also for a stored Local), its click is refused
   in `OnModeClick` and in the service, and the word-wrapped hint `HostPlatformRules.LocalUnsupportedHint` sits right
   below the mode row (visibility fixed per load, height measured once per `OnSetup`).
3. **None hint** `NoneModeHint` (None only; folder and Drive fields live on Settings > Storage and sharing).
4. **"Local instance" header** `_localHeaderRow` (AllTalk or EchokrauTTS Local): label sized to its measured text, then
   Home's engine state right-aligned with ellipsis (`EngineStatusView.For(HomeStatusInput)`, colour
   `EngineStatusView.Rgba`), refreshed every `HomeStatusRefreshMs` (500 ms) while the Engine tab shows a local block,
   written only on a change.
5. AllTalk local nodes (`NativeAlltalkBuilder`, `IsShownFor(node, rows, config)`), then the EchokrauTTS local nodes
   (`NativeEchokrauTtsBuilder`, `IsShownFor(node, config)`, which includes the Advanced fold).
6. **"Remote connection" header** `_remoteHeader` (Remote only), AllTalk remote nodes, EchokrauTTS remote nodes; URL
   input and Test connection dimmed during a batch.

Re-flow (`RecalculateLayout`) only on a change: EchokrauTTS `LayoutKey` (engine, fold, status, developer rows),
AllTalk rows key, None hint, selector flip, shown-block flags. `OnSetup` resets these snapshots (and the header
status) so the first frame after an open re-flows the fresh nodes.

### Engine switch
- A pick is captured in `OnOptionSelected` (`_pendingBackendSelection`) and processed in `OnUpdate` by
  `ProcessBackendSelection`: the label goes back to the current engine, the list collapses, then `RequestEngine`.
- `RequestEngine(target)`: refused for the current engine, a not-offered one, or while `EngineSwitchBlocked()` (batch
  or EchokrauTTS install). `NeedsConfirm` -> confirm popup `EKEngineSwitchConfirm` (`EngineSwitchConfirmId`;
  "Switch from AllTalk to EchokrauTTS?" + "After the switch, AllTalk can no longer be selected as the engine.",
  Switch / Cancel; closing it = Cancel). Otherwise `SwitchEngine` = `ITtsVoiceSyncService.SwitchEngine` in `Task.Run`
  (queue flush, voice copy, reconnect).
- The confirm callback re-checks at run time: window open, not blocked, AllTalk still current, target offered.
- The popup is yielded via `EngineSwitchConfirmWindow` in `NativeWindowManager.OwnedWindows()` and disposed in
  `Dispose`. After the switch only EchokrauTTS is offered, so the plain engine line replaces the selector.

### Remote test
`TestConnection` routes to the active engine's result label, writes `RemoteTestText.Testing`, and the `CheckReady`
continuation stores `PendingRemoteTest(generation, isEk, text)`. `ApplyPendingRemoteTest` (start of `OnUpdate`) writes
it on the framework thread; a result whose generation differs from `_setupGeneration` (incremented in every
`OnSetup`) is dropped. Only a successful answer (`FromAnswer` success) sets `_pendingRemapAfterConnect` (remap voices via `RefreshBackend`);
after an edit of the URL only this test loads the list.

### Dropdown switch points
`_dropDowns.CollapseOpen(this)` on the transition only: tab change (`ShowTopPanel`), EchokrauTTS local block hidden
(`_prevShowEkLocal` -> false: Local/Remote/None or engine switch), engine selector hidden, Advanced fold closed
(`SetAdvanced(false)`), the builder's engine-scope change.

### E2E (`NativeConfigWindow.E2eSweep.cs`)
- Sweep: `backend` dropdown case only while `SelectorShown` (switches `top-tab`, `open-at-home`), else
  `SkipDropDown` "only EchokrauTTS is offered"; `section:ek-advanced:open`, the builder's `AddSweepCases` (fold
  dropdowns also switch `ek-advanced-collapse`), `section:ek-advanced:close`. The fold steps go through `FoldStep`
  with `ApplyEkLocalLayoutNow` (visibility + re-flow at once) and are a no-op success while the EchokrauTTS local
  block is hidden.
- Guarded actions (side effects, never swept): `action:engine-request:echokrautts` (`RequestEngine`),
  `action:engine-switch-confirm` (Confirm of the open popup, refused when none is open), `action:mode-click-selected`
  (the selected mode button's handler, a no-op by rule).

## First-time wizard (`NativeFirstTimeWindow`)
- 3 steps: 0 = engine + mode choice, 1 = configure (per-engine/per-mode controls), 2 = finish/summary. **Flow lives in
  `IFirstTimeWizardController`**; the window only binds to it.
- **Step 0 engine row** ("Choose your TTS engine:", AllTalk / EchokrauTTS buttons, separator) only while
  `SelectorShown` (AllTalk current). `ApplyChoiceState`: selected highlighted, both dimmed during a batch.
  `RequestEngine` (button handler and E2E action): refused off step 0, without the row, during a batch, for the selected
  or a not-offered engine; AllTalk -> EchokrauTTS opens the wizard's own confirm `EKWizardEngineSwitchConfirm` (same
  texts), anything else calls `ChooseEngine`. The confirm callback re-checks: window open, step 0, no batch, no
  EchokrauTTS install, AllTalk current, target offered. The popup is closed on hide (`OnHide`), on a step change and on
  Finish (`OnFinishClick`), disposed in `Dispose`, yielded via `EngineSwitchConfirmWindow` in `OwnedWindows()`.
- **Controller**: `ChooseEngine` does nothing for an engine `EngineChoiceView.IsOffered` refuses; `RestoreEngine` sets
  and saves without that rule, only for E2E restore paths (never a user choice).
- The Local/Remote/None buttons (action buttons, they move to step 1) write the **active engine's** `InstanceType` via
  `ChooseMode` (mirrors `NativeConfigWindow.SetActiveInstanceType`). Without local hosting (macOS) the Local button is
  dimmed, its description line is replaced by the two-line `LocalUnsupportedHint`, and `ChooseMode(Local)` is a no-op. Step 1 shows the AllTalk nodes when `!isEk`, the
  EchokrauTTS nodes (`NativeEchokrauTtsBuilder`, Advanced fold closed after every `OnSetup`) when `isEk`; None is
  engine-independent. All gates read `Configuration.ActiveInstanceType` / the active engine's `LocalInstall`/`BaseUrl`.
- **Next is mode-gated** (`CanAdvance` in the controller): Local requires the active engine's `LocalInstall` (AllTalk
  also its folder on disk, `AlltalkLocalRows.HasInstall`), Remote a successful `TestConnectionAsync` against the
  *current* active `BaseUrl` (URL snapshot at test start; a URL change invalidates), None always. The test result is
  `RemoteTestText.FromAnswer`; `WizardConnectionResult.Message` is the localized text, shown as is.
- **Re-flow**: whenever a child's visibility or height changed (`ListLayoutSignature` over `_list.Nodes`):
  `VerticalListNode` places only visible children, so a node shown or resized after the last re-flow keeps a stale Y
  (a fold change is caught the same way). The install progress bar reads the active engine's install service.
- **Finish** loads the voice list of the chosen connection on the pool (`RefreshBackend`; Local and Remote, not Audio
  Files Only); tests await `VoiceRefresh`.
- Step 2 summary (`BuildFinishSummary(instanceType, isEk)`) is rebuilt every frame from live config / install / test
  state; shows the chosen engine for Local/Remote. The links row holds only Discord.
- Dropdown switch point: `OnUpdate` keeps `_shownBlock` (step, EchokrauTTS-local block); a change collapses the
  wizard's open dropdowns (`_dropDowns.CollapseOpen(this)`, reset in `OnSetup`).
- **E2E**: `section:ek-advanced:open|close` (`FoldStep` with `ApplyStepState`, no-op success unless step 1 shows the
  EchokrauTTS local block), the builder's `AddSweepCases` (navigate = the engine settings step; switches `wizard-back`
  and, for fold dropdowns, `ek-advanced-collapse`; part `ui:dropdown-close` calls `ChooseMode` with the config's own
  mode only on step 0). Guarded actions `action:wizard-engine:echokrautts` (`RequestEngine(EchokrauTTS)`) and
  `action:wizard-engine-switch-confirm` (Confirm of the open popup).
