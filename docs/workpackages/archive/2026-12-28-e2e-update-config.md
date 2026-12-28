# E2E part ui:update-config: update from a 0.20.0.0 config

Implementation plan: [2026-12-28-e2e-update-config](../plans/2026-12-28-e2e-update-config.md)

## Goal

Close the two update items of the 0.21.0.0 test plan (`docs/pre-release-ingame-checklist.md`, U4 last item and U5 last
item) with an unattended E2E part instead of a check by hand on a live install: after an update from 0.20.0.0
developer mode starts off, the 3D range keeps its stored value and the audio folder appears only with the first saved clip.

## Starting point

- An E2E run cannot start from a stored config: phase B of `reset` (`E2eStartupReset`) always wipes, and `ResetStage` requires `FirstTime`.
- `Configuration` between tag 0.20.0.0 and main 504f50c: `DeveloperMode` is the only new field; `Voice3DAudibleRange` and
  `LocalSaveLocation` are unchanged, no migration exists. Database schema is 8 in both.
- 0.20.0.0 created the audio folder after every played line (`CreateMissingLocalSaveLocation`), 0.21.0.0 only when a clip is saved
  (`AudioPlaybackService.OnSourceEnded`, `SaveToLocal` and not a self-test line).
- Mid-stage self-reloads exist (`E2eSelfReload.RequestReloadAsync`, used by the narrator scenario and `ui:changelog`).

## Scope

- `E2eStartupReset`: a third job in the ctor slot, applying a prepared config file before `GetPluginConfig`.
- Part `ui:update-config`, before `changelog`.
- A config written by the 0.20.0.0 classes as test fixture, which pins the list of fields added since.
- E2E docs and the two test plan items after a green run.

## Out of scope

- Running the real 0.20.0.0 plugin and then updating it (two deploys); the config is rebuilt from the field list of the tag.
- The changelog popup after an update (covered by `ui:changelog`).
- The other open items of the block (U1, U3, U6, U7), tag, release, push.

## Acceptance criteria

- [x] The prepared config is applied only on a dev load, only on an E2E config in phase `Stages`, only when this run asked for it and not from a stale state; every other case leaves `Echokraut.json` untouched (unit tests)
- [x] The fields the part removes are exactly the fields that `Configuration` has and the 0.20.0.0 fixture lacks (unit test)
- [x] `ui:update-config` fails when developer mode is on after the reload, when the range is not 47 %, when the folder exists before the first saved clip, or when it is missing after it (unit tests, one per case)
- [x] The part puts range, save location, developer mode and chat options back and removes its folder, also when no reload comes (unit tests)
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` is green
- [x] E2E run on the gaming PC with `preconditions,backup,reset,first-time,ui:update-config,restore`: 0 fail, `ui:update-config` pass, real config restored
- [x] U4 and U5 update items ticked with the run id, wording says E2E

## Post-merge checks

None.

## Open questions

None. The developer approved approach, deploy and E2E run in chat on 2026-12-28.
