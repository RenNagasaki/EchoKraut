using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Services.Queue;
using Echokraut.Services.SelfTest.Checks;
using Echokraut.Services.SelfTest.E2e.Scenarios;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// One FC chat line of the own character, played and saved as a WAV (self-test speech is never saved). The caller turns
/// the chat options on. The WAV, the clip row and a new character are removed again; the folder stays for the caller.
/// </summary>
public sealed class E2eSavedChatLine(E2eChatLines lines, IVoiceMessageQueue queue, IAudioPlaybackService playback,
    E2eSelfTestSpeaker speaker)
{
    /// <summary>The path the WAV was written to, or why none was.</summary>
    public async Task<(string? Wav, string? Error)> SaveAsync(E2eContext ctx, CancellationToken ct)
    {
        if (lines.Unusable() is { } unusable) return (null, unusable.Detail);
        var name = lines.OwnName!;
        var newCharacter = lines.IsNewCharacter(name);
        VoiceMessage? message = null;
        string? wav = null;
        try
        {
            var entry = await lines.PrintFcAndWaitAsync($"{speaker.TestText} {ctx.State.Id}", ct).ConfigureAwait(false);
            if (entry == null) return (null, E2eChatLines.FcLineNotQueued("saved").Detail);
            message = entry.Message;
            lines.Record(ctx, message, newCharacter, name);
            if (await PlaybackWatch.WaitPlayedAsync(queue, entry, "saved line", ct).ConfigureAwait(false) is { } notPlayed)
                return (null, notPlayed);
            wav = await lines.WaitForWavAsync(ctx, message, ct).ConfigureAwait(false);
            return wav == null ? (null, $"no WAV within {E2eChatLines.WavWait.TotalSeconds:0} s after the line played") : (wav, null);
        }
        finally
        {
            if (message != null && ct.IsCancellationRequested) playback.StopPlaying(message);
            lines.RemoveTraces(ctx, message, wav, newCharacter, name);
            ctx.Save();
        }
    }
}
