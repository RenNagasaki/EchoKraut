# Voice list of a slow remote server is loaded, never mixed up

Implementation plan: [2026-12-30-voice-list-slow-remote](../plans/2026-12-30-voice-list-slow-remote.md)

## Goal

A remote server that needs more than 5 s for its voice list speaks as well. The plugin never goes on with the list of another
server for good, and a late list never overwrites the voices of the connection chosen after it. The E2E run says when the game froze.

## Starting point

- Release candidate run 20261230-000124: `GET /samples` of the reference remote took 13-15 s (332 voices on slow storage, `/health`
  0.1 s). `EchokrauTtsBackend._httpClient` gives up after 5 s, `BackendService.MapVoices` then keeps the stored (local) voices, and
  every line got `404 sample not found`. Nothing retries: only "Test connection" or "Reload voices" does, with the same 5 s.
- The 5 s are in the code since the engine was added (`fed80ac`), so this is no regression of 0.21.0.0.
- `RefreshBackend` and `SetBackendType` can overlap (constructor, login, instance ready, engine switch, reload button, wipe). `MapVoices`
  deletes every stored voice the list does not name: a late list of the former server would delete the voices of the current one.
  A longer wait makes that window larger.
- `remote:switch` passed in that run although no list came: `E2eEngineWait.WaitForVoicesAsync` counts the voices left from local.
- `ready:omnivoice` froze the game for one frame (2458 ms, repeat run 20261230-012431: 1049 ms, limit 1000). No plugin work was logged
  in that time. The weights load onto the GPU for about 20 s before the engine is ready; whether the frame falls into that time is
  not known, the frame monitor keeps no time.
- Run 20261230-181948 (first run of the plan build): `remote:pipeline` hung for 180 s. Reproduced with real BASS: some audio arrived, then the
  stream went silent without closing. Nothing ends such a line, the queue waits until it is stopped. Unchanged since 0.20.0.2.

## Scope

- Voice list request of EchokrauTTS: up to 60 s for the answer (about four times the measured 13-15 s), but an unreachable host still
  fails after 5 s.
- One current voice list load, bound to engine, instance type and base URL. A load whose connection is no longer the chosen one
  writes nothing, whoever changed it (mode buttons, wizard, URL input, engine switch).
- Switching Local / Remote and finishing the wizard load the list by themselves; today neither does.
- Retry in the background while the load failed and the connection is still the same.
- E2E: the wait for voices counts only a list that really came; every freeze text names its time.
- A line whose audio stream goes silent for 30 s, breaks off or holds no data ends as failed, the next line plays (extension, developer OK
  2026-12-30).

## Out of scope

- The slow list itself: `list_samples` of the wrapper (repo `echokrautts`, own release).
- Why the stream went silent (server or network), a limit for the first byte, and the wrong count of buffered bytes (own plan).
- AllTalk's timeout; retry and guard apply to it because the code is shared.
- A new UI text for "voice list still loading".
- A load while the user types a URL: after an edit "Test" loads the list, as today.
- A fix for the freeze: its cause is not known yet. The measurement decides what comes next, with a separate OK.
- The stale refusal text in the wizard's bar after an engine change.

## Acceptance criteria

- [x] A voice list that answers after 15 s is applied. The connect limit is 5 s, the answer limit 60 s (checked as configured values).
- [x] A list that arrives after a newer refresh, or after engine, instance type or base URL changed anywhere, changes no stored voice and raises
  no `VoicesMapped`.
- [x] Two loads never write the voices at the same time.
- [x] Local -> Remote and a finished wizard load the list of the chosen connection without any further click.
- [x] After a failed load the plugin waits 5, 15, 30, then always 60 s between the end of one try and the next, until a list came, a newer
  load started, the connection changed or is off, or the plugin unloads; stored voices stay as they are meanwhile.
- [x] Only the first failure in a row is a warning in the log, the repeats are debug lines.
- [x] No voice list request and no wait for one runs on the framework thread; wiping the database and an engine that just got ready do
  not wait for it either.
- [x] `remote:switch` fails when no list came from the remote, also with voices left from the local engine.
- [x] Every "froze the game" text of the E2E report names the local start time of the longest frame.
- [x] A line whose audio stream brings no new byte for 30 s after its first one, breaks off or holds no audio is marked as failed with one
  warning; no file is saved, the dialogue is not advanced, and the next line plays. The in-game checks report such a line as failed.
- [x] One game run on the plan branch build passes `remote:switch`, `remote:generation`, `remote:pipeline` and `checks:remote` against the reference
  remote and ends with a passed `restore`. The report to the developer names how long the list took (below 5 s = slow case proven by unit
  tests only) and compares the time of an omnivoice freeze, if it comes again, with the installer log.
- [x] Quick verify green; changelog EN and DE name the fix; the release test plan names run and result.

## Post-merge checks

- Release candidate parts still open: `talk-click` with the developer at the PC, `ui:omnivoice-steps`, `ui:omnivoice-old-installer`. Engine uninstall and
  reinstall run inside stage `engine` of the run above; that result counts for the release test plan.

## Open questions

- What to do about the freeze: decided by the developer once its time is known.
