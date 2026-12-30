using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public class E2eEngineWaitTests
{
    private readonly Mock<IBackendService> _backend = new();
    private readonly Mock<INpcDataService> _npcData = new();
    private readonly PassingTimeProvider _time = new();
    private readonly List<double> _refreshes = [];
    private int _enabled = 3;

    /// <summary>What a refresh does until it returns; by default the list fails at once.</summary>
    private Action _refresh = () => { };

    public E2eEngineWaitTests()
    {
        _backend.Setup(b => b.RefreshBackend()).Callback(() =>
        {
            _refreshes.Add(_time.Elapsed.TotalSeconds);
            _refresh();
        });
        _npcData.Setup(n => n.GetEchokrautVoices()).Returns(() =>
            [new EchokrautVoice { IsEnabled = false }, .. Enumerable.Range(0, _enabled).Select(_ => new EchokrautVoice { IsEnabled = true })]);
    }

    private void ListComes() => _backend.Raise(b => b.VoicesMapped += null);

    private void RequestTimesOut() => _time.Advance(TimeSpan.FromSeconds(60));

    private Task<int> WaitAsync(double seconds, CancellationToken ct = default) =>
        new E2eEngineWait(new Mock<IEchokrauTtsInstanceService>().Object, _backend.Object, _npcData.Object, TimeSpan.FromSeconds(1), _time)
            .WaitForVoicesAsync(TimeSpan.FromSeconds(seconds), ct);

    [Fact]
    public async Task ListInsideTheRefresh_CountsTheEnabledVoices_WithoutWaiting()
    {
        _refresh = ListComes;

        Assert.Equal(3, await WaitAsync(150));
        Assert.Equal([0], _refreshes);
        Assert.Equal(TimeSpan.Zero, _time.Elapsed);
    }

    [Fact]
    public async Task LeftoverVoicesWithoutAList_CountAsNone_NextRefreshAfter75Seconds()
    {
        Assert.Equal(0, await WaitAsync(150));
        Assert.Equal([0, 75], _refreshes);
        Assert.Equal(TimeSpan.FromSeconds(150), _time.Elapsed);
    }

    [Fact]
    public async Task ListFromThePluginsOwnRetry_Counts_AndNoSecondRefreshCancelsIt()
    {
        _refresh = RequestTimesOut;
        // Failed at 60 s, tried again after 5 s, answered just before that request's own limit.
        _time.Passed = now =>
        {
            if (now == TimeSpan.FromSeconds(125)) ListComes();
        };

        Assert.Equal(3, await WaitAsync(150));
        Assert.Equal([0], _refreshes);
        Assert.Equal(TimeSpan.FromSeconds(125), _time.Elapsed);
    }

    [Fact]
    public async Task The75Seconds_CountFromTheEndOfTheRefresh_WhoseLastRequestMayOutlastTheWait()
    {
        _refresh = RequestTimesOut;

        Assert.Equal(0, await WaitAsync(150));
        Assert.Equal([0, 135], _refreshes);
        Assert.Equal(TimeSpan.FromSeconds(195), _time.Elapsed);
    }

    [Fact]
    public async Task ListThatArrivesWithTheWaitOver_StillCounts()
    {
        _refresh = () =>
        {
            RequestTimesOut();
            ListComes();
        };

        Assert.Equal(3, await WaitAsync(30));
    }

    [Fact]
    public async Task ListWithoutAnEnabledVoice_IsLoadedAgain()
    {
        _enabled = 0;
        _refresh = () =>
        {
            if (_refreshes.Count == 2) _enabled = 2;
            ListComes();
        };

        Assert.Equal(2, await WaitAsync(120));
        Assert.Equal([0, 75], _refreshes);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("timeout")]
    [InlineData("cancel")]
    [InlineData("exception")]
    public async Task EveryEnd_Unsubscribes(string end)
    {
        using var cts = new CancellationTokenSource();
        switch (end)
        {
            case "success": _refresh = ListComes; break;
            case "cancel": _time.Passed = _ => cts.Cancel(); break;
            case "exception": _refresh = () => throw new InvalidOperationException("no backend"); break;
        }

        var error = await Record.ExceptionAsync(() => WaitAsync(10, cts.Token));

        Assert.Equal(end switch { "cancel" => typeof(TaskCanceledException), "exception" => typeof(InvalidOperationException), _ => null },
            error?.GetType());
        _backend.VerifyAdd(b => b.VoicesMapped += It.IsAny<Action>(), Times.Once);
        _backend.VerifyRemove(b => b.VoicesMapped -= It.IsAny<Action>(), Times.Once);
    }
}
