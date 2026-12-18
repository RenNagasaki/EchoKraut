using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class ConfigCheckboxSyncTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstCall_NeedsWrite(bool value)
    {
        Assert.True(new ConfigCheckboxSync().NeedsWrite("VoiceDialogue", value));
    }

    [Fact]
    public void UnchangedValue_DoesNotNeedWrite()
    {
        var sync = new ConfigCheckboxSync();
        sync.NeedsWrite("VoiceDialogue", true);

        Assert.False(sync.NeedsWrite("VoiceDialogue", true));
    }

    [Fact]
    public void ChangedValue_NeedsWrite_ThenIsSettledAgain()
    {
        var sync = new ConfigCheckboxSync();
        sync.NeedsWrite("VoiceDialogue", true);

        Assert.Equal((true, false), (sync.NeedsWrite("VoiceDialogue", false), sync.NeedsWrite("VoiceDialogue", false)));
    }

    [Fact]
    public void Keys_AreTrackedSeparately()
    {
        var sync = new ConfigCheckboxSync();
        sync.NeedsWrite("VoiceDialogue", true);

        Assert.True(sync.NeedsWrite("VoiceBubble", true));
    }
}
