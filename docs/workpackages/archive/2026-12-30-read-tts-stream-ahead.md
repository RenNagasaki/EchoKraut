# Lines no longer stay silent after a long wait: read the TTS stream into memory at once

Implementation plan: [2026-12-30-read-tts-stream-ahead](../plans/2026-12-30-read-tts-stream-ahead.md)

## Goal

A generated line plays completely no matter how long it waits in the playback queue. Today the audio stays in the network buffers
until the line plays, and Windows throws it away when the wait is long.

## Starting point

- Tester log 2026-12-30 (wrapper 0.0.4.3, plugin before 0.21.0.0): 4 lines failed in `PlayAudioAsync` with "An existing connection was
  forcibly closed by the remote host" after 188 to 207 s in the queue.
- `EchokrauTtsBackend.MaterializeAudioStream(streaming: true)` (used by both backends) returns a `ReadSeekableStream` over the live
  response. Nothing reads it before `Live3DAudioEngine.ResolveInputFormat` at playback.
- Cause, reproduced on Windows 2026-12-30 with a stand-in server (uvicorn 0.55.0, same as the wrapper) and a raw socket client: uvicorn
  closes the connection 5 s after the body was handed over (`timeout_keep_alive` default); the connection is later reset with audio
  still unread. Unread for 60 to 240 s: 9 of 25 reset with 5 s, 0 of 25 with 600 s. Read after 2 s: 10 of 10 complete. Some resets hit
  in the middle of the audio. Not run: the real wrapper and the plugin's `HttpClient`.
- `0135d93` (unreleased) ends such a line as failed with one warning. The line is still not heard.
- `ReadSeekableStream` allocates 2 MB per line at once, reports that size as `Length`, and keeps only 2 MB (44.7 s) for the way back.

## Scope

- New `ReadAheadStream`: reads the response into memory from the moment it exists, serves playback and saving from that memory.
- `MaterializeAudioStream(streaming: true)` returns it; this covers EchokrauTTS and AllTalk, live lines, samples, batch and self-test.
- `ReadSeekableStream` is removed: its only production use is replaced.
- No dropped line keeps its read: `VoiceMessageQueue` disposes the streams of the lines it drops (`CancelAll`, its `Dispose`, a result that
  arrives after the cancel), `AudioPlaybackService` those of failed lines and of lines that become ready while it shuts down.
- The WAV header parser of `Live3DAudioEngine` waits for a header that arrives in parts instead of relying on `Length`.
- Changelog 0.21.0.0 EN/DE, docs, release test plan.

## Out of scope

- Wrapper keep-alive (`--timeout-keep-alive 600`): own small change in the wrapper repo, helps plugins already installed. Neither change
  needs the other.
- The known wrong count of `BASS_StreamPutData`.
- Streaming off: reading is unchanged (it already takes the whole answer at once); only the dispose during a save is fixed for both.
- An upper limit for the memory of one line. Accepted risk: a remote server that never stops sending fills the memory until the line is
  skipped or ends.
- Lines cancelled by source (dialogue advanced) keep downloading until the playback loop takes them out, i.e. until the current line ends.
- Raising the number of parallel generations or changing the queue order.

## Acceptance criteria

- [x] The response is read to its end without anyone reading the result; read later, it delivers every byte, also after the server is gone
- [x] The first bytes are readable while the server is still sending (streaming still starts before the clip is complete)
- [x] A stream that breaks off or goes silent delivers what arrived, then every further read fails with the original exception; the line ends as `Failed` and the next one plays (real BASS, Windows)
- [x] Disposing the stream stops the background read, disposes the response and releases a blocked reader; received audio stays readable
- [x] A save that is still running when the line ends writes the whole clip, with streaming on and off (real BASS, Windows)
- [x] A WAV answer with 22050 Hz whose header arrives in two parts is recognised as 22050 Hz
- [x] After `CancelAll`, and after queue and playback service are disposed in the order of the plugin unload, no stream of a waiting line is undisposed
- [x] `ReadSeekableStream` no longer exists in production and test code
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` is green, and the real-BASS tests of `AudioPlaybackServiceTests` are green on Windows

## Post-merge checks

- In the game on Windows: a line that waited more than 4 minutes in the queue plays completely (release test plan item, run by the developer
  or an E2E run). Until then the item stays open.

## Open questions

None.
