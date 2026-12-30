using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Echokraut.Services.SelfTest.E2e;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public class E2eFrameMonitorTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 30, 0, 28, 49, TimeSpan.Zero));

    public E2eFrameMonitorTests() =>
        _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test"));

    private E2eFrameMonitor Monitor() => new(_time);

    private void Frame(E2eFrameMonitor m, long ms)
    {
        _time.Advance(TimeSpan.FromMilliseconds(ms));
        m.OnFrame();
    }

    [Fact]
    public void Window_CountsOnlyFramesThatEndInsideIt()
    {
        var m = Monitor();
        Frame(m, 16);
        Frame(m, 500); // before Begin: not counted
        var w = m.Begin();
        Frame(m, 16);
        Frame(m, 300);
        Frame(m, 20);
        var stats = w.Stop();
        Frame(m, 2000); // after Stop: not counted

        Assert.Equal(3, stats.Frames);
        Assert.Equal(300, stats.MaxMs);
        Assert.Equal(1, stats.Hitches);
        Assert.Equal(112, stats.MeanMs);
        Assert.Same(stats, w.Stop());
    }

    [Fact]
    public void LongestFrame_KeepsItsLocalStartTime_NotTheTimeOfTheFramesAroundIt()
    {
        var m = Monitor();
        Frame(m, 100);
        var w = m.Begin();
        Frame(m, 400);
        Frame(m, 1049);
        Frame(m, 300);

        var stats = w.Stop();

        Assert.Equal(new DateTimeOffset(2026, 12, 30, 1, 28, 49, 500, TimeSpan.FromHours(1)), stats.LongestFrameAt);
        Assert.Equal("froze the game (1049 ms frame at 01:28:49.5 > 1000 ms)", stats.FreezeText(1000));
    }

    [Fact]
    public void WindowWithoutFrames_HasNoFrameTime() => Assert.Null(Monitor().Begin().Stop().LongestFrameAt);

    [Fact]
    public void FrameTime_SurvivesTheStateFile_AndAnOldFileWithoutItStillLoads()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ek-frames-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = new FreezingGame();
            var w = game.Frames.Begin();
            game.Freeze();
            var state = E2eStateStoreTests.State();
            state.Telemetry.Ops.Add(new E2eOpTelemetry("install", 1, w.Stop()));
            var store = new E2eStateStore(dir);
            store.Save(state);

            Assert.Equal(FreezingGame.FreezeText, Assert.Single(store.Load()!.Telemetry.Freezes()).Frames.FreezeText(1000));

            var json = File.ReadAllText(store.StatePath);
            var old = Regex.Replace(json, @",\s*""LongestFrameAt"": ""[^""]*""", "");
            Assert.NotEqual(json, old);
            File.WriteAllText(store.StatePath, old);

            var loaded = Assert.Single(store.Load()!.Telemetry.Freezes()).Frames;
            Assert.Null(loaded.LongestFrameAt);
            Assert.Equal("froze the game (2000 ms frame > 1000 ms)", loaded.FreezeText(1000));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FirstFrameEver_HasNoDelta()
    {
        var m = Monitor();
        var w = m.Begin();
        Frame(m, 5000);
        Assert.Equal(0, w.Stop().Frames);
    }

    [Fact]
    public void Summarize_P95_And_Fps()
    {
        var ms = new double[100];
        for (var i = 0; i < 100; i++) ms[i] = i < 95 ? 10 : 100;
        var s = E2eFrameMonitor.Summarize(ms);
        Assert.Equal(10, s.P95Ms);
        Assert.Equal(100, s.MaxMs);
        Assert.Equal(14.5, s.MeanMs);
        Assert.Equal(69, s.MeanFps);
        Assert.Equal("no frames", E2eFrameMonitor.Summarize([]).ToString());
    }

    [Fact]
    public void Freezes_AreOpsAboveTheLimit()
    {
        var t = new E2eTelemetry();
        t.Ops.Add(new E2eOpTelemetry("stop", 1, new E2eFrameStats(1, 900, 900, 900, 1)));
        t.Ops.Add(new E2eOpTelemetry("install", 1, new E2eFrameStats(1, 1200, 1200, 1200, 1)));
        Assert.Equal(new[] { "install" }, t.Freezes().Select(o => o.Op));
    }

    [Fact]
    public void MinFps_IsOneOverTheSlowestFrame_ZeroWithoutFrames()
    {
        Assert.Equal(0, E2eFrameMonitor.Summarize([]).MinFps);
        Assert.Equal(0, E2eFrameMonitor.Summarize([]).OnePercentLowFps);
        Assert.Equal(40, E2eFrameMonitor.Summarize([10, 25, 12]).MinFps);
    }

    [Fact]
    public void OnePercentLow_OneFrame_IsThatFrame()
    {
        var s = E2eFrameMonitor.Summarize([20]);
        Assert.Equal(50, s.OnePercentLowFps);
        Assert.Equal(50, s.MinFps);
    }

    [Fact]
    public void OnePercentLow_Of100Frames_IsTheSlowestFrame()
    {
        var ms = Enumerable.Repeat(10.0, 99).Append(40).ToArray();
        var s = E2eFrameMonitor.Summarize(ms);
        Assert.Equal(25, s.OnePercentLowFps);
        Assert.Equal(25, s.MinFps);
    }

    [Fact]
    public void OnePercentLow_Of200Frames_MeansTheSlowestTwo()
    {
        var ms = Enumerable.Repeat(10.0, 198).Concat([30.0, 50.0]).ToArray();
        Assert.Equal(25, E2eFrameMonitor.Summarize(ms).OnePercentLowFps);
        Assert.Equal(20, E2eFrameMonitor.Summarize(ms).MinFps);
    }

    [Fact]
    public void FrameStats_FromOldStateWithoutNewProps_StillConstructs()
    {
        var s = new E2eFrameStats(3, 10, 12, 20, 0);
        Assert.Equal(50, s.MinFps);
        Assert.Equal(0, s.OnePercentLowFps);
    }
}
