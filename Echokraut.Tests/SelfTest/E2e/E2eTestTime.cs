using System;
using System.Threading;
using System.Threading.Tasks;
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
