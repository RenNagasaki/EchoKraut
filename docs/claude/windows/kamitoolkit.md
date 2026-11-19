# Windows — KamiToolKit migrations, version pin, workarounds

Moved verbatim from `Echokraut/Windows/CLAUDE.md` on 2026-11-20 (file was over the 15k budget). Does not load by itself — read it before working in this area.

## KamiToolKit (migrations 2026-06-21 → 2026-07-04)
The plugin tracks the latest KamiToolKit. Full map in memory `project_kamitoolkit_migration`. Key facts when editing this layer:
- `NodeBase`/`NativeAddon` → `KamiToolKit.BaseTypes`; `Simple*Node` → `KamiToolKit.Nodes.Simplified` — both covered project-wide by `Echokraut/GlobalUsings.cs`.
- `ButtonIcon` → renamed `CircleButtonIcon` (`KamiToolKit.Enums`). `CircleButtonNode.Icon` is `CircleButtonIcon`.
- **`ScrollingListNode` was REMOVED from KamiToolKit** → re-created as a wrapper in `Echotools.UI.Nodes` with the identical old public surface. Consumers need `using Echotools.UI.Nodes;`. (`ScrollingListNode.ScrollPosition` is now `float`.)
- **`AddonController.Enable()` now asserts the main/framework thread**. Plugin construction runs OFF the framework thread, so calling `Enable()` in a ctor throws → `DialogTalkController` enables via `_framework.RunOnFrameworkThread(...)`. Any construction-time KTK op (Enable/Open/node mutation) must be bounced to the framework thread.

### 2026-07-04 KTK update (`ff7a689` → `376d8f9`, 45 commits) — dropdown/tree/slider reworks
Done to fix the dialog voice-switch crash. Full detail: `docs/plans/ktk-update-migration.md`.
- **Dropdown**: `TextDropDownNode`/`OptionListNode` REMOVED → use **`StringDropDownNode`** (`KamiToolKit.Nodes`) with direct `.Options` (List<string>) / `.SelectedOption` / `.OnOptionSelected`; `.LabelNode` is always non-null (drop old `LabelNode.Node != null` guards); `.MaxListOptions` defaults to 5 → set to 8 for long lists. The old UpdateLabel-crash workarounds are obsolete (upstream reworked it + added IsDisposed guards). Deferred `_pending…` → OnUpdate selection is still kept (good ATK practice, no longer a crash workaround).
- **Tree**: old `TreeListNode`/`TreeListCategoryNode`/`TreeListHeaderNode` + the Echotools `ScrollingTreeNode` wrapper REMOVED. New **`TreeListNode<T,TU> where TU:TreeListItemNode<T>`** is a virtualized, self-scrolling list: `Options = Dictionary<ReadOnlySeString,List<T>>` (header→rows), `OnItemSelected(T)`, `NoResultsString`. No dispose/rebuild cycle → the ATK dispose-during-draw crash class is gone for trees. Item view impls `SetNodeData(T)` + static `ItemHeight`. Category headers use the native journal-brown (`GetColor(1)`); recolor via reflection if you need `LabelColor` (see `NativeVoiceClipManagerWindow.RecolorTreeHeaders`).
- **Slider**: `SliderNode.DecimalPlaces` REMOVED (`Range`/`Value`/`OnValueChanged(int)` stay).
- No `KamiToolKit_Experimental` NoWarn needed anymore for the new TreeListNode.

## KamiToolKit version + which shared workarounds still apply (checked 2026-09-07)

Pinned at `6b7b191` ("Fix empty slots being interactable"), updated from `f5f2970` (42 commits).
The parent `../../CLAUDE.md` lists KTK workarounds shared by all plugins; those were written against
the older pin, so this is what re-checking them against `6b7b191` found. **Re-check this list on the
next KTK bump** — a workaround kept past its cause is worse than none, because it hides the real API.

- **`TextDropDownNode` crash workaround — DEAD.** The type no longer exists in KTK; the plugin has
  been on `StringDropDownNode` for a while. Nothing to work around.
- **`TabBarNode.SelectTab` only highlights — STILL TRUE.** It now routes through `ClickHandler`
  (`Nodes/TabBarNode.cs:47-52`), but that only flips `IsChecked`/`IsSelected` on the radio buttons
  (`:183-191`). No per-tab callback runs, so still call the show method yourself.
- **`DropDownNode` always opens scrolled to the top — CONFIRMED IN SOURCE, and NOT fixable from a
  plugin.** `Uncollapse()` sets `scrollPosition = 0` and `PopupScrollbarNode.ScrollPosition = 0`
  (`Nodes/ComponentNode/DropDownNode.cs:199-201`) regardless of `SelectedOption`. Both the field and
  `PopupScrollbarNode` (`:501`) are `private`, as is `PopulatePopupList` — there is no public seam to
  scroll to the selection afterwards. This is the reported "voice list always starts from the top".
  A plugin-side mitigation is to order the current selection first; the real fix belongs upstream.
- **`TreeListCategoryNode` collision inside `ScrollingListNode` — NOT re-checked.** Runtime
  behaviour, not decidable by reading; still assume the documented workaround holds.

### Init / dispose contract (changed in this bump)
`KamiToolKitLibrary.Initialize`/`Cleanup` are gone: `InitializeAsync` and `Dispose`/`DisposeAsync`.
See `Plugin.cs` for why init is awaited synchronously (everything built afterwards assumes KTK is
ready, and the ctor is off the framework thread) and why dispose uses the **sync** overload (it
requires the framework thread and refuses otherwise, which is exactly where Dalamud disposes plugins).
