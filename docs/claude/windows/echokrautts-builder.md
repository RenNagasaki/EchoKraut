# Windows — EchokrauTTS settings builder

Moved verbatim from `Echokraut/Windows/CLAUDE.md` on 2026-11-20 (file was over the 15k budget). Does not load by itself — read it before working in this area.

## EchokrauTTS wrapper Update button (`NativeEchokrauTtsBuilder`)
- `InstallRow` holds Install/Reinstall, the dev-only test-install button and the **wrapper button**; the version label
  is its own full-width line right below (`AllNodes`, shown through `IsShownFor`/`LayoutKey` = `VersionRowShown`).
  In the row it was cut to "Wrapper: t..." in the wizard (E2E run 20261204-184819). Button and label are visible
  whenever a local install exists (nothing to update without one).
- **One button, two jobs**, driven by `IEchokrauTtsInstanceService.UpdateState`: "Check for updates"
  → `CheckForWrapperUpdateAsync()` (a GitHub request, hence user-triggered only), then "Update" —
  clickable on a find, greyed out when already current. Sized at build time to its longest label so
  it doesn't jump between states. The click handler branches on the state, so it must read
  `UpdateState` at click time, not capture it — and it must reject the dead states itself
  (`IsButtonActionable`), because dimming does not block clicks (see above).
- **After a finished install/update the state goes back to `NotChecked`**, i.e. the button offers
  the check again (`WrapperUpdatePolicy.StateAfterInstall`, called from `MarkInstalled`/`MarkUpdated`).
  `UpToDate` would be more informative but is a dead state, and the just-installed tag is the newest
  thing we know anyway. The found release is *kept* so a later reinstall still uses its zip.
- The label mirrors the state: installed only (before a check — repeating the shipped baseline would
  not answer "is there something newer"), `(up to date)`, `(latest: X)`, or the failure reason.
- **Visibility flips must re-flow the row.** `HorizontalListNode.OnUpdateLayout` skips invisible
  nodes, but only when it actually runs — so the builder tracks `_prevUpdateAvailable` and calls
  `InstallRow.UpdateLayout()` on the flip. Doing it every frame would be a per-frame node
  mutation; not doing it leaves the label sitting where the hidden button used to be.
- The button reads the remote tag from `IEchokrauTtsInstanceService.LatestWrapperVersion`, so the
  builder signature (and both call sites) stay unchanged — no `IRemoteUrlService` in the UI layer.
- Click stops a running instance and calls `UpdateWrapper()` inside `Task.Run` (same off-UI-thread
  rule as Install/Stop — it does blocking download + process work).

## EchokrauTTS engine options follow the selected engine (`NativeEchokrauTtsBuilder`)
- FP16 → XTTS, Qwen checkboxes → `qwen*`, Pocket captions/dropdowns → `pocket`; the mapping is
  `Helper/Functional/EngineOptionScope`. Both callers (Engine tab, wizard) AND
  `LocalInstanceNodes.IsShownFor(node, config)` into their own visibility, and re-flow when
  `LayoutKey(config)` (engine id plus status-line visibility, see OmniVoice below) changes. The Engine tab also re-flows the frame after the
  section is expanded: its toggle shows every node and re-flows before the engine filter runs.
- A new engine option: add its node to `GroupOf` (and a group to `EngineOptionScope` if needed).
- `ComposeLayoutKey(engine, statusShown, versionShown, devMode, customHintShown)` is the full key today
  (`"{engine}|{statusShown}|{versionShown}|{devMode}|{customHintShown}"`).
- **OmniVoice steps (2026-12-03):** caption + `StringDropDownNode` (8/16/32 via `OmniVoiceStepsText.Options`) +
  status label (`OmniVoiceStepsText.Status`, two lines, WordWrap) in `EngineOptionGroup.OmniVoice`, built always
  (no CUDA condition, like Pocket). The status label is shown only with a non-empty text, so `LayoutKey` is
  `"{engine}|{statusShown}"`. Because the windows call `IsShownFor` BEFORE the builder's `Update`, the shown flag
  goes through `FrameLatch` (`Update` stages, `IsShownFor` of the status label begins the frame, `LayoutKey` reads
  the applied value): visibility and re-flow switch on the same frame. The pick runs `SetOmniVoiceSteps` in
  `Task.Run` (restart blocks on `/shutdown`), is refused while starting/stopping, and a collapsed dropdown
  re-syncs to `OmniVoiceStepsEffective` once no pick task is pending.

## Engines and disk space button (`NativeEchokrauTtsBuilder`, 2026-12-07)
- `LocalInstanceNodes.EngineStorageButton` sits in `StartStopRow` after Start/Stop, sized to the longest
  EN/DE/FR/JP label. Created only when `BuildLocalInstance` gets `openEngineStorage` (Engine tab via the
  `NativeConfigWindow` ctor callback `NativeWindowManager.OpenEngineStorage`; the wizard passes null).
- Visibility `EngineStorageButtonShown(config) => LocalInstall`, applied with the flip discipline of the
  test-install button (`StartStopRow.UpdateLayout()` only on a change). The click re-checks the predicate.
- The callback opens, never toggles: a second click (or the E2E step `action:engine-storage-open`) must not
  close the window. `StartStopRow` is the last node of `AllNodes`; after the KamiToolKit "last controls
  vanish" bug, check in game that Start, Stop and this button stay visible after any change here.

## Developer-only nodes (`NativeEchokrauTtsBuilder`, plan `2026-12-11-ui-developer-mode`)
- Predicates on `LocalInstanceNodes`, all from `DeveloperModeView.ShowsDevControls`:
  `CustomDataShown(config)` (custom model URL, custom voices URL, `InstallCustomDataRow`),
  `TestInstallShown(available, config)` (test zip present AND developer mode),
  `CustomDataHintShown(config)` (mode off AND a custom model or voices URL is stored).
- `CustomDataHintLabel` ("Custom model/voice data is set (developer mode).") sits in `AllNodes` between
  `InstallCustomDataRow` and `InstallRow`: a stored custom URL still changes installs while its inputs are hidden.
- The "Install only custom data" and Install Test handlers re-check their predicate (dimming and hiding do not block
  a stale click). Start/Stop and "Engines and disk space..." are not dev-only.

## Dropdown registration and engine-scope switch point (plan 2026-12-13-dropdown-collapse-on-hide)
- `BuildLocalInstance(DropDownRegistry dropDowns, object owner, ...)` (and the private dropdown builders) take the
  registry and the calling window as owner and register `engine`, `pocket-layers`, `pocket-steps`, `omnivoice-steps`
  right after creation; the window's `Forget(this)` in `OnSetup` covers them. `BuildRemoteInstance` has no dropdown.
- Engine-scope change is a switch point: `LocalInstanceNodes.Update` -> `CollapseOnEngineScopeChange` collapses the
  owner's open dropdowns when the Pocket or OmniVoice group goes from shown to hidden (not in `ShowSteps`, which
  hides nothing).
- E2E: `LocalInstanceNodes.AddSweepCases(steps, config, navigate, switches)` declares a `DropDownCase` per dropdown the
  configured engine shows (`IsShownFor`), a `SkipDropDown` with the reason for the others and for all four while the
  section is not shown (not EchokrauTTS local).
