using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>The request-driven reload wait: its length, the manual-reload line, timeout versus unload.</summary>
public class E2eSelfReloadTests
{
    private readonly List<string> _progress = [];
    private readonly ArmedTimeProvider _time = new();
    private readonly CancellationTokenSource _unloading = new();
    private bool? _suppress;

    private E2eSelfReload Reload(string dll = "Echokraut.dll") =>
        new(new Mock<IEchokrauTtsInstanceService>().Object, new Mock<IAlltalkInstanceService>().Object, new Configuration(), dll,
            (_, _) => Task.FromResult(false), () => new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc), (_, _) => { },
            _time, TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(5));

    private E2eContext Ctx(int reloadWaitSeconds, E2ePhase phase = E2ePhase.Requested)
    {
        var state = E2eStateStoreTests.State();
        state.Request = state.Request with { ReloadWaitSeconds = reloadWaitSeconds };
        state.Phase = phase;
        return new E2eContext(state, () => { }, _progress.Add, v => _suppress = v, unloading: _unloading.Token);
    }

    [Fact]
    public async Task Backup_Waits299Seconds_AndGivesUpAt300_RevertingAndNamingTheRequestWait()
    {
        var dll = Path.GetTempFileName();
        try
        {
            var ctx = Ctx(300);
            var run = new BackupStage(Reload(dll)).RunAsync(ctx, CancellationToken.None);
            await _time.Armed;

            _time.Advance(TimeSpan.FromSeconds(299));
            Assert.False(run.IsCompleted);
            Assert.Equal(E2ePhase.ResetPending, ctx.State.Phase);

            _time.Advance(TimeSpan.FromSeconds(1));
            var r = await run;

            Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
            Assert.StartsWith("No reload within 300 s after touching ", r.Detail);
            Assert.Equal(E2ePhase.Requested, ctx.State.Phase);
            Assert.False(_suppress);
        }
        finally
        {
            File.Delete(dll);
        }
    }

    [Fact]
    public async Task Request_LogsTheManualReloadLine_AfterTheKeptReloadRequestedText()
    {
        var ctx = Ctx(300);
        var wait = Reload().RequestReloadAsync(ctx, E2ePhase.ResetPending, E2eStartupReset.ResetRequestedMark, CancellationToken.None);
        await _time.Armed;
        _time.Advance(TimeSpan.FromSeconds(300));
        await wait;

        Assert.Equal(
            ["reload-requested",
             $"reload requested ({E2eStartupReset.ResetRequestedMark}): reload Echokraut now if Dalamud does not reload it by itself (waiting 300 s)"],
            _progress);
    }

    [Fact]
    public async Task StageTimeoutCancellation_RevertsToThePhaseFound_AndAllowsTheSaveAgain()
    {
        var ctx = Ctx(300);
        using var timeout = new CancellationTokenSource();
        var wait = Reload().RequestReloadAsync(ctx, E2ePhase.ResetPending, E2eStartupReset.ResetRequestedMark, timeout.Token);
        await _time.Armed;
        Assert.True(_suppress);

        await timeout.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Equal(E2ePhase.Requested, ctx.State.Phase);
        Assert.False(ctx.State.Marks.ContainsKey(E2eStartupReset.ResetRequestedMark));
        Assert.False(ctx.State.Marks.ContainsKey(E2eSelfReload.ReloadRequestedMark));
        Assert.False(_suppress);
    }

    [Fact]
    public async Task UnloadCancellation_RevertsNothing_AndKeepsTheSaveSuppressed()
    {
        var ctx = Ctx(300);
        var wait = Reload().RequestReloadAsync(ctx, E2ePhase.ResetPending, E2eStartupReset.ResetRequestedMark, _unloading.Token);
        await _time.Armed;

        await _unloading.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Equal(E2ePhase.ResetPending, ctx.State.Phase);
        Assert.Equal("r1", ctx.State.Marks[E2eStartupReset.ResetRequestedMark]);
        Assert.True(_suppress);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(300)]
    public void StageTimeout_IsTheRequestWaitPlusPortWindowAndOneMinute(int seconds)
    {
        var request = E2eStateStoreTests.State().Request with { ReloadWaitSeconds = seconds };
        var reload = new E2eSelfReload(new Mock<IEchokrauTtsInstanceService>().Object, new Mock<IAlltalkInstanceService>().Object,
            new Configuration(), "x.dll", portWait: TimeSpan.FromSeconds(20), windowWait: TimeSpan.FromSeconds(10));

        Assert.Equal(TimeSpan.FromSeconds(seconds + 20 + 10 + 60), reload.StageTimeoutFor(request));
        Assert.Equal(TimeSpan.FromSeconds(150), reload.DefaultStageTimeout);
    }
}
