using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Xunit;

namespace Echokraut.Tests;

public class DeveloperModeViewTests
{
    [Theory]
    [InlineData(false, false, "0:Settings|4:Backend")]
    [InlineData(false, true, "0:Settings|4:Backend|3:Logs")]
    [InlineData(true, false, "0:Settings|4:Backend|1:Voices|2:Phonetics")]
    [InlineData(true, true, "0:Settings|4:Backend|1:Voices|2:Phonetics|3:Logs")]
    public void TopTabs_FollowLiveGenerationAndDeveloperMode(bool liveGen, bool dev, string expected)
    {
        var tabs = DeveloperModeView.TopTabs(liveGen, dev);

        Assert.Equal(expected, string.Join("|", tabs.Select(t => $"{t.Index}:{t.LabelKey}")));
    }

    [Theory]
    [InlineData(OwnedWindowIds.GameDataTools)]
    [InlineData(OwnedWindowIds.GameVoiceCharacters)]
    [InlineData(OwnedWindowIds.GameVoiceCharacterDetail)]
    public void DevOnlyWindow_OpensOnlyWithDeveloperMode(string windowId)
    {
        Assert.Equal((true, false, true),
            (DeveloperModeView.IsDevOnlyWindow(windowId), DeveloperModeView.CanOpen(windowId, false), DeveloperModeView.CanOpen(windowId, true)));
    }

    [Fact]
    public void EngineStorage_IsNotDevOnly_AndOpensInBothModes()
    {
        Assert.Equal((false, true, true),
            (DeveloperModeView.IsDevOnlyWindow(OwnedWindowIds.EngineStorage),
             DeveloperModeView.CanOpen(OwnedWindowIds.EngineStorage, false),
             DeveloperModeView.CanOpen(OwnedWindowIds.EngineStorage, true)));
    }

    [Fact]
    public void UnknownOrMissingWindowId_IsNotDevOnly()
    {
        Assert.Equal((false, false), (DeveloperModeView.IsDevOnlyWindow(null), DeveloperModeView.IsDevOnlyWindow("EKSomethingElse")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShowsDevControls_FollowsTheSetting(bool dev)
    {
        Assert.Equal(dev, DeveloperModeView.ShowsDevControls(new Configuration { DeveloperMode = dev }));
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, false, false, false)]
    public void OperationRunning_IsTrueForEachRunningOperation(bool batch, bool package, bool gdtBusy, bool expected)
    {
        Assert.Equal(expected, DeveloperModeView.OperationRunning(batch, package, gdtBusy));
    }

    [Fact]
    public void GameDataToolsChatLine_PointsToTheDeveloperPage()
    {
        Assert.Equal("Game Data Tools are part of developer mode: Settings > Developer > Developer mode.",
            DeveloperModeView.GameDataToolsChatLine);
    }

    [Fact]
    public void NewTexts_AreTranslated()
    {
        LocAssert.Translated(
        [
            DeveloperModeView.CheckboxLabel,
            DeveloperModeView.CheckboxHint,
            DeveloperModeView.GameDataToolsChatLine,
            DeveloperModeView.CustomDataHint,
            "Failed - details in the Dalamud log (/xllog).",
            "Index build failed, details in the Dalamud log (/xllog).",
            "Replaces the voices in {0}.",
        ]);
    }
}
