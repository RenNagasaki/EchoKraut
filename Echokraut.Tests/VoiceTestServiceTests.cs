using System;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echokraut.Services.Queue;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public sealed class VoiceTestServiceTests : IDisposable
{
    private const string Key = "Male_Hyur_Alphinaud";

    private readonly InMemoryVoiceStore _store = new();
    private readonly VoiceMessageQueue _queue = new(new FakeTimeProvider());
    private readonly Mock<IBackendService> _backend = new();
    private readonly Mock<IAudioPlaybackService> _playback = new();
    private readonly VoiceTestService _sut;
    private VoiceMessage? _sent;
    private int _stateChanges;

    public VoiceTestServiceTests()
    {
        _store.Add(Key);
        _store.Log.Setup(l => l.Start(It.IsAny<string>(), It.IsAny<TextSource>()))
            .Returns(new EchoEventId(7, TextSource.VoiceTest));
        _backend.Setup(b => b.CachedReachability).Returns(true);
        _backend.Setup(b => b.ProcessVoiceMessage(It.IsAny<VoiceMessage>()))
            .Callback<VoiceMessage>(m => { _sent = m; _queue.Enqueue(m, true); });
        _playback.Setup(p => p.ClearQueue(It.IsAny<TextSource>()))
            .Callback<TextSource>(s => _queue.CancelBySource(s));
        var volume = new Mock<IVolumeService>();
        volume.Setup(v => v.GetVoiceVolume(It.IsAny<EKEventId>())).Returns(1f);
        var clientState = new Mock<IClientState>();
        clientState.Setup(c => c.ClientLanguage).Returns(ClientLanguage.English);

        _sut = new VoiceTestService(_store.Log.Object, volume.Object, _backend.Object, _playback.Object,
            clientState.Object, new Mock<IGameObjectService>().Object, new Configuration(), _store.NpcData,
            _queue);
        _sut.TestStateChanged += () => _stateChanges++;
    }

    public void Dispose()
    {
        _queue.Dispose();
        _store.Dispose();
    }

    [Fact]
    public void TestVoice_AfterAVoiceTestQueueClear_SentMessageIsNotObsolete()
    {
        _playback.Object.ClearQueue(TextSource.VoiceTest);

        _sut.TestVoice(_store.Fresh(Key));

        Assert.NotNull(_sent);
        Assert.False(_queue.IsObsolete(_sent!));
    }

    private static VoiceMessage TalkLine() => new()
    {
        Text = "Well met.",
        OriginalText = "Well met.",
        Source = TextSource.AddonTalk,
        Speaker = new NpcMapData(ObjectKind.EventNpc) { Name = "Tataru" },
        EventId = new EKEventId(9, TextSource.AddonTalk),
    };

    private void StartSample()
    {
        _sut.TestVoice(_store.Fresh(Key));
        _stateChanges = 0;
    }

    private void Report(VoiceMessage? message) => _playback.Raise(p => p.CurrentMessageChanged += null, message);

    [Fact]
    public void IsTestingVoice_AnotherInstanceWithTheSameKey_IsTrue()
    {
        StartSample();

        Assert.True(_sut.IsTestingVoice(_store.Fresh(Key)));
        Assert.Equal(Key, _sut.TestingKey);
        Assert.False(_sut.IsTestingVoice(new EchokrautVoice { BackendVoice = "Female_Elezen_Ysayle" }));
    }

    [Fact]
    public void StopVoice_WhileTheOwnSamplePlays_StopsOnlyTheSample()
    {
        var talk = TalkLine();
        StartSample();
        Report(talk);
        Report(_sent);

        _sut.StopVoice();

        _playback.Verify(p => p.StopPlaying(_sent), Times.Once);
        _playback.Verify(p => p.StopPlaying(talk), Times.Never);
        _playback.Verify(p => p.ClearQueue(It.IsAny<TextSource>()), Times.Never);
        Assert.Null(_sut.TestingKey);
        Assert.Equal(1, _stateChanges);
    }

    [Fact]
    public void StopVoice_DuringGeneration_MakesTheSampleObsolete_AndClearsTheState()
    {
        StartSample();

        _sut.StopVoice();

        Assert.True(_queue.IsObsolete(_sent!));
        _playback.Verify(p => p.StopPlaying(It.IsAny<VoiceMessage>()), Times.Never);
        Assert.Null(_sut.TestingKey);
        Assert.Null(_sut.TestingVoice);
    }

    [Fact]
    public void StopVoice_WithoutASample_StopsNothing()
    {
        Report(TalkLine());

        _sut.StopVoice();

        _playback.Verify(p => p.StopPlaying(It.IsAny<VoiceMessage>()), Times.Never);
        _playback.Verify(p => p.ClearQueue(It.IsAny<TextSource>()), Times.Never);
        Assert.Equal(0, _stateChanges);
    }

    [Fact]
    public void NpcLineEvents_WhileTheSampleIsGenerating_KeepTheState()
    {
        StartSample();

        Report(TalkLine());
        Report(null);

        Assert.Equal(Key, _sut.TestingKey);
        Assert.Equal(0, _stateChanges);
    }

    [Fact]
    public void OwnSampleEnding_ClearsTheState_AndRaisesTestStateChangedOnce()
    {
        StartSample();
        Report(_sent);
        Assert.Equal(Key, _sut.TestingKey);

        Report(null);
        Report(null);

        Assert.Null(_sut.TestingKey);
        Assert.Equal(1, _stateChanges);
    }

    [Fact]
    public void Refresh_OwnEntryFailed_EndsTheStateOnce()
    {
        StartSample();
        _queue.TryDequeuePendingGeneration(out var entry);
        _queue.MarkAsGenerating(entry!.Id);
        _queue.MarkAsFailed(entry.Id, new InvalidOperationException("engine down"));

        _sut.Refresh();
        _sut.Refresh();

        Assert.Null(_sut.TestingKey);
        Assert.Equal(1, _stateChanges);
    }

    [Fact]
    public void Refresh_OwnSampleDroppedByAVoiceTestQueueClear_EndsTheState()
    {
        StartSample();
        _queue.CancelBySource(TextSource.VoiceTest);

        _sut.Refresh();

        Assert.Null(_sut.TestingKey);
        Assert.Equal(1, _stateChanges);
    }

    [Fact]
    public void Refresh_WhileGenerating_KeepsTheState()
    {
        StartSample();
        _queue.TryDequeuePendingGeneration(out var entry);
        _queue.MarkAsGenerating(entry!.Id);

        _sut.Refresh();

        Assert.Equal(Key, _sut.TestingKey);
        Assert.Equal(0, _stateChanges);
    }

    [Fact]
    public void TestVoice_AnotherVoiceWhileOneIsGenerating_DropsTheFirst_AndTestsTheSecond()
    {
        _store.Add("Female_Elezen_Ysayle");
        StartSample();
        var first = _sent!;

        _sut.TestVoice(_store.Fresh("Female_Elezen_Ysayle"));

        Assert.True(_queue.IsObsolete(first));
        Assert.False(_queue.IsObsolete(_sent!));
        Assert.Equal("Female_Elezen_Ysayle", _sut.TestingKey);
    }
}
