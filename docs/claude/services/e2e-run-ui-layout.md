# E2E stage `ui`: layout, colours, real mouse click, voiceless batch

Split off `e2e-run-ui.md` and `e2e-run-ui-pages.md` on 2026-12-29.

- Text look in the probe (plan 2026-12-29-e2e-ui-layout-click-voiceless): `OwnedWindowText.Color`, `Opacity` (own alpha times that of
  every ancestor, a dimmed control dims its label), `Ellipsis` (the node shortened its text itself, so `Overflows` never
  fires), `Clip` (visible area) and `DrawX` / `DrawnRect` (where the letters are; nodes are often wider than their text).
  `E2eLayoutChecks` judges them: `Cut`, `Overlaps`, `HeaderProblem`, `ModeColours`.
- `ui:lang` layout: runs for the client language too (layout only). Cut labels in every window it reads, overlaps on the Characters
  list and page (Advanced closed and open), "Local instance" and its status uncut and apart. A shortened text is a finding only
  when it starts a label or a format with a letter in its fixed start; anything else is listed as "Shortened, not judged".
  The page is the seeded `Echokraut Selftest 001`: real clip dialogue can start like a label.
- Mode button colours: `ui:engine-choice` idle (only the selected one gold, none greyed), `ui:voice-pack` during the
  download (all greyed, none gold) and after it. "Generate all missing" does not lock the buttons, the download does. A download
  that is over before the read fails the part, never a silent pass.
- `ui:list-click` (Windows only): Characters search 0 rows, then 10, then one real mouse click (`E2eMouse`, `SendInput`) on row 2;
  only the game's own hit test can open that page. The button goes down only while the game is in front, nothing covers the
  target, the hit test names the addon passed in, no Dalamud window wants the mouse, no modifier or button is held and the
  cursor did not move; it is always released and the cursor put back. `ClickAsync(addon, point, screen, ct)` answers an
  `E2eClickResult`: `Clicked`, `Refused` ("not judged, ...", before the press, may be repeated) or `Failed` (never repeat).
  `talk-click` uses the same mouse (`e2e-run-talk-click.md`).
- `ui:batch-voiceless` (same seed, clips without a pinned voice key; `E2eVoicelessVoices`): every voice disabled, "Generate all
  missing" on the three NPCs, the summary must name the first two and an ellipsis (`MaxNamesShown`), stand whole beside the counter, and 0 clips be saved. The disabled
  keys are in `E2eState.Marks` before the first write; they come back in `finally`, at the next start of the part, or in
  `CleanupStage`. `IsEnabled` alone is enough: a disabled narrator has no stand-in (`voice-pack.md`).
- Batch parts (`character-clips`, `character-volume`, `batch-voiceless`): the seed is written only after the list shows 0 rows of the
  earlier one. A reopened window lists its old rows until its load is through (seconds with some thousand NPCs after a
  harvest); their ids are gone and a batch on them finds no clip.
