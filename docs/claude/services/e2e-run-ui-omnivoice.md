# In-game E2E run: stage `ui` OmniVoice steps parts

Moved verbatim from `e2e-run-ui.md` on 2026-12-14 (size budget). Never loads by itself - read it before working on the OmniVoice steps parts or the probe geometry.

## OmniVoice steps parts (R2b, 2026-12-04)

- Probe geometry (`OwnedWindowText`): sizes are multiplied by `addon->Scale`, so they share the unit of `ScreenX/Y`;
  `NodeHeight`/`DrawHeight`; `InClip` = the text lies inside the intersection of every `NodeFlags.Clip` ancestor
  (scroll panels), passed down to children only, never to siblings. Math in `ProbeGeometry` (unit-tested), the unsafe
  collector only reads node fields.
- Sweep steps: `scroll:engine:end|start` (`EngineScrollEndStep`/`EngineScrollStartStep`), `scroll:wizard:end|start` (Echotools `ScrollingListNode.ScrollPosition`
  `int.MaxValue`/`0`), `dropdown:omnivoice-steps:open|close` (main window: while the engine is `omnivoice`; wizard: the
  wizard's engine and steps dropdowns only while the node is visible), `section:ek-advanced:open|close` in both windows
  (set-style, a no-op success while the EK local block is hidden; the layout is applied at once, so a scroll right after
  sees the new height). Guarded actions, never swept: `action:engine-request:echokrautts`, `action:engine-switch-confirm`,
  `action:mode-click-selected` (Engine tab), `action:wizard-engine:echokrautts`, `action:wizard-engine-switch-confirm`.
- `ui:omnivoice-steps`: waits (`statusWait`, 30 s) for `InstanceRunning` + `/health` steps, else expects the status line
  hidden. Per language (client, then French + Japanese through `Loc.Override`, windows reopened): Engine tab via
  `E2eBackendTab.ReadOmniVoiceStepsAsync` (Advanced fold opened, scroll to the end, open/close the steps dropdown, scroll back,
  fold closed) and wizard step 1 (EchokrauTTS + Local through the controller, never installing, `section:ek-advanced:open`
  before the scroll, scrolled to the end again up to `WizardScrollAttempts` (3) times while the group is incomplete: rows
  still appear after the fold opens and the position stays at the old end, run 20261214-102112; engine put back through
  `RestoreEngine`, mode through `ChooseMode`). The group is read before the
  dropdown opens, so the fold must be opened first (a dropdown's own navigate would open it only afterwards).
  `E2eUiChecks.OptionGroupProblem`: caption, selected label and `OmniVoiceStepsText.Status(...)` shown, every other status
  absent, none cut (`Overflows`, `CutVertically`, `!InClip`), no overlap by index (`OverlapProblem`), every text below
  up to the next block header ("Local instance"/"Remote connection") or `[+]`/`[-]` toggle inside the clip. `FullDropdownProblem`: exactly the three options, each `InClip`.
  First engine entry must be `omnivoice` (Engine tab with unavailable engines, wizard without).
- `ui:omnivoice-old-installer` (mixed state 2): marks `ui-omnivoice-steps` (raw steps) and `ui-omnivoice-remote-installer`
  first; `InstalledInstallerVersion` through `E2eOptions` and the in-memory `IRemoteUrlService.Urls.InstallerVersion` set
  to `ELI-1.3.3.0`; `SetOmniVoiceSteps(other value)`; judged by `E2eUiChecks.NoRestartProblems`: Info entry with
  "not restarting" among the Backend log entries added after a snapshot (event id 0, so found by text), never
  `InstanceStarting`, never down during `noRestartWindow` (10 s), no new installer `Mode:` line; then the mismatch text in
  full in client language, French, Japanese. Put back on every path (raw steps written directly, no restart); a stage
  restarted by a reload restores from the marks first.
