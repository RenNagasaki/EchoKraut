using System.Collections.Generic;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// Which queues an advance or a close flushes. The published speaker lags behind the addon now that lines are
/// processed off the framework thread, so the caller's own source is always flushed.
/// </summary>
public class AddonCancelServiceTests
{
    private readonly Mock<IAudioPlaybackService> _playback = new();
    private readonly List<TextSource> _cleared = new();
    private readonly AddonCancelService _sut;

    public AddonCancelServiceTests()
    {
        _playback.Setup(p => p.ClearQueue(It.IsAny<TextSource>())).Callback<TextSource>(_cleared.Add);
        _sut = new AddonCancelService(_playback.Object, new Mock<ILipSyncHelper>().Object, new Mock<ILogService>().Object);
    }

    private static VoiceMessage Published(TextSource source) => new() { Source = source, EventId = new EKEventId(1, source) };

    [Fact]
    public void TalkAdvance_WhileASelectStringLineIsPublished_FlushesTalkAndSelectString()
    {
        var message = Published(TextSource.AddonSelectString);

        _sut.Cancel(message, TextSource.AddonTalk);

        Assert.Equal(new[] { TextSource.AddonTalk, TextSource.AddonSelectString }, _cleared);
        _playback.Verify(p => p.StopPlaying(message), Times.Once);
    }

    [Fact]
    public void Advance_MessageOfTheSameSource_FlushesItOnce()
    {
        _sut.Cancel(Published(TextSource.AddonBattleTalk), TextSource.AddonBattleTalk);

        Assert.Equal(new[] { TextSource.AddonBattleTalk }, _cleared);
    }

    [Fact]
    public void Close_FlushesOnlyTheClosingSource()
    {
        _sut.Cancel(Published(TextSource.AddonSelectString), TextSource.AddonTalk, dialogClosed: true);

        Assert.Equal(new[] { TextSource.AddonTalk }, _cleared);
    }

    [Fact]
    public void Advance_WithoutAPublishedMessage_FlushesTheCallersSource_StopsNothing()
    {
        _sut.Cancel(null, TextSource.AddonCutsceneSelectString);

        Assert.Equal(new[] { TextSource.AddonCutsceneSelectString }, _cleared);
        _playback.Verify(p => p.StopPlaying(It.IsAny<VoiceMessage?>()), Times.Never);
    }
}
