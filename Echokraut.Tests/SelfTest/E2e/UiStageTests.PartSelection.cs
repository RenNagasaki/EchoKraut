using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>A request entry <c>ui:&lt;part&gt;</c> runs only the selected ui parts (the Mac run: <c>ui:host-platform</c>).</summary>
public partial class UiStageTests
{
    // No pre-filled ui parts (unlike OnlyPart): a part that ran although it was not selected must show up.
    private static E2eState Selecting(params string[] stages)
    {
        var s = E2eStateStoreTests.State();
        s.Request = s.Request with { Stages = stages };
        s.Phase = E2ePhase.Stages;
        s.ConfigIsE2e = true;
        s.StageResults.Add(new E2eStageReport(FirstTimeStage.StageId, SelfTestOutcome.Pass, "", 0));
        return s;
    }

    private static string[] UiResults(E2eState s) =>
        s.StageResults.Select(r => r.Id).Where(id => id.StartsWith(UiStage.StageId + ":")).ToArray();

    private Task<SelfTestResult> RunSelected(E2eState state) =>
        Stage("x.dll").RunAsync(new E2eContext(state, () => { }, _ => { }), CancellationToken.None);

    [Fact]
    public void Selection_APartEntryPutsTheUiStageInTheRun()
    {
        var request = E2eStateStoreTests.State().Request with { Stages = ["first-time", "ui:host-platform"] };

        Assert.True(Stage("x.dll").IsIn(request));
    }

    [Theory]
    [InlineData("ui:host-platform")]
    [InlineData("UI:Host-Platform")]
    public async Task Selection_HostPlatformOnly_RunsJustThatPart(string entry)
    {
        HostWindow(TestHost.MacOs);
        var state = Selecting("first-time", entry, "restore");

        var r = await RunSelected(state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(new[] { "ui:host-platform" }, UiResults(state));
        Assert.Equal(SelfTestOutcome.Pass, state.ResultOf("ui:host-platform")!.Outcome);
        Assert.Empty(_commandsRun);
    }

    [Fact]
    public void ListClickRunsOnTheListSeed_BatchVoicelessBeforeTheVoicePackReplacesTheVoices()
    {
        var ids = Stage("x.dll").PartIds.ToList();

        Assert.Equal(["panel-ends", "list-click", "search", "character-clips", "character-volume", "batch-voiceless", "voice-pack"],
            ids.GetRange(ids.IndexOf("panel-ends"), 7));
    }

    [Fact]
    public async Task Selection_UnknownPart_FailsBeforeAnyPartRuns()
    {
        HostWindow(TestHost.MacOs);
        var state = Selecting("ui:host-platform", "ui:nope");

        var r = await RunSelected(state);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("unknown ui part(s): nope; known: dev-off, host-platform, commands, ", r.Detail);
        Assert.EndsWith(", changelog.", r.Detail);
        Assert.Empty(UiResults(state));
    }

    [Fact]
    public async Task Selection_EmptyPartName_FailsAsUnknown()
    {
        var state = Selecting("ui:");

        var r = await RunSelected(state);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("unknown ui part(s): (empty); known: ", r.Detail);
        Assert.Empty(UiResults(state));
    }

    [Fact]
    public async Task Selection_TwoParts_RunInStageOrderNotRequestOrder()
    {
        HostWindow(TestHost.MacOs);
        _registered.Add(UiStage.Alias);
        var state = Selecting("ui:alias", "ui:host-platform");

        var r = await RunSelected(state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(new[] { "ui:host-platform", "ui:alias" }, UiResults(state));
        Assert.Equal("2 passed, 0 failed, 0 skipped.", r.Detail);
    }

    [Fact]
    public async Task Selection_RestartedStage_KeepsTheReportedPartAndRunsOnlyTheRest()
    {
        HostWindow(TestHost.MacOs);
        _registered.Add(UiStage.Alias);
        var state = Selecting("ui:host-platform", "ui:alias");
        state.StageResults.Add(new E2eStageReport(UiStage.PartId("host-platform"), SelfTestOutcome.Pass, "before the reload", 0));

        var r = await RunSelected(state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(new[] { "ui:host-platform", "ui:alias" }, UiResults(state));
        Assert.Equal("before the reload", state.ResultOf("ui:host-platform")!.Detail);
        Assert.Equal("2 passed, 0 failed, 0 skipped.", r.Detail);
    }
}
