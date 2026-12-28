using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Services;
using Echokraut.Windows.E2eUi;
using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// The Characters tab's frame-independent parts: the newest-wins off-thread load, the shared batch runner, and the
/// E2E sweep additions (read-only controls, guarded steps, level-selecting list scroll).
/// </summary>
public class NativeConfigWindowCharactersTests
{
    private sealed class Rows(string name)
    {
        public string Name { get; } = name;
    }

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    // ── CharacterLoad ────────────────────────────────────────────────────────

    [Fact]
    public void Load_NewestStartWins_OlderResultIsDropped()
    {
        var errors = new List<Exception>();
        using var load = new CharacterLoad<Rows>(errors.Add);
        var first = new TaskCompletionSource<Rows>();
        var second = new TaskCompletionSource<Rows>();
        load.Start(_ => first.Task);
        load.Start(_ => second.Task);

        first.SetResult(new Rows("first"));
        second.SetResult(new Rows("second"));

        Assert.True(SpinWait.SpinUntil(() => !load.Running, Deadline));
        Assert.True(load.TryTake(out var taken));
        Assert.Equal("second", taken.Name);
        Assert.False(load.TryTake(out _));
        Assert.False(load.Running);
        Assert.Empty(errors);
    }

    [Fact]
    public void Load_NewStartCancelsTheTokenOfTheRunningOne()
    {
        using var load = new CharacterLoad<Rows>(_ => { });
        var tokens = new List<CancellationToken>();
        var pending = new TaskCompletionSource<Rows>();
        load.Start(ct =>
        {
            tokens.Add(ct);
            return pending.Task;
        });
        load.Start(ct =>
        {
            tokens.Add(ct);
            return pending.Task;
        });

        Assert.True(tokens[0].IsCancellationRequested);
        Assert.False(tokens[1].IsCancellationRequested);
        Assert.True(load.Running);
    }

    [Fact]
    public void Load_CancelledLoad_LeavesNothingAndReportsNoError()
    {
        var errors = new List<Exception>();
        using var load = new CharacterLoad<Rows>(errors.Add);
        load.Start(ct => Task.FromCanceled<Rows>(new CancellationToken(true)));

        Assert.True(SpinWait.SpinUntil(() => !load.Running, Deadline));
        Assert.False(load.TryTake(out _));
        Assert.Empty(errors);
    }

    [Fact]
    public void Load_ErrorOfTheCurrentLoadIsReported_OfAnOlderOneNot()
    {
        var errors = new List<Exception>();
        using var load = new CharacterLoad<Rows>(errors.Add);
        var older = new TaskCompletionSource<Rows>();
        var current = new TaskCompletionSource<Rows>();
        load.Start(_ => older.Task);
        load.Start(_ => current.Task);

        older.SetException(new InvalidOperationException("old"));
        current.SetException(new InvalidOperationException("new"));

        Assert.True(SpinWait.SpinUntil(() => !load.Running, Deadline));
        Assert.Equal(new[] { "new" }, errors.Select(e => e.Message).ToArray());
        Assert.False(load.TryTake(out _));
    }

    [Fact]
    public void Load_CancelDropsAResultNotTakenYet()
    {
        using var load = new CharacterLoad<Rows>(_ => { });
        load.Start(_ => Task.FromResult(new Rows("done")));
        Assert.True(SpinWait.SpinUntil(() => !load.Running, Deadline));

        load.Cancel();

        Assert.False(load.TryTake(out _));
    }

    // ── CharacterBatchRunner ─────────────────────────────────────────────────

    private static VoiceClipEntity Clip(int id) => new() { Id = id };

    private sealed class FakeGenerate
    {
        public IReadOnlyList<VoiceClipEntity>? Clips;
        public int Calls;
        public Exception? Throw;

        public Task<BulkGenerationSummary> Run(IReadOnlyList<VoiceClipEntity> clips, Action<int, int> progress, CancellationToken ct)
        {
            Calls++;
            Clips = clips;
            if (Throw != null) throw Throw;
            progress(clips.Count, clips.Count);
            return Task.FromResult(new BulkGenerationSummary { Total = clips.Count });
        }
    }

    [Fact]
    public void Batch_RunsFromTheClickOn_ASecondStartIsRefused()
    {
        var generate = new FakeGenerate();
        var runner = new CharacterBatchRunner(generate.Run, _ => { });
        var collect = new TaskCompletionSource<IReadOnlyList<VoiceClipEntity>>();

        Assert.True(runner.Start(_ => collect.Task));
        Assert.True(runner.Running);
        Assert.False(runner.Start(_ => collect.Task));
        Assert.False(runner.TakeEnded(out _));
        Assert.Equal(0, generate.Calls);
    }

    [Fact]
    public void Batch_GeneratesExactlyTheCollectedClips_EndIsTakenOnce()
    {
        var generate = new FakeGenerate();
        var runner = new CharacterBatchRunner(generate.Run, _ => { });
        var collect = new TaskCompletionSource<IReadOnlyList<VoiceClipEntity>>();
        runner.Start(_ => collect.Task);

        collect.SetResult([Clip(3), Clip(7)]);

        Assert.True(SpinWait.SpinUntil(() => !runner.Running, Deadline));
        Assert.Equal(new[] { 3, 7 }, generate.Clips!.Select(c => c.Id).ToArray());
        Assert.Equal((2, 2), runner.Progress);
        Assert.True(runner.TakeEnded(out var summary));
        Assert.Equal(2, summary!.Total);
        Assert.False(runner.TakeEnded(out _));
    }

    [Fact]
    public void Batch_ProgressStartsAtZeroOfTheCollectedClips_BeforeTheFirstOneIsDone()
    {
        var reached = new TaskCompletionSource();
        var go = new TaskCompletionSource<BulkGenerationSummary>();
        var runner = new CharacterBatchRunner((_, _, _) => { reached.SetResult(); return go.Task; }, _ => { });

        runner.Start(_ => Task.FromResult<IReadOnlyList<VoiceClipEntity>>([Clip(1), Clip(2), Clip(3)]));

        Assert.True(reached.Task.Wait(Deadline));
        Assert.Equal((0, 3), runner.Progress);
        go.SetResult(new BulkGenerationSummary());
        Assert.True(SpinWait.SpinUntil(() => !runner.Running, Deadline));
    }

    [Fact]
    public void BatchBar_FollowsTheRun_AndKeepsItsEndUntilTheRowsAreReloaded()
    {
        var bar = new BatchProgressBarState();

        bar.Track(running: false, (5, 5));
        Assert.Equal((4, 30, "4 / 30 clips"), bar.Shown(4, 30, "4 / 30 clips"));
        bar.Track(running: true, (0, 0));
        Assert.Equal((4, 30, "4 / 30 clips"), bar.Shown(4, 30, "4 / 30 clips"));
        bar.Track(running: true, (3, 8));
        Assert.Equal((3, 8, "3 / 8"), bar.Shown(4, 30, "4 / 30 clips"));
        bar.RowsReloaded(running: true);
        Assert.Equal((3, 8, "3 / 8"), bar.Shown(4, 30, "4 / 30 clips"));

        bar.Track(running: false, (8, 8));
        Assert.Equal((8, 8, "8 / 8"), bar.Shown(4, 30, "4 / 30 clips"));
        bar.RowsReloaded(running: false);
        bar.Track(running: false, (8, 8));
        Assert.Equal((12, 30, "12 / 30 clips"), bar.Shown(12, 30, "12 / 30 clips"));
    }

    [Fact]
    public void BatchBar_ANewRunDoesNotShowTheEndOfTheLastOne()
    {
        var bar = new BatchProgressBarState();
        bar.Track(running: true, (8, 8));

        bar.Track(running: true, (0, 0));

        Assert.Equal((4, 30, "x"), bar.Shown(4, 30, "x"));
    }

    [Fact]
    public void Batch_StopWhileCollecting_EndsWithoutGenerating()
    {
        var generate = new FakeGenerate();
        var runner = new CharacterBatchRunner(generate.Run, _ => { });
        var collect = new TaskCompletionSource<IReadOnlyList<VoiceClipEntity>>();
        runner.Start(_ => collect.Task);

        runner.Stop();
        collect.SetResult([Clip(1)]);

        Assert.True(SpinWait.SpinUntil(() => !runner.Running, Deadline));
        Assert.Equal(0, generate.Calls);
        Assert.True(runner.TakeEnded(out var summary));
        Assert.Null(summary);
    }

    [Fact]
    public void Batch_GenerateFails_ReportsTheErrorAndEnds()
    {
        var errors = new List<Exception>();
        var generate = new FakeGenerate { Throw = new InvalidOperationException("backend") };
        var runner = new CharacterBatchRunner(generate.Run, errors.Add);

        runner.Start(_ => Task.FromResult<IReadOnlyList<VoiceClipEntity>>([Clip(1)]));

        Assert.True(SpinWait.SpinUntil(() => !runner.Running, Deadline));
        Assert.Equal("backend", Assert.Single(errors).Message);
        Assert.True(runner.TakeEnded(out var summary));
        Assert.Null(summary);
        Assert.True(runner.Start(_ => Task.FromResult<IReadOnlyList<VoiceClipEntity>>([])));
    }

    // ── E2E sweep additions ──────────────────────────────────────────────────

    [Fact]
    public void ReadOnly_IsAButtonControlReadWhenAsked_AndNeverRuns()
    {
        var shown = "Bob";
        var enabled = true;
        var steps = new E2eSweepSteps().ReadOnly("character-voice", () => shown, () => enabled);

        var first = Assert.Single(steps.Controls);
        shown = "Zed";
        enabled = false;
        var second = Assert.Single(steps.Controls);

        Assert.Equal(("character-voice", OwnedWindowControlKind.Button, "Bob", 1), (first.Name, first.Kind, first.Selected, first.Value));
        Assert.Empty(first.Options);
        Assert.Equal(("Zed", 0, OwnedWindowControlKind.Button), (second.Selected, second.Value, second.Kind));
        Assert.False(steps.Run(E2eSweepSteps.PickStep("character-voice", 0)));
        Assert.Empty(steps.Names);
    }

    [Fact]
    public void Guarded_IsListedAndReportsItsAnswer()
    {
        var allow = false;
        var runs = 0;
        var steps = new E2eSweepSteps().Guarded("page:characters/page", () =>
        {
            runs++;
            return allow;
        });

        Assert.Equal(new[] { "page:characters/page" }, steps.Names);
        Assert.False(steps.Run("page:characters/page"));
        allow = true;
        Assert.True(steps.Run("page:characters/page"));
        Assert.Equal(2, runs);
    }

    private sealed class FakeList : IListScrollView
    {
        public int Total => 40;
        public int FirstVisible { get; private set; }
        public int VisibleRows => 10;
        public bool LevelShownAtScroll;
        public bool LevelShown;

        public void ScrollTo(int firstRow)
        {
            LevelShownAtScroll = LevelShown;
            FirstVisible = firstRow;
        }
    }

    [Fact]
    public void LevelScrollView_ShowsTheLevelBeforeScrolling_ReadingDoesNot()
    {
        var inner = new FakeList();
        var view = new LevelScrollView(inner, () => inner.LevelShown = true);

        Assert.Equal((40, 0, 10), (view.Total, view.FirstVisible, view.VisibleRows));
        Assert.False(inner.LevelShown);

        view.ScrollTo(30);

        Assert.True(inner.LevelShownAtScroll);
        Assert.Equal(30, view.FirstVisible);
    }
}
