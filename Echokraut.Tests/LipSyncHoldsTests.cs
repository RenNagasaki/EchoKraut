using System;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class LipSyncHoldsTests
{
    private const byte Animated = 3;
    private static readonly LipSyncActor Npc = new((IntPtr)1, 100);
    private static readonly LipSyncPose Original = new(1, 7, 0);
    private readonly LipSyncHolds _holds = new();
    private readonly object _first = new();
    private readonly object _second = new();

    [Fact]
    public void NewerLine_KeepsTheRealOriginal_AndOnlyItGivesThePoseBack()
    {
        _holds.Take(Npc, _first, Original, Animated);
        _holds.Take(Npc, _second, new LipSyncPose(Animated, 0, 631), Animated);

        Assert.Null(_holds.Release(Npc, _first));
        Assert.Equal(Original, _holds.Release(Npc, _second));
        Assert.False(_holds.IsHeld(Npc));
    }

    [Fact]
    public void NewerLine_AfterTheGameChangedTheMode_TakesTheGamesModeAsOriginal()
    {
        var gamePose = new LipSyncPose(2, 0, 0);
        _holds.Take(Npc, _first, Original, Animated);
        _holds.Take(Npc, _second, gamePose, Animated);

        Assert.Equal(gamePose, _holds.Release(Npc, _second));
    }

    [Fact]
    public void Release_SameAddressOtherObject_ReturnsNull()
    {
        _holds.Take(Npc, _first, Original, Animated);

        Assert.Null(_holds.Release(Npc with { ObjectId = 200 }, _first));
        Assert.True(_holds.IsHeld(Npc));
    }
}
