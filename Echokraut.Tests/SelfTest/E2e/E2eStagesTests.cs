using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Moq;
using Xunit;
using static Echokraut.Tests.SelfTest.SelfTestFixtures;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>PreconditionsStage, ChecksStage, ReloadSpikeStage.</summary>
public class E2eStagesTests
{
    private static readonly Func<string, (bool, string)> AnyPathValid = _ => (true, "");
    private readonly List<string> _progress = new();
    private int _saves;

    private E2eContext Ctx(E2eState? state = null) =>
        new(state ?? E2eStateStoreTests.State(), () => _saves++, _progress.Add);

    private static Mock<IE2eGameProbe> Probe(E2eGameSnapshot snapshot)
    {
        var probe = new Mock<IE2eGameProbe>();
        probe.Setup(p => p.SnapshotAsync()).ReturnsAsync(snapshot);
        return probe;
    }

    private static readonly E2eGameSnapshot Ready = new(true, "Tataru Taru", false, false, false, false);

    private static PreconditionsStage Pre(E2eGameSnapshot snapshot, bool isDev = true, Configuration? config = null) =>
        new(Probe(snapshot).Object, config ?? new Configuration(), isDev, new E2eRootGuardTests.FakeFs(), AnyPathValid);

    [Fact]
    public async Task Preconditions_AllFine_Pass()
    {
        var r = await Pre(Ready).RunAsync(Ctx(), CancellationToken.None);
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
    }

    [Fact]
    public async Task Preconditions_ReportsEveryProblem()
    {
        var r = await Pre(new E2eGameSnapshot(false, "", true, true, true, true), isDev: false)
            .RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        foreach (var expected in new[] { "dev load", "not logged in", "cutscene", "duty", "Talk window", "BattleTalk" })
            Assert.Contains(expected, r.Detail);
    }

    [Fact]
    public async Task Preconditions_ConfigAlreadyOnTheE2eRoot_Fail()
    {
        var config = new Configuration { TtsInstallRoot = @"E:\EkE2E" };
        var r = await Pre(Ready, config: config).RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("overlaps", r.Detail);
    }

    [Fact]
    public async Task Preconditions_PreviousRunLeftE2eConfig_Fail()
    {
        var state = E2eStateStoreTests.State();
        state.Marks[PreconditionsStage.PreviousConfigIsE2eMark] = "true";

        var r = await Pre(Ready).RunAsync(Ctx(state), CancellationToken.None);

        Assert.Contains("restore.ps1", r.Detail);
    }

    [Fact]
    public void Preconditions_EndTheRunUnlessPass() => Assert.True(Pre(Ready).AbortsRunUnlessPass);

    [Fact]
    public async Task Checks_RunsOnlyAutomaticOnes_ReportsEachAsProgress()
    {
        var interactive = FakeCheck.Returning("talk", SelfTestResult.Pass(""), interactive: true);
        var stage = new ChecksStage("checks", [
            FakeCheck.Returning("player", SelfTestResult.Pass("ok")),
            FakeCheck.Returning("voices", SelfTestResult.Skip("none")),
            interactive,
        ], ["preconditions"]);

        var r = await stage.RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal("1 passed, 0 failed, 1 skipped.", r.Detail);
        Assert.Equal(0, interactive.Runs);
        Assert.Equal(2, _progress.Count);
        Assert.StartsWith("player pass (", _progress[0]);
        Assert.Equal(new[] { "preconditions" }, stage.Needs);
    }

    [Fact]
    public async Task Checks_AnyFail_FailsAndNamesIt()
    {
        var stage = new ChecksStage("checks", [
            FakeCheck.Returning("backend", SelfTestResult.Fail("down")),
            FakeCheck.Returning("player", SelfTestResult.Pass("")),
        ], []);

        var r = await stage.RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.EndsWith(": backend.", r.Detail);
    }

    [Fact]
    public async Task Reload_FirstPass_NotesTouchesAndFailsWithoutReload()
    {
        var dll = Path.GetTempFileName();
        try
        {
            var now = new DateTime(2026, 11, 22, 10, 0, 0, DateTimeKind.Utc);
            string? touched = null;
            var stage = new ReloadSpikeStage(dll, now.AddMinutes(-5), "Boot", () => now,
                (path, _) => touched = path, TimeSpan.FromMilliseconds(10));
            var state = E2eStateStoreTests.State();

            var r = await stage.RunAsync(Ctx(state), CancellationToken.None);

            Assert.Equal(dll, touched);
            Assert.Equal(1, _saves);               // saved before the touch
            Assert.Contains("reload-requested", _progress);
            Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
            Assert.False(state.Marks.ContainsKey(ReloadSpikeStage.RequestedMark));
        }
        finally
        {
            File.Delete(dll);
        }
    }

    [Fact]
    public async Task Reload_AfterTheReload_Passes()
    {
        var requested = new DateTime(2026, 11, 22, 10, 0, 0, DateTimeKind.Utc);
        var state = E2eStateStoreTests.State();
        state.Marks[ReloadSpikeStage.RequestedMark] = requested.ToString("O");
        var touched = false;
        var stage = new ReloadSpikeStage("nope.dll", requested.AddSeconds(1.5), "Reload", touch: (_, _) => touched = true);

        var r = await stage.RunAsync(Ctx(state), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("1.5 s", r.Detail);
        Assert.Contains("Reload", r.Detail);
        Assert.False(touched);
        Assert.False(state.Marks.ContainsKey(ReloadSpikeStage.RequestedMark));
    }

    [Theory]
    [InlineData(false, Dalamud.Game.Text.XivChatType.FreeCompany)]
    [InlineData(true, Dalamud.Game.Text.XivChatType.Echo)]
    public void ChatHook_ProbesWithATypeThatIsNotVoiced(bool fcVoiced, Dalamud.Game.Text.XivChatType expected)
    {
        var config = new Configuration { VoiceChat = true, VoiceChatFreeCompany = fcVoiced };
        Assert.Equal(expected, ChatHookSpikeStage.ProbeType(config));
    }

    [Fact]
    public async Task Reload_DllMissing_Fails()
    {
        var stage = new ReloadSpikeStage(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".dll"), DateTime.UtcNow, "Boot");
        var r = await stage.RunAsync(Ctx(), CancellationToken.None);
        Assert.Contains("not found", r.Detail);
    }
}
