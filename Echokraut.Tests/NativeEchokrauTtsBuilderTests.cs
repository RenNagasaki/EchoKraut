using Echokraut.DataClasses;
using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests;

public class NativeEchokrauTtsBuilderTests
{
    [Fact]
    public void StatusLine_ShowsWhyTheLaunchEnded()
        => Assert.Equal("EchokrauTTS stopped: no model",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusLine(true, "bad path", "EchokrauTTS stopped: no model"));

    [Fact]
    public void StatusLine_BadPathComesFirst()
        => Assert.Equal("bad path",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusLine(false, "bad path", "EchokrauTTS stopped: no model"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void StatusLine_NothingToSay_IsHidden(string? launchFailure)
        => Assert.Null(NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusLine(true, "bad path", launchFailure));

    [Theory]
    [InlineData("Running with 16 diffusion steps", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OmniVoiceStatusShown_OnlyForANonEmptyText(string? status, bool expected)
        => Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusShown(status!));

    [Fact]
    public void LayoutKey_ChangesWhenTheStatusAppearsOrVanishes()
    {
        Assert.Equal("omnivoice|False|True|True|False", NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", false, true, true, false));
        Assert.Equal("omnivoice|True|True|True|False", NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", true, true, true, false));
    }

    [Fact]
    public void LayoutKey_ChangesWhenTheVersionLineAppearsOrVanishes()
        => Assert.NotEqual(
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", true, false, true, false),
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", true, true, true, false));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void VersionRowShown_FollowsTheLocalInstall(bool localInstall, bool expected)
    {
        var config = new Configuration();
        config.EchokrauTts.LocalInstall = localInstall;
        Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.VersionRowShown(config));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void EngineStorageButtonShown_OnlyWithALocalInstall(bool localInstall, bool expected)
    {
        var config = new Configuration();
        config.EchokrauTts.LocalInstall = localInstall;
        Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.EngineStorageButtonShown(config));
    }

    [Fact]
    public void LayoutKey_ChangesWithTheEngine()
        => Assert.NotEqual(
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, true, false),
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", false, true, true, false));

    // Frame order in both windows: IsShownFor (BeginFrame) -> Update (Stage) -> LayoutKey (Applied).
    [Fact]
    public void FrameLatch_StatusStagedInFrameN_IsVisibleAndKeyedTogetherInFrameNPlus1()
    {
        var latch = new NativeEchokrauTtsBuilder.FrameLatch();

        var visibleN = latch.BeginFrame();
        latch.Stage(true);
        var keyN = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false);

        var visibleN1 = latch.BeginFrame();
        latch.Stage(true);
        var keyN1 = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false);

        Assert.False(visibleN);
        Assert.Equal("omnivoice|False|True|True|False", keyN);
        Assert.True(visibleN1);
        Assert.Equal("omnivoice|True|True|True|False", keyN1);
    }

    [Fact]
    public void FrameLatch_StatusClearedInFrameN_HidesAndRekeysTogetherInFrameNPlus1()
    {
        var latch = new NativeEchokrauTtsBuilder.FrameLatch();
        latch.Stage(true);
        latch.BeginFrame();

        var visibleN = latch.BeginFrame();
        latch.Stage(false);
        var keyN = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false);

        var visibleN1 = latch.BeginFrame();
        var keyN1 = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false);

        Assert.True(visibleN);
        Assert.Equal("omnivoice|True|True|True|False", keyN);
        Assert.False(visibleN1);
        Assert.Equal("omnivoice|False|True|True|False", keyN1);
    }

    private static Configuration Config(bool developerMode, string modelUrl = "", string voicesUrl = "")
    {
        var config = new Configuration { DeveloperMode = developerMode };
        config.EchokrauTts.CustomModelUrl = modelUrl;
        config.EchokrauTts.CustomVoicesUrl = voicesUrl;
        return config;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void CustomDataShown_FollowsDeveloperMode(bool developerMode, bool expected)
        => Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.CustomDataShown(Config(developerMode)));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void TestInstallShown_NeedsTheZipAndDeveloperMode(bool available, bool developerMode, bool expected)
        => Assert.Equal(expected,
            NativeEchokrauTtsBuilder.LocalInstanceNodes.TestInstallShown(available, Config(developerMode)));

    [Theory]
    [InlineData(false, "https://example.org/model.zip", "", true)]
    [InlineData(false, "", "https://example.org/voices.zip", true)]
    [InlineData(false, "", "", false)]
    [InlineData(false, "   ", "", false)]
    [InlineData(true, "https://example.org/model.zip", "https://example.org/voices.zip", false)]
    public void CustomDataHintShown_OnlyWithDeveloperModeOffAndAStoredUrl(bool developerMode, string modelUrl,
                                                                          string voicesUrl, bool expected)
        => Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.CustomDataHintShown(
            Config(developerMode, modelUrl, voicesUrl)));

    [Fact]
    public void LayoutKey_ChangesWithDeveloperMode()
    {
        Assert.Equal("pocket|False|True|True|False",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, true, false));
        Assert.Equal("pocket|False|True|False|False",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, false, false));
    }

    [Fact]
    public void LayoutKey_ChangesWhenTheCustomDataHintAppears()
        => Assert.Equal("pocket|False|True|False|True",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, false, true));
}
