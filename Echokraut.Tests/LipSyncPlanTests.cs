using System;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class LipSyncPlanTests
{
    private static LipSyncCandidate Npc(int addr, string name, uint baseId = 0, bool visible = true, bool character = true)
        => new((IntPtr)addr, name, baseId, character, visible);

    [Fact]
    public void SelectTarget_SkipsHiddenCopyWithSameName()
    {
        var target = LipSyncPlan.SelectTarget([Npc(1, "Alphinaud", visible: false), Npc(2, "Alphinaud")], "Alphinaud", 0);
        Assert.Equal((IntPtr)2, target);
    }

    [Fact]
    public void SelectTarget_OnlyHiddenMatches_ReturnsZero()
    {
        var target = LipSyncPlan.SelectTarget([Npc(1, "Alphinaud", 1001, visible: false)], "Alphinaud", 1001);
        Assert.Equal(IntPtr.Zero, target);
    }

    [Fact]
    public void SelectTarget_NameBeatsBaseId()
    {
        var target = LipSyncPlan.SelectTarget([Npc(1, "Other", 1001), Npc(2, "Alphinaud", 5)], "Alphinaud", 1001);
        Assert.Equal((IntPtr)2, target);
    }

    [Fact]
    public void SelectTarget_FallsBackToVisibleBaseId()
    {
        var target = LipSyncPlan.SelectTarget([Npc(1, "Other", 1001, visible: false), Npc(2, "Other", 1001)], "Alphinaud", 1001);
        Assert.Equal((IntPtr)2, target);
    }

    [Fact]
    public void SelectTarget_BaseIdZeroNeverMatches()
    {
        var target = LipSyncPlan.SelectTarget([Npc(1, "Other", 0)], "Alphinaud", 0);
        Assert.Equal(IntPtr.Zero, target);
    }

    [Fact]
    public void SelectTarget_IgnoresNonCharacters()
    {
        var target = LipSyncPlan.SelectTarget([Npc(1, "Alphinaud", character: false), Npc(2, "Alphinaud")], "Alphinaud", 0);
        Assert.Equal((IntPtr)2, target);
    }

    [Fact]
    public void SelectTarget_EmptyName_UsesBaseIdOnly()
    {
        var target = LipSyncPlan.SelectTarget([Npc(1, ""), Npc(2, "X", 7)], "", 7);
        Assert.Equal((IntPtr)2, target);
    }
}
