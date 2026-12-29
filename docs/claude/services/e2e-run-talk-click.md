# E2E stage `talk-click`: clicks during an open dialogue never advance it

Plan `2026-12-29-e2e-talk-click`. Opt-in (`ExplicitOnly`), needs `first-time`, E2E config and Windows only, skipped without live
generation. Start: `tools/e2e/start.sh --stages ...,talk-click --talk-click MIN` (request `talkClickMinutes`, 1-30, default 5).
Sits after `bubble-wait`, before `ui`. Files: `Stages/TalkClickStage.cs` (stage + `E2eTalkClickRestorer`), `E2eTalkClickChecks.cs`,
mouse `E2eMouse.cs`, probes `Dialogue` / `Scale` / `DropDowns("Talk")`.

## What the developer does
The watcher shows both lines (`EKTEST <id> talk-click progress ...`):
1. `talk-click: open an NPC dialogue with at least two boxes now`: a dialogue the game does not voice. One that does not fit is logged
   with its reason, the wait goes on. Then hands off mouse and keyboard (`talk-click: dialogue found, ...`).
2. `talk-click: close the dialogue now`: end it within 5 min, else the stage fails and Auto-advance stays off.

A dialogue fits when it is shown, not voiced, its line is queued, `NpcBaseId` is not 0 and the dropdown offers two other voices.
Baseline (speaker, text, epoch) = the same text and line in two reads after 1 s.

## Clicks, in this order (22; 23 with the Developer tab)
| Clicks | Own effect | Epoch |
|---|---|---|
| Tabs Voices, Engine, Settings, (Developer), Home, Characters | a text only that page shows | same |
| Seeded row, "Advanced", "Delete saved", "Cancel" | page, fold, question open, question closed + clip kept | same |
| At 150 %, moved to the top left: tab Home, right/bottom border | page; the border has none | same |
| (window closed) Auto-advance on, off | the option | same |
| Voice dropdown open, dialogue box beside it | dropdown open, closed | same |
| 2x dropdown open + pick | voice stored, dropdown closed | the pick may raise it |
| Mute on, off | `IsDialogueMuted` | may raise it |
| Dialogue box | another text is shown | not judged |

- After every click speaker and text must be the baseline's. A cancel is judged by `IVoiceMessageQueue.GetEpoch(AddonTalk)`, never by
  the entry's state: an ended line never turns `Cancelled`. Picks and Mute stop the line by design, the epoch is read anew after them.
- A refusal comes before the press and is repeated (5 tries, 2 s apart); a pressed click never is. A click that was not made fails as
  "not judged, ..."; so do a border off the screen and a line that ended while Auto-advance was on.
- The border point lies outside the window's unscaled rectangle and at least 40 px from every text.
- The first wrong click ends the clicks (a border off the screen does not). The detail lists every click with its outcome and epoch.

## Way back
Originals (window scale and position, stored voice, mute) are in `E2eState.TalkClick` before the first change and never overwritten; options in
`TouchedOptions`. `finally` puts them back without the stage's token; a restarted stage and `cleanup` do it from the state.
- KamiToolKit saves a window's factor when it closes: the scale goes back before the close, a closed window is opened for it.
- Auto-advance comes back only after the dialogue closed, else it would advance it. Still open = dropped from `TouchedOptions`.
- During an unload no probe is sent (the unload waits for the run on the game thread).

## Measured in the game (run 20261229-233545, 2026-12-29, 22 clicks in under a minute, the rest is waiting for the developer)
The hit test names `Talk` over the toolbar, the open option list and the box; the collision follows `SetScale` at once.
