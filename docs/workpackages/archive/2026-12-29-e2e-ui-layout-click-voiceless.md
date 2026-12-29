# E2E: page layout in four languages, gold mode button, real list click, voiceless batch summary

Implementation plan: [2026-12-29-e2e-ui-layout-click-voiceless](../plans/2026-12-29-e2e-ui-layout-click-voiceless.md)

## Goal

Close the open items of the 0.21.0.0 test plan that E2E can prove on the gaming PC: page layout in DE/FR/JA, the FR/JA
"Local instance" header, the gold text of the selected mode, one real mouse click on a filtered list row (KamiToolKit
`2e5f35e` changed the collision update there) and the batch summary that names voiceless NPCs. Nobody tests by hand.

## Starting point

- main = 85f6c9f, last E2E run 20261228-220102 (47 pass / 0 fail / 4 skipped).
- `ui:lang` checks the texts in the languages other than the client's, not their layout. The probe reports text, position,
  drawn size and clip, but no colour, no opacity and no ellipsis flag. A node with the ellipsis flag holds the already
  shortened text, so `OwnedWindowText.Overflows` never fires for it.
- List rows are opened by steps that call the handler. No E2E part sends mouse input; `SelectableNode` reacts to `MouseDown`.
- Greyed mode buttons follow `IBatchModeService` (harvest, voice pack, game voice index) or an engine install. "Generate
  missing" does not grey them, so the batch of that test plan item is the voice pack download.
- Disabling all voices gives no voiceless NPC while a voice carries `IsDefault`: `NarratorVoicePolicy.Resolve` returns the
  flagged default even when it is disabled, and `PickVoice` hands it out.

## Scope

- Probe: text colour, opacity and ellipsis flag per text.
- `ui:lang`: layout in all four languages, the client language included.
- `ui:engine-choice` and `ui:voice-pack`: colour of the mode buttons, idle and during the download.
- New parts `ui:list-click` and `ui:batch-voiceless`.
- Narrator rule (developer, 2026-12-29): the fallback is the selected narrator voice, without a pick an enabled `Narrator.wav`. When that voice
  is disabled there is no fallback. A disabled voice never speaks, neither for NPCs nor for lines without a speaker.
- Layout fixes for the findings of run 20261229-113110 (developer OK, 2026-12-29): the batch summary names at most two speakers and
  ends before the clip counter; "Clear logs" moves to the Developer tool row; no placeholder in the narrow ID filter; the German
  log tab reads "Cutscene".
- E2E run, test plan, coverage table, tester checklist, E2E docs.

## Out of scope

- Further product fixes for what the new checks find: reported with a proposal, a changed plan needs a new OK.
- "Clicking on a page during a dialogue never advances it" (needs a real Talk window), U3 Linux, U7 real AllTalk.
- Plan 2026-12-11-npc-identity-suggestions, tag, release, push.

## Acceptance criteria

- [x] `ui:lang` passes in the E2E run and its detail names EN, DE, FR and JA with a layout result each: no label cut off in any
  window of the round, no overlapping texts on the Characters list and page, "Local instance" and its status both shown,
  uncut and not overlapping.
- [x] `ui:engine-choice` passes: exactly the selected mode button has the gold text colour.
- [x] `ui:voice-pack` passes: during the download all mode buttons are greyed and none is gold; afterwards the selected one is gold again.
- [x] `ui:list-click` passes: after a search with no match and then one with ten matches, an OS mouse click on the second
  row opens the page of exactly that character.
- [x] `ui:batch-voiceless` passes: the summary equals `VoiceClipGenerationText.Summary` for 11 clips without a voice and names the
  first two of the three seeded NPCs with an ellipsis (developer OK, 2026-12-29), no clip is saved, and all voice rows equal their state from before.
- [x] Narrator rule: unit tests cover each case, and `scenarios:narrator` passes with the new expectation (switched off = no line).
- [x] Each new judgement has a unit test that fails on the defect it is meant to catch.
- [x] The run has no failed part, the real config is restored, and the test plan names the run id for each closed item.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` is green on the final tree.

## Open questions

None.
