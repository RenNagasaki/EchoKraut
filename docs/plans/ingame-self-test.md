# In-game self-test

Status: implemented 2026-11-18 (v0.19.3.3). Code: `Echokraut/Services/SelfTest/`.

## Goal
Check the plugin inside the running game without quest progress — also on a Free Trial
character — so a release can be tested quickly, by hand or automated.

## What Dalamud offers
`ISelfTestRegistry` (plugin service, injected into `Plugin`'s ctor) takes `ISelfTestStep`s
(`Name`, `RunStep()` once per frame → `Waiting`/`Pass`/`Fail`, `CleanUp()`). They show up in
Dalamud's self-test window next to Dalamud's own steps. `RunStep` runs inside that ImGui window,
so drawing there is allowed. No third state: "skipped" shows as Pass in the window.

## Design
- `SelfTestCheck` (abstract, plain async, no Dalamud UI) — one per check. Same instance in two runners:
  - `DalamudSelfTestStep` (adapter for the window, draws the instruction of interactive checks),
  - `SelfTestService.RunAsync` behind `/ektest` (`/ektest all` = with the interactive ones):
    sequential, chat summary, JSON report `pluginConfigs/Echokraut/selftest/selftest-latest.json`
    plus one file per run (newest 20 kept).
- `SelfTestRunner.RunCheckAsync`: per-check timeout, exception → Fail, outer cancel → "Cancelled."
- `SelfTestCatalog.Build`: the list in run order. New checks go there.
- Details are English diagnostics (log + report); names and instructions are localized.

## Checks
| Id | What | Skipped when |
|---|---|---|
| `player` | logged in, player name + content id cached (framework thread) | — |
| `game-data` | 20 dialogue sheets + ENpcResident names in the client language | — |
| `database` | SQLite answers (clip count, muted dialogues) | — |
| `story-progress` | `ReachedPatchKey` known within 10 s | — |
| `backend` | fresh reachability probe + `CheckReady` | None mode |
| `voices` | enabled voices, default voice | None mode |
| `generation` | `IBackendService.GenerateVoice` directly, first 16 KB of audio, `NoCache` | None mode |
| `pipeline` | `IVoiceMessageProcessor.ProcessSelfTestSpeechAsync` → queue → BASS playback → DB log | None mode, plugin off |
| `sentence-continuation` | index builds and is not empty (`JoinableBoxCount`) | option off |
| `game-voice` | availability `Available` + `SelfCheckAsync` decodes one clip | opt-in off, AllTalk |
| `talk` / `bubble` / `chat` (interactive) | a real line of that source plays (queue polled) | that voicing off |

## Side effects — why the test leaves nothing behind
- `ProcessSelfTestSpeechAsync` is the same path as `ProcessSpeechAsync` (shared `ProcessCoreAsync`),
  with source `VoiceTest` and `VoiceMessage.IsSelfTest = true`:
  - never offered to Echolines (explicit `!selfTest` guard; `VoiceTest` is not reportable anyway),
  - `AudioPlaybackService.OnSourceEnded` does not save it → no WAV, no Drive upload, no generation row.
- The pipeline check deletes the throwaway character `Echokraut Selftest` and its voice-clip rows
  afterwards (cascade covers contexts). It never deletes a character with another name.
- **Threading**: the check starts the pipeline via `IFramework.RunOnFrameworkThread`, like the addon
  helpers. `ProcessCoreAsync` reads `ObjectTable.LocalPlayer`, which throws "Not on main thread!" from
  the thread pool (first in-game run 2026-11-21, `pipeline` was red for that reason only). An exception
  in the pipeline comes back as `SelfTestSpeech.Error` and is shown in the result, not guessed at.
- Game audio: `SelfCheckAsync` lives in `GameVoiceReferenceService` (still the only reader), runs only
  after the opt-in, decodes in memory and drops the PCM at once — only its length leaves the method.

## Not covered (and why)
- **BattleTalk / cutscene choices**: need a duty, FATE or story cutscene — not reliably reachable
  without progress. Stays in the manual checklist.
- **Lip sync, 3D position, auto-advance, cancel on advance**: need a real Talk addon; the interactive
  `talk` step plays a line but does not judge these. Manual checklist.
- **The addon hooks themselves** are only proven by the interactive steps.
- **Driving the character** (walking, opening quests): that is botting (ToS, ban risk) — deliberately not done.

## Automation (next step, not built)
The window-less run is the hook for it: log in (XIVLauncher auto-login, Free Trial character),
send `/ektest` (e.g. via an IPC call or a second plugin command), fetch `selftest-latest.json` over
ssh from the gaming PC and judge `Failed == 0`. A VPN does not reduce the ban risk of running
Dalamud (bans are per account; same PC and hardware); a separate account is the actual separation.
