using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Game;
using Dalamud.Game.Text;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e.Scenarios;
using Echotools.Logging.Enums;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public sealed partial class E2eScenariosTests
{
    // ── local-save-long ─────────────────────────────────────────────────────────────────────────

    private LongLineSaveScenario LongLineSave() => new(_config, Chat(), _queue, _playback.Object, Speaker());

    private static string LegacyStem(string text)
    {
        var normalized = AudioFileName.Normalize(text);
        return normalized.Length <= AudioFileName.MaxStemLength ? normalized : normalized[..AudioFileName.MaxStemLength];
    }

    /// <summary>
    /// Like generation + local saving: the WAV is named by <paramref name="stem"/>; a line whose WAV exists is loaded from
    /// it unless <paramref name="cacheWorks"/> is false. Clip ids count up from 9 unless <paramref name="sameClip"/>.
    /// Returns every WAV path the fake pipeline wrote.
    /// </summary>
    private List<string> LongLineSaveLikeThePipeline(Func<string, string>? stem = null, bool cacheWorks = true, bool sameClip = false)
    {
        stem ??= AudioFileName.Stem;
        _state.Id = $"e2e{Guid.NewGuid():N}";
        _config.SaveToLocal = true;
        _config.LocalSaveLocation = Path.GetTempPath();
        string PathOf(string text) => Path.Combine(Path.GetTempPath(), stem(text) + ".wav");
        var written = new List<string>();
        var nextClip = 9;
        _audioFiles.Setup(a => a.GetLocalAudioPath(It.IsAny<string>(), It.IsAny<VoiceMessage>()))
            .Returns((string _, VoiceMessage m) => PathOf(m.OriginalText));
        _chatGui.Setup(c => c.Print(It.IsAny<XivChatEntry>()))
            .Callback((XivChatEntry e) =>
            {
                var text = e.Message.TextValue;
                var cached = cacheWorks && File.Exists(PathOf(text));
                var message = Enqueue(TextSource.Chat, text, _player, clipId: sameClip ? 9 : nextClip++);
                message.LoadedLocally = cached;
                if (cached) return;
                File.WriteAllText(PathOf(text), "x");
                written.Add(PathOf(text));
            });
        return written;
    }

    [Fact]
    public async Task LongLineSave_TwoHashedWavs_Passes_AndRemovesBothClipsAndWavs()
    {
        var written = LongLineSaveLikeThePipeline();
        StartPlayer();
        var r = await LongLineSave().RunAsync(Ctx(), Soon());
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(2, written.Distinct().Count());
        Assert.All(written, w => Assert.False(File.Exists(w)));
        Assert.Empty(_state.CreatedIds);
        _db.Verify(d => d.DeleteVoiceClip(9), Times.Once);
        _db.Verify(d => d.DeleteVoiceClip(10), Times.Once);
    }

    [Fact]
    public async Task LongLineSave_SameClipId_Fails_AndRemovesTheTraces()
    {
        var written = LongLineSaveLikeThePipeline(sameClip: true);
        StartPlayer();
        var r = await LongLineSave().RunAsync(Ctx(), Soon());
        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("Both long lines got the same clip 9.", r.Detail);
        Assert.All(written, w => Assert.False(File.Exists(w)));
        Assert.Empty(_state.CreatedIds);
        _db.Verify(d => d.DeleteVoiceClip(9), Times.Once);
    }

    [Fact]
    public async Task LongLineSave_SecondLoadedFromTheFirstsLegacyWav_Fails()
    {
        var written = LongLineSaveLikeThePipeline(stem: LegacyStem);
        StartPlayer();
        var r = await LongLineSave().RunAsync(Ctx(), Soon());
        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("The second long line was loaded from ", r.Detail);
        Assert.Single(written);
        Assert.False(File.Exists(written[0]));
        Assert.Empty(_state.CreatedIds);
        _db.Verify(d => d.DeleteVoiceClip(9), Times.Once);
    }

    [Fact]
    public async Task LongLineSave_LegacyStem_Fails()
    {
        var written = LongLineSaveLikeThePipeline(stem: LegacyStem, cacheWorks: false);
        StartPlayer();
        var r = await LongLineSave().RunAsync(Ctx(), Soon());
        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("WAV stem '", r.Detail);
        Assert.EndsWith("' is not 111 chars + '_' + 8 hex.", r.Detail);
        Assert.All(written, w => Assert.False(File.Exists(w)));
        Assert.Empty(_state.CreatedIds);
        _db.Verify(d => d.DeleteVoiceClip(9), Times.Once);
        _db.Verify(d => d.DeleteVoiceClip(10), Times.Once);
    }

    [Fact]
    public async Task LongLineSave_SavingOff_IsSkipped()
    {
        _config.SaveToLocal = false;
        var r = await LongLineSave().RunAsync(Ctx(), Soon());
        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        _chatGui.Verify(c => c.Print(It.IsAny<XivChatEntry>()), Times.Never);
    }

    [Fact]
    public async Task LongLineSave_NoFolder_IsSkippedWithoutForcingSavingOn()
    {
        _config.SaveToLocal = true;
        _config.LocalSaveLocation = " ";
        var r = await LongLineSave().RunAsync(Ctx(), Soon());
        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.True(_config.SaveToLocal);
        _chatGui.Verify(c => c.Print(It.IsAny<XivChatEntry>()), Times.Never);
    }

    [Theory]
    [InlineData(ClientLanguage.English)]
    [InlineData(ClientLanguage.German)]
    [InlineData(ClientLanguage.French)]
    [InlineData(ClientLanguage.Japanese)]
    public void LongLineSave_Lines_ShareMoreThanTheStemLength_AndDifferOnlyAtTheEnd(ClientLanguage language)
    {
        var (first, second) = LongLineSaveScenario.Lines("20261224-101500", Constants.TestMessage(language));
        var a = AudioFileName.Normalize(first);
        var b = AudioFileName.Normalize(second);
        var shared = a.Zip(b).TakeWhile(p => p.First == p.Second).Count();
        Assert.True(shared > AudioFileName.MaxStemLength, $"shared {shared}");
        Assert.Equal(a.Length - 1, shared);
        Assert.Equal(b.Length - 1, shared);
        Assert.StartsWith("20261224101500", a);
        Assert.DoesNotContain(first + second, c => "?:\"<>*|".Contains(c));
        Assert.NotEqual(AudioFileName.Stem(first), AudioFileName.Stem(second));
    }
}
