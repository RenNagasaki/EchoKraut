# Windows

Native-only UI layer using KamiToolKit (FFXIV ATK nodes). ImGui was removed.

## Further documentation — read the file before working in that area
Split by area on 2026-11-20 (verbatim move). The files under `docs/claude/windows/` NEVER load by themselves.

| Area | File |
|---|---|
| KamiToolKit migrations (2026-06/07), current pin + which shared workarounds still apply, init/dispose contract, native window teardown gotcha (moved verbatim 2026-12-11), open dropdowns at hide/close (`DropDownRegistry`, collapse and switch points) | `docs/claude/windows/kamitoolkit.md` |
| `NativeEchokrauTtsBuilder`: node order, Advanced fold, wrapper Update button, engine options per selected engine, sweep cases | `docs/claude/windows/echokrautts-builder.md` |
| Engine tab (engine selector + switch confirm, mode buttons, Local/Remote blocks, remote test), First-Time Setup wizard, `EngineChoiceView` / `ApplyChoiceState` / `RemoteTestText` | `docs/claude/windows/engine-page-and-wizard.md` |
| Main window shell (tabs, openers, Home), Settings overview + section pages, None-mode tab gating, developer mode | `docs/claude/windows/config-window-and-wizard.md` |
| Characters tab: list + character page, immediate writes, shared batch, openers | `docs/claude/windows/characters-page.md` |
| Voices tab: list, voice page, voice sources page, `IVoiceEditService` writes, sample button | `docs/claude/windows/voices-page.md` |
| Recycled lists (`ListNode<T,TU>`): shared pieces, row view, context, scroll view for E2E, full-text popup, pitfalls | `docs/claude/windows/recycled-lists.md` |
| Game voice characters: list + detail window, character page game-voice line/button, opt-in-off behaviour, voice sources page game-voice panel | `docs/claude/windows/game-voice-characters.md` |
| Threading in the UI layer: backend calls off the frame thread (`Task.Run`), async continuations that touch ATK nodes go back through `RunOnFrameworkThread` | `docs/claude/windows/threading.md` |
| `DialogTalkController`: in-dialog voice dropdown, clicks in own windows must not advance the dialogue (`OwnedWindows()`, scaled hit-test) | `docs/claude/windows/dialog-talk-controller.md` |

Short rules from the moved files that apply everywhere in this layer:
- Any construction-time KTK op (Enable/Open/node mutation) must run on the framework thread (`kamitoolkit.md`).
- Variable-height lists: one truncated line per row, the full text through `NativeTextViewWindow` (`recycled-lists.md`). Echokraut uses no `PaginationBar`.
- Every new `NativeAddon` must be yielded by `NativeWindowManager.OwnedWindows()`, popups included, or clicks in it skip dialogue (`dialog-talk-controller.md`).
- **Every new dropdown is registered** in the one DI `Echotools.UI.DropDownRegistry` right after creation
  (`Register(this, name, node)`; owner = the window, builder dropdowns: the calling window, Talk toolbar:
  `DialogTalkController`); the window calls `_dropDowns.Forget(this)` as the FIRST line of `OnSetup`. Its sweep declares
  `DropDownCase(name, node, navigate, switches)` with every switch that hides it, or `SkipDropDown(name, node, reason)`.
  A switch point (hides the dropdown while the window stays open) calls `_dropDowns.CollapseOpen(this)` on the
  transition only, never per frame. Collapse points (hide, close, finalize) are central in `OwnedAddonFocusGuard`:
  never add a local collapse helper. `Echokraut.Tests/Architecture/DropDownRegistrationTests.cs` fails on a dropdown
  creation without `Register(` in the same method (15 sites today). Why and the list: `kamitoolkit.md` > Open dropdowns.
- **E2E stage `ui` (B5)**: a window with tabs, dropdowns, pages or harmless buttons implements `E2eUi.IE2eSweepable`
  (`Windows/E2eUi/E2eSweepSteps.cs`) and lists them as named steps — **only steps without a side effect** (tab, dropdown
  open/close but never a pick, `list:<name>:end|start`, a `text:<list>:open-first` full-text popup, a button that only shows or tests). A tab step does what the click does:
  `TabBarNode.SelectTab(label)` (radio visual only) + the tab's own `Show*Panel`. New tabs/dropdowns/lists belong there too.
  `NativeWindowManager.OnProbe` answers `IOwnedWindowsService.Probe` (snapshot with `AtkTextCollector`'s visible texts,
  open/close/move, steps); window ids are `OwnedWindowIds` (= `InternalName`). ⚠ KamiToolKit links a component's children
  as **siblings of the component's root node**, not below it — an ATK walk must follow that sibling chain (it missed every
  `ScrollingListNode` item before). Texts only count when visible: the EchokrauTTS local block's Advanced fold is closed after every build (`section:ek-advanced:open` opens it).
- **E2E controls (C1-C4)**: picks, sliders, search fields, button states and clicks with an argument are registered as
  *controls* (`Pick`/`Slide`/`Type`/`Button`/`Command`/`List` in `E2eSweepSteps`), never as sweep steps; only stages run them
  (`docs/claude/services/e2e-run-ui.md`). A pick belongs there only when it has no lasting effect (view filter, a field
  that waits for Save). A single-instance window whose `OnSetup` rebuilds nodes must also reset its "already built"
  flags there (the reopened lists stayed empty until 2026-11-26; `ui:reopen-lists` guards it).

## Window Manager
- `NativeWindowManager` — creates native ATK windows, manages `DialogTalkController`, implements `IWindowManager`.
- `IWindowManager` interface: `OpenMain(MainWindowOpener)` (open / switch tab / close by `MainWindowRoute`, see
  `config-window-and-wizard.md` > Openers), `OpenCharacter(CharacterTarget, MainWindowOpener)` (Characters tab, never
  closes: `characters-page.md` > Openers), `ToggleFirstTime()`, `ToggleGameDataTools()`, `ShowChangelogUpdate()` (update
  popup), `Draw()`, `Dispose()`. There is no plain config toggle any more: every opener of the main window names a
  `MainWindowOpener`. `NativeWindowManager.OpenCharacterForCurrentDialog()` is the Talk toolbar button's action.

## Native Windows (`Native/`)

| Window | File | Purpose |
|--------|------|---------|
| `NativeConfigWindow` | `NativeConfigWindow.cs` | The main window, title "Echokraut" (id `OwnedWindowIds.Config`; partial class, split by tab). Top tabs from `DeveloperModeView.MainTabs`: Home, Characters, Voices (live gen), Engine, Settings, Developer (developer mode). Code names stay old: the Engine tab is the `Backend*` panel (`BackendTab`, `_backendPanel`, `BuildBackendPanel`), the pronunciation list keeps its `Phonetics*` names. Opened at a tab by `OpenAt(tab, resetSettingsPage)`: `config-window-and-wizard.md` › Main window shell. |
| — Home tab | `NativeConfigWindow.Home.cs` | Landing page: engine status + Start/Stop (`EngineStatusView`, `EngineStartStop`), Playback + What is voiced, last spoken line + "Edit this character", footer. Rules `HomeView`: `config-window-and-wizard.md` › Home. |
| — Characters tab | `NativeConfigWindow.Characters.cs` / `.CharacterPage.cs` / `.CharactersE2e.cs` | Level 1 list (search, Show, Quests, footer "Generate all missing") and level 2 character page (fields written at once via `ICharacterEditService`, clip groups + clips in one recycled list): `docs/claude/windows/characters-page.md`. |
| `CharacterListRowNode` / `CharacterClipRowNode` | `CharacterListRowNode.cs` / `CharacterClipRowNode.cs` | Row views: Characters list (selectable row) and page clip list (group header or clip row). |
| `CharacterLoad<T>` / `CharacterBatchRunner` | `CharacterLoad.cs` / `CharacterBatchRunner.cs` | Off-thread load where only the newest start counts; the one batch generation shared by list footer and page. |
| — Settings tab | `NativeConfigWindow.Settings.cs` | Overview (summary per section) + one page per section with Back/Previous/Next (wrap); rules in `SettingsPageView`: `docs/claude/windows/config-window-and-wizard.md` › Settings overview. |
| — Voices tab | `NativeConfigWindow.VoiceSelection.cs` / `.VoicePage.cs` / `.VoiceSources.cs` / `.VoicesE2e.cs` | List (recycled `ListNode<EchokrautVoice, VoiceListRowNode>`, search, "Voice sources" button), voice page (all fields written at once via `IVoiceEditService`, sample button) and voice sources page (voice pack + game voice panels): `docs/claude/windows/voices-page.md`. |
| — Pronunciation page | `NativeConfigWindow.Phonetics.cs` | Settings drill-down page `SettingsPageView.Pronunciation` below Text (live gen only; Back returns to Text). Phonetic corrections in a recycled `ListNode<PhoneticCorrection, PhoneticsRowNode>`; filter + add rows above it. Top-level nodes below the page header, shown only while that page is shown. |
| — Developer tab | `NativeConfigWindow.Logs.cs` | Developer mode only. Tool row (Game Data Tools, Game voice characters) above the log sub-tabs. Log viewer: the per-source sub-tabs share ONE recycled `ListNode<LogMessage, LogRowNode>`; options, header and filter rows above it are built once; one line per entry, a click opens the full entry. |
| `NativeTextViewWindow` | `NativeTextViewWindow.cs` | Shared read-only full-text popup (log entries, character page clip texts), owned by `NativeWindowManager`, id `OwnedWindowIds.TextView` (`recycled-lists.md`). |
| `NativeFirstTimeWindow` | `NativeFirstTimeWindow.cs` | 3-step first-time setup wizard (engine row only while AllTalk is current: `engine-page-and-wizard.md`). **Flow lives in `IFirstTimeWizardController`** (Services/): buttons call its actions, `OnUpdate` reads `Step`/`CanAdvance`; the install-path input and Install button come from the builders with the controller's `setInstallRoot`/`startInstall` (AllTalk: only `setInstallRoot`, it has no Install button; Engine tab passes none and keeps its direct calls). No logic in lambdas here — the E2E run drives the same controller. |
| `EngineStartStop` | `EngineStartStop.cs` | The one local Start/Stop action (Home, Engine tab builders, wizard): input from live state, guards from `EngineStatusView`, run off the frame thread; `StopBeforeInstall`; `CachedReachability` (kicks a check at most every 5 s per caller). |
| `NativeEchokrauTtsBuilder` | `NativeEchokrauTtsBuilder.cs` | EchokrauTTS settings section builder (Local + Remote), mirrors `NativeAlltalkBuilder`. Used by Engine tab + First-Time wizard. The install row also carries the **wrapper Update button + version label** (see below). |
| `NativeChangelogWindow` | `NativeChangelogWindow.cs` | Two modes in one window. **Update mode** (`ShowUpdate`, via `IWindowManager.ShowChangelogUpdate` from `Plugin.HandleStartup`/`OnLogin`): unseen entries, bottom button "I've read it" calls `IChangelogService.MarkAllSeen()`. **What's new mode** (`ShowWhatsNew`, Home footer): `GetChangelogsForWhatsNew` (installed version + unseen, newest first), button "Close", seen marker untouched. An open window switches mode in place (re-render, scroll to top), so the update popup never skips `MarkAllSeen`; `OnHide` resets to update mode. **Body must be split** at `===…===` divider lines AND single blank lines (see `SplitIntoSections`); a single giant MultiLine `TextNode` with `Size.Y > ~500px` does not render in ATK. **Always call `list.RecalculateLayout()` after AddNode** — without it the scrollbar doesn't know the cumulative content height and scrolling silently does nothing. |
| `NativeGameVoiceCharactersWindow` / `NativeGameVoiceCharacterDetailWindow` | `NativeGameVoiceCharacter*.cs` | Game-voice characters list (top level) and detail (6 tabs, inline pick lists) → `docs/claude/windows/game-voice-characters.md`. |
| `NativeEngineStorageWindow` | `NativeEngineStorageWindow.cs` | Engines and disk space (`EKEngineStorage` + confirm `EKEngineStorageConfirm`): one row per engine, Remove/Refresh/Restart; opened from the Engine tab. Rules: `docs/claude/services/engine-uninstall.md`. |
| `NativeAlltalkBuilder` | `NativeAlltalkBuilder.cs` | AllTalk settings section builder. Local section = path + validation + no-install hint + auto-start + start/stop, no install rows (removed 0.20.0.0); `LocalInstanceNodes.Rows(config)` (folder check at most once a second) + `IsShownFor(node, rows, config)` decide visibility, rows from `AlltalkLocalRows.For`. Engine tab and wizard show it as one flat section (no "Advanced options"). |
| `NativeGameDataToolsWindow` | `NativeGameDataToolsWindow.cs` | Developer mode only: Quest Dialog Harvest, NPC Attribution Repair (Dry Run, then Apply; `Task.Run` + own CTS, text under `_statusLock` drained in `OnUpdate`; `IsBusy` feeds `DevOperationRunning`), Quest Lua Debug, Assign game voices. |
| — Voice pack / Audio package / Developer mode | `NativeConfigWindow.VoicePack.cs` / `.AudioPackage.cs` / `.DeveloperMode.cs` | Voices › Voice sources › "Voice pack", Settings › Storage and sharing "Audio package", Settings › Developer mode checkbox: `docs/claude/windows/config-window-and-wizard.md` › Developer mode. |
| — Voices › Voice sources › Game voice | `NativeConfigWindow.GameVoice.cs` | Game-voice reference switch, index build, status (plan `game-voice-reference` §5/§6). ⚠ Own `ScrollingListNode`, never merged with another list (controls vanished). Details: `game-voice-characters.md` › Voice sources game-voice panel. |
| `NativeConfirmWindow` | `NativeConfirmWindow.cs` | Generic question popup (paragraphs + confirm/cancel). Exactly one callback runs once; closing it any other way (X/Escape) = cancel via `OnHide`. Clicks deferred to `OnUpdate`. Owned via `NativeConfigWindow.GameVoiceConfirmWindow` / `CharactersConfirmWindow` ("Delete saved") / `VoicePackConfirmWindow` / `EngineSwitchConfirmWindow` (`EKEngineSwitchConfirm`) and `NativeFirstTimeWindow.EngineSwitchConfirmWindow` (`EKWizardEngineSwitchConfirm`) → listed in `OwnedWindows()`. |
| `DialogTalkController` | `DialogTalkController.cs` | Hooks AddonTalk lifecycle, manages click suppression. |

## ⚠ Greyed out = unusable — always go through `NodeState`
Alpha is cosmetic: ATK delivers hover, press animation and click to a node whatever its alpha is.
A control that only had its alpha lowered still fires its handler — found in practice on the wrapper
Update button, which kept reinstalling the release after the update had already run.

**`Echotools.UI.NodeState.SetEnabled(node, enabled)` is the single place that gets this right**, and
`NativeNodeFactory.Dim(node, enabled)` is just its local alias (kept because ~76 call sites use that
name). It lives in Echotools so every plugin inherits the rule. What it does:
- `INodeEnableState` implementers disable themselves (escape hatch, see below);
- otherwise any `ComponentNode` — buttons, checkboxes, sliders, text inputs, dropdowns — gets
  `AtkComponentBase.SetEnabledState`, the game's own disabled state;
- otherwise a plain node loses its mouse flags (`RespondToMouse | HasCollision | EmitsEvents`), and
  enabling restores **exactly** the ones that were taken, never a superset.

Consequences to keep in mind:
- **Writes happen only on a state change.** `NodeState` remembers the last applied state per node in a
  `ConditionalWeakTable`, deliberately *not* by reading it back off the node — the native disabled
  state may change the node's appearance, which would make an alpha-derived comparison flip every
  frame and turn this into the per-frame ATK write the conventions warn about. A node it has never
  touched counts as enabled/opaque, which is how KamiToolKit creates them.
- **`DynamicIconButtonNode` is the escape-hatch case.** It is a button component, but its click
  arrives as a raw `MouseClick` on its inner `ImageNode`, which `SetEnabledState` knows nothing about.
  It therefore implements `INodeEnableState.ApplyEnabled`, which flips both. **Never set
  `IsEnabled` on one of these directly** — that dims it and leaves the click alive. Call
  `ApplyEnabled` when you manage the dimming yourself (per-clip play/generate buttons, Game Data
  Tools button), or `NodeState.SetEnabled` when you want the standard dim too.
- **A handler that must not run in a state should still say so itself.** The wrapper update button
  routes both the `Dim` call and its handler's early-return through
  `WrapperUpdatePolicy.IsButtonActionable(state)`, so look and behaviour cannot drift apart.
- **⚠ Radio-style selectors never dim the selected option.** Engine tab Local/Remote/None and the wizard's
  AllTalk/EchokrauTTS highlight the selected choice through `NativeNodeFactory.ApplyChoiceState` (gold text, no
  background tint: KamiToolKit's hover/press timeline overwrites AddColor). It stays enabled, so its handler must
  return early through `EngineChoiceView.ClickApplies(selected)`. A batch or install dims all of them (disabled wins
  over selected). Never mark the selected one by dimming it: `NodeState` really disables it.
