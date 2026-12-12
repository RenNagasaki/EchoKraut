using System;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class DebounceViewTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void IsDue_NothingPending_IsNeverDue()
        => Assert.False(DebounceView.IsDue(null, T0.AddSeconds(10), DebounceView.SearchDelay));

    [Fact]
    public void IsDue_Search_249msIsNotDue()
        => Assert.False(DebounceView.IsDue(T0, T0.AddMilliseconds(249), DebounceView.SearchDelay));

    [Fact]
    public void IsDue_Search_250msIsDue()
        => Assert.True(DebounceView.IsDue(T0, T0.AddMilliseconds(250), DebounceView.SearchDelay));

    [Fact]
    public void IsDue_Refresh_499msIsNotDue_500msIsDue()
    {
        Assert.False(DebounceView.IsDue(T0, T0.AddMilliseconds(499), DebounceView.RefreshDelay));
        Assert.True(DebounceView.IsDue(T0, T0.AddMilliseconds(500), DebounceView.RefreshDelay));
    }

    [Fact]
    public void IsDue_Volume_299msIsNotDue_300msIsDue()
    {
        Assert.False(DebounceView.IsDue(T0, T0.AddMilliseconds(299), DebounceView.VolumeDelay));
        Assert.True(DebounceView.IsDue(T0, T0.AddMilliseconds(300), DebounceView.VolumeDelay));
    }
}
