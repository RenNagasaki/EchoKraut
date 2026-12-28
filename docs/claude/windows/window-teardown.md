# Windows - native window teardown and open dropdowns

Moved verbatim from `kamitoolkit.md` on 2026-12-14 (size budget). Does not load by itself - read it before changing how an own window hides, closes or is disposed, or before adding a dropdown.

## Native window teardown (KamiToolKit gotcha)
- `NativeAddon.Close()` is **async** — it queues an ATK detach on the framework thread and returns immediately. `NativeAddon.Dispose()` calls `Close()` internally but then runs managed cleanup right away, so the ATK addon may still be attached when our managed handles get freed → dangling pointer → game crashes later in `AtkUldManager.Finalizer`.
- **Mitigation:** in any teardown path that owns NativeAddons, explicitly call `Close()` BEFORE `Dispose()` so the framework thread starts the ATK detach as early as possible. See `NativeWindowManager.Dispose()` (`SafeClose` + `SafeDispose`) and `NativeConfigWindow.DisposeCharacters` (its confirm popup) for the pattern.
- **A closed window stays alive for its closing animation + finalize** (several frames). If the plugin unloads
  in between, the game finalizes it through KamiToolKit code of the unloaded plugin → C0000005 in
  `AtkEventManager.ClearEvents` (E2E run 20261123-130938: the config window `OnWizardCompleted` opens was
  still open at the restore reload). `NativeWindowManager.Dispose` therefore waits off the framework thread
  until no own window has a native addon (≤ 1 s, `AnyAlive` = addon pointer non-null, nulled in the
  addon's destructor); on the framework thread it cannot. The E2E self-reload closes the windows itself
  first through `IOwnedWindowsService` (window manager reports `AnyAlive` every frame, handles `CloseAllRequested`).
- **Measuring nodes** (a throwaway `TextButtonNode` only for `GetTextDrawSize`) must be `Dispose()`d right
  after measuring; never attached, they leak and show up at unload as "Forcing disposal of: …".
  Same for a control whose `AddNode` was removed but whose creation stayed: delete the creation too
  (the Voices tab's "[+] Advanced Filters" toggle leaked one `TextButtonNode` per config `OnSetup`
  from 2026-04 until 2026-11-23). Since KTK 62349f6 `RemoveNode(IEnumerable)` also leaves nodes undisposed.
- **Stale focus after a disposed node (game crash, plan 2026-12-12-e2e-focus-crash).** Every addon remembers in
  `AtkUnitBase.FocusNode` which node gets focus back. KTK's `ClearNodeFocus` (run by `NodeBase.Dispose`) only clears
  `FocusList` entries whose target is the disposed node, so it misses (a) the remembered `FocusNode` of an own addon
  that is not focused at that moment and (b) entries whose listener is an own addon that closes. Measured: Settings
  disposed its remembered node while Game Data Tools was open; on GDT close the game restored focus to the freed node
  and the next window Open crashed in `SetFocus -> HandleFocus -> AddonRequestUpdateById` (use after free, so only
  sometimes). `OwnedAddonFocusGuard` (`NativeWindowManager`, native access via `IFocusState`/`NativeFocusState`, rules
  in `AddonFocusCleanup`): on PreOpen and PreHide of ANY addon it resets the `FocusNode` of each live own addon that is
  not in that addon's live node tree (`UldManager.NodeList`, recursive through component `UldManager`s); on PreHide and
  PreFinalize of an own addon, and synchronously in `SafeClose` and `Dispose` (`ClearFor`, off the framework thread
  through `RunOnFrameworkThread`), it also clears that addon's `FocusList` entries, `FocusedNode` and
  `IntersectingCollisionNode`. Own addons are matched by pointer at event time (`OwnedAddonPointers()`), never by
  name. A new own window needs nothing extra as long as it is listed in `OwnedWindows()`.
- **Don't `Thread.Sleep` in `Plugin.Dispose`** to wait for closes — `Plugin.Dispose` typically runs on the framework thread, so sleeping it deadlocks the very tasks we're waiting for.


## Open dropdowns at hide and close (`DropDownRegistry`, plan 2026-12-13-dropdown-collapse-on-hide)
KamiToolKit `DropDownNode<T>` teardown facts (pin `ed99707`, `UI/Nodes/ComponentNode/DropDownNode.cs`):
- `Uncollapse` reattaches `PopupContainerNode` and the full-window `DropDownFocusCollisionNode` to the addon's
  `RootNode` and fills both `AdditionalFocusableNodes` slots (`SetFocusable`). Only `Collapse()` clears the
  slots. Until `ed99707` it also moved both nodes back below the dropdown; since `f623eac` (2026-12-04, in the build
  since 2026-12-16) they stay on the root, hidden, the collision node 0 x 0. All closes of `ui:dropdown-close` in run
  20261228-132816 survived that.
- `Collapse()` (and `Uncollapse`) is a no-op while the node is disabled (`IsEnabled` = native `NodeFlags.Enabled`,
  not the `NodeState` cache): a dropdown disabled while open stays open.
- `IsCollapsed` is set before `ReattachNode`, so it reads true even if the reattach throws.
- `Dispose` skips `ClearFocusable` on the native destructor path: a dropdown finalized open leaves its slots filled.
- Own windows have `RespectCloseAll = false`, so X and Escape go through the addon's Hide (`OnHide`, lifecycle
  PreHide). `Hide2` passes without `OnHide` (out of scope, nothing hooks it).
- **Pitfall: an own addon finalized with an open dropdown crashes the game** (red-first E2E run 20261213-030250,
  T2b build without collapse code): crash inside `ui:dropdown-close` in `AtkEventManager.ClearEvents <-
  AtkResNode.Finalizer <- ... <- KamiToolKit NativeAddon.Finalizer`, the leftover popup/collision nodes on the root.
  Same cause as the v0.20.0.0 crash (main window closed with the engine dropdown open), other path.

Registry: `Echotools.UI.DropDownRegistry` (one instance through `ServiceBuilder`, framework thread only, owners by
reference). `Register` per owner and name (same name replaces: windows rebuild nodes on every open), `Forget(owner)`,
`Open(owner)`, `CollapseOpen(owner)` (every open entry; a disabled one is enabled, collapsed, re-disabled; failures are
reported per name, the rest still run). Registration rules: `Echokraut/Windows/CLAUDE.md` short rules.

Collapse points (central, never local helpers):
- `OwnedAddonFocusGuard` (delegates from `NativeWindowManager`: addon pointer -> own window -> registry) collapses an own
  addon's open dropdowns BEFORE its focus cleanup on PreHide, on PreFinalize (then `Forget`), and in `ClearFor` (so
  `SafeClose` and the hot-reload `Dispose` collapse on the framework thread). Foreign addons: nothing. Failures are
  logged as warnings.
- `SafeClose` runs `ClearFor` + `Close()` only for an open window with a native addon (`CloseDevOnlyWindows` calls it
  every frame).
- Talk toolbar: `TalkDropDownCollapse` (Talk PreHide + PreFinalize) and `DialogTalkController.DisposeNodes`
  (`CollapseOpen(this)` before `Forget(this)`): `dialog-talk-controller.md`.

Switch points (`_dropDowns.CollapseOpen(this)` on the transition only): `NativeConfigWindow.ShowTopPanel` on a tab
change (covers `SelectTop`, `OpenAt`, tab rebuilds), `ShowSettingsPage` on a page change while Settings is shown,
Characters level switch (`ShowCharactersList`, `OpenCharacterPage` for another character or from the list,
`OpenCharacterAt`),
character page Advanced closed, EK local Advanced fold closed (`SetAdvanced(false)`), Engine tab engine selector hidden,
Engine tab EK local block hidden (`showEkLocal` true -> false),
engine scope change in `NativeEchokrauTtsBuilder.LocalInstanceNodes.Update`, wizard step / EK-local block change,
game-voice character detail `ShowTab` and subject change, Game Data Tools harvest section fold (`quest-type`), Talk row
switch-off (`ShowExtraOptionsInDialogue`). Kept direct `node.Collapse(false)`: E2E close steps
(`dropdown:<name>:close`), `ProcessBackendSelection`, `E2eSweepSteps.Pick`, Talk pick / outside click / disabled voice.
