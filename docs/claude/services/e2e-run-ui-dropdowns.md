# In-game E2E run: stage `ui` dropdown close part

Moved verbatim from `e2e-run-ui.md` on 2026-12-14 (size budget). Never loads by itself - read it before working on part `ui:dropdown-close` or the `DropDowns` probe.

## Part `ui:dropdown-close` (plan 2026-12-13-dropdown-collapse-on-hide, `UiStage.DropDownClose.cs`)
Regression part for the crash of an own addon finalized with an open dropdown (`window-teardown.md` > Open dropdowns).
`Dev: true`, right after `sweep` (after `characters`: the page needs the seeded character).
- Probe kinds: `DropDowns` (`OwnedWindowDropDowns`: `Registered`, `Open`, `OpenHidden` = open but the node or an
  ancestor lacks `NodeFlags.Visible`, `FocusSlotsUsed` = non-null `AdditionalFocusableNodes` of the live addon (-1
  without), `CollisionShown` = registered dropdowns whose `DropDownFocusCollisionNode` is visible with a size (since
  KamiToolKit `f623eac`, 2026-12-04, a collapsed one stays on the addon root, hidden and 0 x 0),
  `AddonVisible`), `Close` (SafeClose path) and `CloseCallback` (`AtkUnitBase.Close(true)`, the game's X/Escape close)
  both answer the `DropDowns` state read right after the call in the same probe. Native read:
  `Windows/E2eUi/DropDownNativeProbe`. Window id `OwnedWindowIds.Talk` is routed before the window lookup
  (`OwnedWindowProbeTarget`) and answers only `DropDowns`/`SweepSteps`/`RunStep`; owner `DialogTalkController`.
- Declarations (`E2eSweepSteps`): `DropDownCase(name, node, navigate, switches)` = step `dropdown:<name>:open` (runs
  `navigate`, which sets state and never toggles, then `Uncollapse`; refused when navigate returns false),
  `dropdown:<name>:close`, and unlisted runnable `switch:<name>:<id>` steps (ids `DropDownSwitchIds`). `SkipDropDown(name,
  node, reason)` for a registered dropdown the config does not show: returned in the `SweepSteps` probe's `Skips`, never
  as a step, so `ui:sweep` does not run it. Names `DropDownNames` (may contain `:`; parsers strip the fixed prefix/suffix).
- Windows and minimum checked cases (E2E config, EchokrauTTS local; fewer = fail): main window `backend` (only while AllTalk is the
  engine; else its skip "only EchokrauTTS is offered"), `engine`, the engine's option dropdowns (`EngineOptionScope`; in the
  Advanced fold: their navigate opens it, extra switch `ek-advanced-collapse` = `DropDownSwitchIds.EkAdvancedCollapse`), `reset-target`, `package-language`, `characters:show`,
  `characters:quests`, `page-voice`, `page-race`, `page-gender`; wizard `engine` + option dropdowns (navigate: step 1;
  from step 0 `ChooseMode` with the config's own mode); Game Data Tools `quest-type` (no switch); game-voice character
  detail `context-language` (opened through the list window's first row). Completeness: registered minus cases minus
  skips must be empty.
- Per case 3 rounds (`DropDownCloseRounds`), every failure collected with window, round and path: (a) per switch: open
  (fail "could not open" / "opened hidden"), switch, then `Open` empty, `FocusSlotsUsed` = baseline, `CollisionShown` 0
  (`open-other-character` waits until applied); (b) `Close` and (c) `CloseCallback`: the same checks on the returned
  state plus "window not closed", wait until gone, then open and close another own window (game-voice characters list;
  for the detail window the main window). The window is reopened as needed.
- Talk sub-check: only while the `Talk` probe reports the addon visible: open `talk-voice`, wait up to 60 s
  (`TalkHideWait`, never advances) for Talk to hide, then nothing open and slots back at the baseline; else
  "talk: not checkable (no Talk addon)" or "not checkable: Talk did not hide".
- Budget `DropDownCloseBudget` (18 cases x 3 rounds x (open + 4 switches + 2 closes with wait + other window), plus the
  deferred switches' `ListWait` and `TalkHideWait`) is part of `UiStage.Timeout`.
