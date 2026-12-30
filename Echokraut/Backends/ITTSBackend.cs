using System;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Backend
{
    public interface ITTSBackend
    {
        /// <summary>
        /// The engine's voice list; blocks until it answered, failed or <paramref name="ct"/> was cancelled.
        /// Null = no list (failed, timed out or cancelled), distinct from an empty one. A failure is logged at
        /// debug only: the caller knows whether it is a repeat and writes the warning.
        /// </summary>
        List<string>? GetAvailableVoices(EKEventId eventId, CancellationToken ct);

        /// <summary>
        /// Synthesises <paramref name="voiceLine"/>. <paramref name="onJobStarted"/> is invoked as
        /// soon as the engine reports an id for this request (EchokrauTTS' <c>X-Job-Id</c>), so the
        /// caller can abort exactly this job later — see <see cref="StopGenerating"/>. Backends
        /// without a per-job handle simply never call it.
        /// <para><paramref name="reference"/> (EchokrauTTS only): an in-memory game-voice reference
        /// that replaces <paramref name="voice"/> for this request. AllTalk ignores it — its API
        /// only takes file names (plan game-voice-reference §2.4) — and the caller never passes one
        /// there (<c>GameVoiceReferenceService</c> is locked to EchokrauTTS).</para>
        /// </summary>
        Task<Stream?> GenerateAudioStreamFromVoice(EKEventId eventId, VoiceMessage voiceLine, string voice, ClientLanguage language, Action<string>? onJobStarted = null, InlineVoiceReference? reference = null);

        Task<string> CheckReady(EKEventId eventId);

        /// <summary>
        /// Aborts a running synthesis. <paramref name="jobId"/> identifies the request to cancel;
        /// the caller owns it (see <c>GenerateAudioStreamFromVoice</c>'s <c>onJobStarted</c>)
        /// because a backend-side "last job" field points at the wrong request as soon as the next
        /// line starts, and is lost entirely when the backend instance is recreated. Backends with
        /// a global stop endpoint ignore it.
        /// </summary>
        Task StopGenerating(EKEventId eventId, string? jobId = null);
    }
}
