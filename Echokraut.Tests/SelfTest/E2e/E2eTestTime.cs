using System;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Services.SelfTest.E2e;
using Microsoft.Extensions.Time.Testing;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Clocks for the self-reload wait (<c>E2eSelfReload</c>): no test waits the request's 30-900 s for real.</summary>
internal static class E2eTestTime
{
    /// <summary>Every timer fires at once: a reload wait that no reload ends returns right away.</summary>
    public static TimeProvider Instant { get; } = new InstantTimeProvider();

    private sealed class InstantTimeProvider : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, dueTime == Timeout.InfiniteTimeSpan ? dueTime : TimeSpan.Zero,
                Timeout.InfiniteTimeSpan);
    }
}

/// <summary>A fake clock that says when a timer was created, so a test advances it only once the wait is armed.</summary>
internal sealed class ArmedTimeProvider() : FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero))
{
    private readonly TaskCompletionSource _armed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Armed => _armed.Task;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _armed.TrySetResult();
        return timer;
    }
}

/// <summary>A fake clock on which every wait passes at once: it moves on by the awaited time, then <see cref="Passed"/> runs.</summary>
internal sealed class PassingTimeProvider() : FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero))
{
    /// <summary>Gets the time since the start of the clock.</summary>
    public Action<TimeSpan>? Passed { get; set; }

    public TimeSpan Elapsed => GetUtcNow() - Start;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Advance(dueTime);
        Passed?.Invoke(Elapsed);
        return System.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }
}

/// <summary>A frame monitor on a fake clock one hour ahead of UTC, for tests that let one operation freeze the game.</summary>
internal sealed class FreezingGame
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 30, 0, 28, 49, 500, TimeSpan.Zero));

    /// <summary>What a report must say about one <see cref="Freeze"/>.</summary>
    public const string FreezeText = "froze the game (2000 ms frame at 01:28:49.5 > 1000 ms)";

    public FreezingGame()
    {
        _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test"));
        Frames = new E2eFrameMonitor(_time);
    }

    public E2eFrameMonitor Frames { get; }

    public void Freeze()
    {
        Frames.OnFrame();
        _time.Advance(TimeSpan.FromSeconds(2));
        Frames.OnFrame();
    }
}
