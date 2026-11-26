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

    [Fact]
    public void DurationSeconds_PrefersKnownAudioLength()
        => Assert.Equal(7.5, LipSyncPlan.DurationSeconds(TimeSpan.FromSeconds(7.5), "Hi.", _ => 1.0));

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void DurationSeconds_WithoutAudioLength_UsesTextEstimate(double? seconds)
    {
        TimeSpan? audio = seconds is { } s ? TimeSpan.FromSeconds(s) : null;
        Assert.Equal(3.25, LipSyncPlan.DurationSeconds(audio, "Hi.", _ => 3.25));
    }

    [Theory]
    [InlineData(0.9, 0, 0, 0)]
    [InlineData(1.0, 0, 0, 1)]
    [InlineData(7.9, 1, 1, 1)]
    [InlineData(10.0, 2, 1, 0)]
    [InlineData(-3.0, 0, 0, 0)]
    public void Blocks_SplitsWholeSecondsIntoFourTwoOne(double seconds, int fours, int twos, int ones)
        => Assert.Equal(new LipSyncBlocks(fours, twos, ones), LipSyncPlan.Blocks(seconds));
}
