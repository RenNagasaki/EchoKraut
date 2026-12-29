# E2E: clicks during an open dialogue never advance it

Implementation plan: [2026-12-29-e2e-talk-click](../plans/2026-12-29-e2e-talk-click.md)

## Goal

Prove in the game, before the tag of 0.21.0.0, that a click in an Echokraut window or on the Talk toolbar never advances an
open dialogue and never cuts its line off, and that a click on the dialogue itself still advances it.

## Starting point

- `0164043` (2026-12-14) made `AddonTalkHelper.OnPreReceiveEvent` the only Talk click listener: it asks
  `IDialogStateService.ConsumesTalkClick` and calls `PreventOriginal`. The last in-game check of such clicks was 2026-12-09.
  `TalkDropDownState.RouteClick` and `WindowHitTest` have unit tests; the wiring to the game has none.
- `E2eMouse` clicks for real, but only in the main window (fixed addon name). `ui:list-click` uses it without a dialogue.
- `preconditions` refuses an open dialogue. No E2E part can open one: the developer has to talk to an NPC.
- The probe target `Talk` answers `DropDowns`, `SweepSteps` and `RunStep`, but no text and no positions.

## Scope

- Opt-in stage `talk-click` (`start.sh --talk-click MIN`, 1-30), modelled on `bubble-wait`: it waits until the developer has
  opened an unvoiced NPC dialogue with at least two boxes, then does everything itself.
- Clicks in the main window: every tab, a character row, the page, Cancel of the "Delete saved" question.
- One tab click and one click in the strip outside the unscaled size, with the window drawn at 150 %.
- Clicks on the toolbar: Auto-advance on and off, dropdown opened and closed by an outside click, two voice picks, Mute on and off.
- Counter check: one click on the dialogue box advances it.
- Test plan and tester checklist updated from the run.

## Out of scope

- Opening or choosing a dialogue without the developer, any other movement or action of the character.
- Controller and keyboard confirm input; Game Data Tools and the other own windows (same hit test over `OwnedWindows()`).
- Changing the game's HUD scale setting: only Echokraut's own window is scaled, and put back.
- A fix of the click path. A failure found here is reported and planned on its own.

## Acceptance criteria

- [x] The stage runs only when requested, waits up to the given minutes and fails with a clear text when no fitting dialogue came.
- [x] After every window and toolbar click the dialogue shows the same speaker and text as before; a difference fails the
  stage and names the click.
- [x] Window clicks, both Auto-advance clicks and the outside click cancel nothing: the cancel epoch of `TextSource.AddonTalk` stays the same.
- [x] Every click on a control shows its own effect (tab active, page open, question open and closed, option value, dropdown open or closed, voice stored);
  a click without its effect fails the stage. The strip click has none and is judged by text and epoch only.
- [x] A tab click and a click at a point outside the unscaled rectangle also pass at 150 % window scale; the scale is put back in every end.
- [x] Two voice picks with the mouse are stored and leave the dialogue open; Mute on and off leaves the text unchanged.
- [x] A final click on the dialogue box shows the next text. A dialogue that closes instead had no second box: "not judged".
- [x] A click that was not made (other window in front, mouse moved, target covered) fails as "not judged", never as a pass.
- [x] Mute, voice and window scale are put back after a pass, a failure and a timeout; after an unload `restore` puts the real files back.
- [x] The stage asks the developer to close the dialogue and waits up to 5 min; still open = the stage fails and says so (no wait on an unload).
- [x] One E2E run on the gaming PC with `talk-click` passes on the plan branch build and ends with a passed `restore`.
- [x] Quick verify green; test plan U6 and the Quick-Smoke items it proves are ticked with the run id.

## Post-merge checks

- Release candidate run on `main` with all stages, engines `pocket,omnivoice`, incl. game-voice and remote.

## Open questions

None.
