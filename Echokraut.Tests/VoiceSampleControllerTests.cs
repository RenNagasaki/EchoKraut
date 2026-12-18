using System;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echokraut.Windows.Native;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public sealed class VoiceSampleControllerTests : IDisposable
{
    private const string Key = "Male_Hyur_A";

    private readonly InMemoryVoiceStore _store = new();
    private readonly Mock<IVoiceTestService> _voiceTest = new();
    private string? _testingKey;
    private string? _currentKey = Key;
    private readonly VoiceSampleController _sut;

    public VoiceSampleControllerTests()
    {
        _store.Add(Key);
        _voiceTest.Setup(v => v.TestingKey).Returns(() => _testingKey);
        _voiceTest.Setup(v => v.TestVoice(It.IsAny<EchokrautVoice>()))
            .Callback<EchokrautVoice>(v => _testingKey = v.BackendVoice);
        _voiceTest.Setup(v => v.StopVoice()).Callback(() => _testingKey = null);
        _sut = new VoiceSampleController(_voiceTest.Object, _store.NpcData, () => _currentKey);
    }

    public void Dispose()
    {
        _sut.Dispose();
        _store.Dispose();
    }

    [Fact]
    public void Click_TestsTheVoiceOfTheCurrentKey()
    {
        _sut.Click(liveGeneration: true);

        _voiceTest.Verify(v => v.TestVoice(It.Is<EchokrautVoice>(e => e.BackendVoice == Key)), Times.Once);
        _voiceTest.Verify(v => v.StopVoice(), Times.Never);
    }

    [Fact]
    public void Click_WhileTestingThisKey_Stops()
    {
        _sut.Click(true);

        _sut.Click(true);

        _voiceTest.Verify(v => v.StopVoice(), Times.Once);
        _voiceTest.Verify(v => v.TestVoice(It.IsAny<EchokrautVoice>()), Times.Once);
    }

    [Fact]
    public void StopIfOwn_AnotherKeyIsTesting_DoesNotStop()
    {
        _testingKey = "Female_Elezen_B";

        _sut.StopIfOwn();

        _voiceTest.Verify(v => v.StopVoice(), Times.Never);
    }

    [Fact]
    public void StopIfOwn_ThisKeyIsTesting_Stops()
    {
        _testingKey = "male_hyur_a";

        _sut.StopIfOwn();

        _voiceTest.Verify(v => v.StopVoice(), Times.Once);
    }

    [Fact]
    public void NoKey_DisabledAndClickDoesNothing()
    {
        _currentKey = null;

        Assert.False(_sut.IsEnabled(true));
        _sut.Click(true);

        _voiceTest.Verify(v => v.TestVoice(It.IsAny<EchokrautVoice>()), Times.Never);
    }

    [Fact]
    public void KeyNotInTheVoiceList_ClickDoesNothing()
    {
        _currentKey = "Male_Hyur_Gone";

        _sut.Click(true);

        _voiceTest.Verify(v => v.TestVoice(It.IsAny<EchokrautVoice>()), Times.Never);
    }

    [Fact]
    public void NoLiveGeneration_DisabledAndClickDoesNothing()
    {
        Assert.False(_sut.IsEnabled(false));
        Assert.True(_sut.IsEnabled(true));

        _sut.Click(false);

        _voiceTest.Verify(v => v.TestVoice(It.IsAny<EchokrautVoice>()), Times.Never);
    }

    [Fact]
    public void LabelKey_StopWhileTestingThisKey_PlayAfterTheStateCleared()
    {
        Assert.Equal("Play voice sample", _sut.LabelKey);

        _sut.Click(true);
        Assert.Equal("Stop", _sut.LabelKey);

        _testingKey = null;
        Assert.Equal("Play voice sample", _sut.LabelKey);
    }

    [Fact]
    public void LabelKey_AnotherVoiceTesting_IsPlay()
    {
        _testingKey = "Female_Elezen_B";

        Assert.Equal("Play voice sample", _sut.LabelKey);
    }

    [Fact]
    public void Dirty_SetByTestStateChanged_ClearedOnRead()
    {
        Assert.False(_sut.Dirty);

        _voiceTest.Raise(v => v.TestStateChanged += null);

        Assert.True(_sut.Dirty);
        Assert.False(_sut.Dirty);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        _sut.Dispose();

        _voiceTest.Raise(v => v.TestStateChanged += null);

        Assert.False(_sut.Dirty);
    }

}
