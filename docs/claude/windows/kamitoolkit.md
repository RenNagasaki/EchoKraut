# Windows — KamiToolKit migrations, version pin, workarounds

Moved verbatim from `Echokraut/Windows/CLAUDE.md` on 2026-11-20 (file was over the 15k budget). Does not load by itself — read it before working in this area.

## KamiToolKit (migrations 2026-06-21 → 2026-07-04)
The plugin tracks the latest KamiToolKit. Full map in memory `project_kamitoolkit_migration`. Key facts when editing this layer:
- `NativeAddon` → `KamiToolKit.Core.Primitives.NativeAddon`, `NodeBase` → `KamiToolKit.Core.Primitives.NodeBase`, `ComponentNode` → `KamiToolKit.Core.Primitives.ComponentNode`; `Simple*Node` → `KamiToolKit.UI.Nodes.Simplified` — all covered project-wide by `Echokraut/GlobalUsings.cs` (namespaces as of KTK `ed99707`).
- `ButtonIcon` → renamed `CircleButtonIcon` (`KamiToolKit.Core.Enums`). `CircleButtonNode.Icon` is `CircleButtonIcon`.
- **`ScrollingListNode` was REMOVED from KamiToolKit** → re-created as a wrapper in `Echotools.UI.Nodes` with the identical old public surface. Consumers need `using Echotools.UI.Nodes;`. (`ScrollingListNode.ScrollPosition` is now `float`.)
- **`AddonController.Enable()` now asserts the main/framework thread**. Plugin construction runs OFF the framework thread, so calling `Enable()` in a ctor throws → `DialogTalkController` enables via `_framework.RunOnFrameworkThread(...)`. Any construction-time KTK op (Enable/Open/node mutation) must be bounced to the framework thread.

### 2026-07-04 KTK update (`ff7a689` → `376d8f9`, 45 commits) — dropdown/tree/slider reworks
Done to fix the dialog voice-switch crash. Full detail: `docs/plans/ktk-update-migration.md`.
- **Dropdown**: `TextDropDownNode`/`OptionListNode` REMOVED → use **`StringDropDownNode`** (`KamiToolKit.UI.Nodes.ComponentNode`) with direct `.Options` (List<string>) / `.SelectedOption` / `.OnOptionSelected`; `.LabelNode` is always non-null (drop old `LabelNode.Node != null` guards); `.MaxListOptions` defaults to 5 → set to 8 for long lists. The old UpdateLabel-crash workarounds are obsolete (upstream reworked it + added IsDisposed guards). Deferred `_pending…` → OnUpdate selection is still kept (good ATK practice, no longer a crash workaround).
- **Tree**: old `TreeListNode`/`TreeListCategoryNode`/`TreeListHeaderNode` + the Echotools `ScrollingTreeNode` wrapper REMOVED. New **`TreeListNode<T,TU> where TU:TreeListItemNode<T>`** is a virtualized, self-scrolling list: `Options = Dictionary<ReadOnlySeString,List<T>>` (header→rows), `OnItemSelected(T)` (renamed `OnOptionSelected` 2026-11-23), `NoResultsString`. No dispose/rebuild cycle → the ATK dispose-during-draw crash class is gone for trees. Item view impls `SetNodeData(T)` + static `ItemHeight`. Category headers use the native journal-brown (`GetColor(1)`); recolor via reflection on the private `HeaderNodes` if you need `LabelColor` (no Echokraut list uses a tree any more: `recycled-lists.md` › Trees).
- **Slider**: `SliderNode.DecimalPlaces` REMOVED (`Range`/`Value`/`OnValueChanged(int)` stay; `OnValueChanged` renamed `OnValueUpdate` 2026-11-23).
- No `KamiToolKit_Experimental` NoWarn needed anymore for the new TreeListNode.

## KamiToolKit version + which shared workarounds still apply (checked 2026-11-23)

Pinned at `62349f6` ("Remove redundant interface", 2026-11-22), updated from `6b7b191` (71 commits).
Echotools' own `KamiToolKit` submodule (standalone build only) is on the same commit. The shared KTK
workarounds for all plugins were written against older pins, so this is what re-checking them against
`62349f6` found. **Re-check this list on the next KTK bump** — a workaround kept past its cause is
worse than none, because it hides the real API.

- **Setting the text of a hidden, empty `TextNode` shows it again (ed99707, measured 2026-12-06).** A tab hidden in
  `OnSetup` whose labels were created with `""` and filled later showed on top of the active tab until the next
  tab switch. Re-apply the active tab's visibility after text updates (game-voice character detail:
  `ApplyTabVisibility`, `docs/claude/windows/game-voice-characters.md`).
- **`TextDropDownNode` crash workaround — DEAD.** The type no longer exists in KTK; the plugin has
  been on `StringDropDownNode` for a while. Nothing to work around.
- **`TabBarNode.SelectTab` only highlights — STILL TRUE.** It routes through `ClickHandler`
  (`Nodes/TabBarNode.cs:43-48`), which only flips `IsChecked`/`IsSelected` on the radio buttons
  (`:163-171`). No per-tab callback runs, so still call the show method yourself.
- **`DropDownNode` always opens scrolled to the top — STILL TRUE, and NOT fixable from a plugin.**
  `Uncollapse()` sets `scrollPosition = 0` and `PopupScrollbarNode.ScrollPosition = 0`
  (`Nodes/ComponentNode/DropDownNode.cs:206-208`) regardless of `SelectedOption`. Both the field
  (`:530`) and `PopupScrollbarNode` (`:527`) are `private`, as is `PopulatePopupList` (`:446`) — no
  public seam to scroll to the selection afterwards ("voice list always starts from the top").
  A plugin-side mitigation is to order the current selection first; the real fix belongs upstream.
- **`TreeListCategoryNode` collision inside `ScrollingListNode` — DEAD.** The type no longer exists
  in KTK (trees are the virtualized `TreeListNode<T,TU>`, see above).
- **Echotools `ReservedScrollingNode` (16 px scrollbar reserve) — REMOVED.** `ScrollingNode<T>` now
  narrows `ContentNode` itself while its scrollbar is visible (`Width - ScrollBarNode.Width - 2`);
  keeping the reserve would subtract twice. `ScrollingListNode` wraps a plain `ScrollingNode<T>` again.
- **`KamiToolKit_Experimental` `NoWarn` — REMOVED** from `Echokraut.csproj` and Echotools `UI.csproj`:
  KTK no longer uses that diagnostic id (only `KTKExperimental_TextureImageNode`, unused here).

### 2026-11-23 KTK update (`6b7b191` → `62349f6`) — layout engine + interfaces
Upstream reworked the layout engine (`LayoutNodeBase`/`LayoutListNode`), added ~100 interfaces
(`Interfaces/Nodes/I*Node`) and relicensed MIT → AGPL-3.0. Dalamud.NET.Sdk stays 15. Renames hit here:
- `KamiToolKit.BaseTypes.ComponentNode` is a **type** now, not a namespace (`ComponentNode` lives in
  `KamiToolKit.BaseTypes`).
- Layout lists: `RecalculateLayout()` → `UpdateLayout()`, `ScrollingNode.RecalculateSizes()` →
  `UpdateLayout()`, `FitWidth` → `StretchWidth`, `ClipListContents` → `ClipContents`. Layout nodes also
  re-run their layout on every real size change. The Echotools `ScrollingListNode` keeps its old
  public names (`RecalculateLayout`, `FitWidth`, `ClipListContents`) and maps them internally.
- `CheckboxNode.OnClick` → `OnChecked`; `SliderNode.OnValueChanged` → `OnValueUpdate`. Setting
  `IsChecked`/`Value` still fires them; `SetValueSilent(...)` sets without the callback.
- Tree: `ITreeListItemNode` → `IListItemNode` (now `: INode`); `TreeListNode.OnItemSelected` →
  `OnOptionSelected`.
- ⚠ **`LayoutListNode.RemoveNode(IEnumerable<NodeBase>)` no longer disposes** the removed nodes (the
  single-node `RemoveNode(node)` and `Clear()` still do). Removed-but-undisposed nodes end up in KTK's
  "not disposed safely" unload warning — remove one by one, or dispose them yourself.
- `NativeAddon.Title`/`Subtitle` setters now update an open window directly.

### Init / dispose contract (changed in this bump)
`KamiToolKitLibrary.Initialize`/`Cleanup` are gone: `InitializeAsync` and `Dispose`/`DisposeAsync`.
See `Plugin.cs` for why init is awaited synchronously (everything built afterwards assumes KTK is
ready, and the ctor is off the framework thread) and why dispose uses the **sync** overload (it
requires the framework thread and refuses otherwise, which is exactly where Dalamud disposes plugins).

### 2026-11-25 KTK update (`62349f6` → `ed99707`) — namespace reorg
Upstream sorted its namespaces into `Core`/`UI`/`Services`/`Internal`; Echotools pointer moved to
`5a7e66b` (same KTK). Old → new, per type (the old `Classes`/`Nodes` split over several namespaces):
- `BaseTypes` → `Core.Primitives.NativeAddon` / `.NodeBase` / `.ComponentNode` (the `NativeAddon`
  namespace and class share a name: fully qualified it is `KamiToolKit.Core.Primitives.NativeAddon.NativeAddon`).
- `Nodes` → `UI.Nodes` (Text/Image/Res…), `UI.Nodes.ComponentNode` (Button, Checkbox, DropDown, Slider, ScrollingNode…),
  `UI.Nodes.Layout` (TreeListNode, Vertical/Horizontal list nodes); `Nodes.Simplified` → `UI.Nodes.Simplified`.
- `Enums` → `Core.Enums`; `Interfaces` → `Core.Interfaces` (+ `.Nodes`); `Controllers` → `Services.Controllers`.
- `Classes` → split: `Part`/`PartsList` → `UI.Nodes.Parts`; `ColorHelper`/`Bounds` → `UI`; `FlagHelper`/`ScopeGuard` → `Core`; event listeners → `UI.Events`; `TabBarEntry`/`ListItemData` → `UI.Nodes`.
- `ScrollingListNode.AddDummy` → `AddSpacer` (Echotools follows upstream).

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
  `RootNode` and fills both `AdditionalFocusableNodes` slots (`SetFocusable`). Only `Collapse()` moves them back
  below the dropdown and clears the slots.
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
