using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public class ChatTalkHelperTests
{
    [Fact]
    public void SpeakerName_SenderNotNearby_IsTheNameFromTheChatLine()
    {
        Assert.Equal("Far Away", ChatTalkHelper.SpeakerName(null, "Far Away").TextValue);
    }

    [Fact]
    public void SpeakerName_SenderNearby_IsTheNameOfTheGameObject()
    {
        var speaker = new Mock<IGameObject>();
        speaker.SetupGet(s => s.Name).Returns(new SeString().Append("Near By"));

        Assert.Equal("Near By", ChatTalkHelper.SpeakerName(speaker.Object, "Near ByShiva").TextValue);
    }

    [Theory]
    [InlineData("\uE090Far Away", "Far Away")]
    [InlineData("\uE097Far Away", "Far Away")]
    [InlineData("Far Away", "Far Away")]
    [InlineData("\uE090", "")]
    [InlineData("", "")]
    public void StripPartySymbol_RemovesOnlyALeadingGameSymbol(string sender, string expected)
    {
        Assert.Equal(expected, TalkTextHelper.StripPartySymbol(sender));
    }
}
