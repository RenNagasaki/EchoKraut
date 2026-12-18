using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Xunit;

namespace Echokraut.Tests;

public class DeveloperModeViewTests
{
    [Theory]
    [InlineData(false, false, "5:Home|6:Characters|4:Engine|0:Settings")]
    [InlineData(false, true, "5:Home|6:Characters|4:Engine|0:Settings|3:Developer")]
    [InlineData(true, false, "5:Home|6:Characters|1:Voices|4:Engine|0:Settings")]
    [InlineData(true, true, "5:Home|6:Characters|1:Voices|4:Engine|0:Settings|3:Developer")]
    public void MainTabs_FollowLiveGenerationAndDeveloperMode(bool liveGen, bool dev, string expected)
    {
        var tabs = DeveloperModeView.MainTabs(liveGen, dev);

        Assert.Equal(expected, string.Join("|", tabs.Select(t => $"{t.Index}:{t.LabelKey}")));
    }

    [Fact]
    public void MainTabIndices_AreDistinctPanels()
    {
        int[] indices = [DeveloperModeView.HomeTab, DeveloperModeView.CharactersTab, DeveloperModeView.VoicesTab,
            DeveloperModeView.BackendTab, DeveloperModeView.SettingsTab, DeveloperModeView.DeveloperTab];
        Assert.Equal(new[] { 5, 6, 1, 4, 0, 3 }, indices);
        Assert.Equal(DeveloperModeView.HomeTab, DeveloperModeView.DefaultTab);
    }

    [Fact]
    public void MainTabLabels_AreTranslated()
    {
        LocAssert.Translated(DeveloperModeView.MainTabs(liveGen: true, developerMode: true).Select(t => t.LabelKey));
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
    public void GameDataToolsChatLine_PointsToTheDeveloperModePage()
    {
        Assert.Equal("Game Data Tools are part of developer mode: Settings > Developer mode.",
            DeveloperModeView.GameDataToolsChatLine);
        Assert.Equal(SettingsPageView.TitleKeyOf(SettingsPageView.Developer), DeveloperModeView.CheckboxLabel);
    }

    [Fact]
    public void CheckboxHint_NamesTheDeveloperTab()
    {
        Assert.Equal("Shows maintainer tools: Developer tab (logs, Game Data Tools), custom engine data.", DeveloperModeView.CheckboxHint);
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
