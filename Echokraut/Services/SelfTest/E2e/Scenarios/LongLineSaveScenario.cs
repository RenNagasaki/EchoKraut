using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services.Queue;
using Echokraut.Services.SelfTest.Checks;

namespace Echokraut.Services.SelfTest.E2e.Scenarios;

/// <summary>
/// Local saving of long lines: two FC chat lines that share more than <see cref="AudioFileName.MaxStemLength"/>
/// normalized characters and differ only at the end. Each must get its own clip and its own hashed WAV; the second
/// must be generated, not loaded from the first's file. The run id leads the shared prefix so no earlier run's WAV hits.
/// </summary>
public sealed partial class LongLineSaveScenario : E2eScenario
{
    private const string ForbiddenChars = "?:\"<>*|";

    private readonly Configuration _config;
    private readonly E2eChatLines _lines;
    private readonly IVoiceMessageQueue _queue;
    private readonly IAudioPlaybackService _playback;
    private readonly E2eSelfTestSpeaker _speaker;

    public LongLineSaveScenario(Configuration config, E2eChatLines lines, IVoiceMessageQueue queue, IAudioPlaybackService playback,
        E2eSelfTestSpeaker speaker)
    {
        _config = config;
        _lines = lines;
        _queue = queue;
        _playback = playback;
        _speaker = speaker;
    }

    public override string Id => "local-save-long";
    public override TimeSpan Timeout => TimeSpan.FromMinutes(4);

    [GeneratedRegex("^.{111}_[0-9a-f]{8}$")]
    private static partial Regex HashedStemRegex();

    /// <summary>
    /// Run id + the test sentence (without chars invalid in Windows file names) repeated until the shared part is longer
    /// than <see cref="AudioFileName.MaxStemLength"/> normalized chars; the two lines end in " 1" and " 2".
    /// </summary>
    internal static (string First, string Second) Lines(string runId, string testText)
    {
        var sentence = new string(testText.Where(c => !ForbiddenChars.Contains(c)).ToArray()).Trim();
        var prefix = new StringBuilder(runId);
        while (AudioFileName.Normalize(prefix.ToString()).Length <= AudioFileName.MaxStemLength)
            prefix.Append(' ').Append(sentence);
        return ($"{prefix} 1", $"{prefix} 2");
    }

    public override async Task<SelfTestResult> RunAsync(E2eContext ctx, CancellationToken ct)
    {
        if (_lines.Unusable() is { } unusable) return unusable;
        if (!_config.SaveToLocal || string.IsNullOrWhiteSpace(_config.LocalSaveLocation))
            return SelfTestResult.Skip("Local saving is off in the E2E config.");
        var name = _lines.OwnName!;

        foreach (var option in ChatFcScenario.Options) E2eOptions.Set(ctx.State, _config, option, true);
        ctx.Save();
        VoiceMessage? first = null;
        VoiceMessage? second = null;
        string? firstWav = null;
        string? secondWav = null;
        var newCharacter = _lines.IsNewCharacter(name);
        var (firstText, secondText) = Lines(ctx.State.Id, _speaker.TestText);
        try
        {
            var entry = await _lines.PrintFcAndWaitAsync(firstText, ct).ConfigureAwait(false);
            if (entry == null) return E2eChatLines.FcLineNotQueued("first long");
            first = entry.Message;
            _lines.Record(ctx, first, newCharacter, name);
            if (first.LoadedLocally)
                return SelfTestResult.Fail("The first long line was already loaded from disk - a WAV of an earlier run was left behind.");
            if (await PlaybackWatch.WaitPlayedAsync(_queue, entry, "first long line", ct).ConfigureAwait(false) is { } notPlayed)
                return SelfTestResult.Fail(notPlayed);
            firstWav = await _lines.WaitForWavAsync(ctx, first, ct).ConfigureAwait(false);
            if (firstWav == null)
                return SelfTestResult.Fail($"No WAV within {E2eChatLines.WavWait.TotalSeconds:0} s after the first long line played.");

            entry = await _lines.PrintFcAndWaitAsync(secondText, ct).ConfigureAwait(false);
            if (entry == null) return E2eChatLines.FcLineNotQueued("second long");
            second = entry.Message;
            _lines.Record(ctx, second, false, name);
            // A generated second line writes its WAV even when a check below fails; listing it first lets RemoveTraces delete it.
            if (!second.LoadedLocally)
            {
                if (await PlaybackWatch.WaitPlayedAsync(_queue, entry, "second long line", ct).ConfigureAwait(false) is { } secondNotPlayed)
                    return SelfTestResult.Fail(secondNotPlayed);
                secondWav = await _lines.WaitForWavAsync(ctx, second, ct).ConfigureAwait(false);
            }
            if (second.VoiceClipId == first.VoiceClipId)
                return SelfTestResult.Fail($"Both long lines got the same clip {first.VoiceClipId}.");
            if (second.LoadedLocally)
                return SelfTestResult.Fail($"The second long line was loaded from {Path.GetFileName(firstWav)} instead of generated.");
            if (secondWav == null)
                return SelfTestResult.Fail($"No WAV within {E2eChatLines.WavWait.TotalSeconds:0} s after the second long line played.");

            if (!File.Exists(firstWav))
                return SelfTestResult.Fail($"The first WAV {Path.GetFileName(firstWav)} is gone after the second line.");
            foreach (var wav in new[] { firstWav, secondWav })
            {
                var stem = Path.GetFileNameWithoutExtension(wav);
                if (!HashedStemRegex().IsMatch(stem))
                    return SelfTestResult.Fail($"WAV stem '{stem}' is not {AudioFileName.HashedPrefixLength} chars + '_' + {AudioFileName.HashLength} hex.");
            }
            if (string.Equals(Path.GetFullPath(firstWav), Path.GetFullPath(secondWav), StringComparison.OrdinalIgnoreCase))
                return SelfTestResult.Fail($"Both long lines were saved to {Path.GetFileName(firstWav)}.");
            return SelfTestResult.Pass(
                $"Two long lines generated as clips {first.VoiceClipId} and {second.VoiceClipId}, saved as {Path.GetFileName(firstWav)} and {Path.GetFileName(secondWav)}.");
        }
        finally
        {
            if (ct.IsCancellationRequested)
            {
                _playback.StopPlaying(first);
                _playback.StopPlaying(second);
            }
            E2eOptions.Restore(ctx.State, _config, ChatFcScenario.Options);
            _lines.RemoveTraces(ctx, second, secondWav, false, _lines.OwnName ?? name);
            _lines.RemoveTraces(ctx, first, firstWav, newCharacter, _lines.OwnName ?? name);
            ctx.Save();
        }
    }
}
