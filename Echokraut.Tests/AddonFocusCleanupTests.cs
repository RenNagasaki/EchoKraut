using System.Collections.Generic;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class AddonFocusCleanupTests
{
    private const nint Settings = 0x1000;
    private const nint Gdt = 0x2000;
    private const nint Foreign = 0x9000;

    private static readonly HashSet<nint> SettingsNodes = [0x1010, 0x1020, 0x1030];
    private static readonly HashSet<nint> GdtNodes = [0x2010, 0x2020];

    private static OwnAddonSnapshot Own(nint addon, nint focusNode, HashSet<nint> nodes) => new(addon, focusNode, nodes);

    private static FocusStateSnapshot State(
        OwnAddonSnapshot[]? own = null, FocusEntrySnapshot[]? entries = null, nint focused = 0, nint collision = 0)
        => new(own ?? [], entries ?? [], focused, collision);

    [Fact]
    public void Sweep_StaleFocusNode_ResetWhileLiveAndZeroKept()
    {
        var state = State(own:
        [
            Own(Settings, 0x1999, SettingsNodes),
            Own(Gdt, 0x2010, GdtNodes),
            Own(0x3000, 0, [0x3010]),
        ]);

        var plan = AddonFocusCleanup.Sweep(state);

        Assert.Equal(new nint[] { Settings }, plan.ResetFocusNodeOf);
        Assert.Empty(plan.ClearEntryIndices);
        Assert.False(plan.ResetFocusedNode);
        Assert.False(plan.ResetIntersectingCollisionNode);
    }

    [Fact]
    public void Sweep_SeveralOwnAddons_OnlyTheStaleOneReset()
    {
        var state = State(own:
        [
            Own(Settings, 0x1020, SettingsNodes),
            Own(Gdt, 0x2999, GdtNodes),
            Own(0x3000, 0x3010, [0x3010]),
        ]);

        var plan = AddonFocusCleanup.Sweep(state);

        Assert.Equal(new nint[] { Gdt }, plan.ResetFocusNodeOf);
    }

    [Fact]
    public void Sweep_FocusNodeOfAnotherOwnAddon_IsStale()
    {
        var state = State(own: [Own(Settings, 0x2010, SettingsNodes), Own(Gdt, 0, GdtNodes)]);

        var plan = AddonFocusCleanup.Sweep(state);

        Assert.Equal(new nint[] { Settings }, plan.ResetFocusNodeOf);
    }

    [Fact]
    public void Sweep_StaleEntriesAndSlots_AreLeftToTheClosingCleanup()
    {
        var state = State(
            own: [Own(Settings, 0x1010, SettingsNodes)],
            entries: [new(0, Settings, 0x1010), new(1, 0, 0x1020)],
            focused: 0x1010, collision: 0x1020);

        var plan = AddonFocusCleanup.Sweep(state);

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void Compute_EntryWithClosingListener_ClearedAlsoWithNullTarget()
    {
        var state = State(entries: [new(0, Settings, 0), new(1, Settings, 0x1010)]);

        var plan = AddonFocusCleanup.Compute(state, Settings, SettingsNodes);

        Assert.Equal(new[] { 0, 1 }, plan.ClearEntryIndices);
    }

    [Fact]
    public void Compute_EntryWhoseTargetIsNodeOfClosingAddon_Cleared()
    {
        var state = State(entries: [new(3, 0, 0x1020), new(4, Foreign, 0x1030)]);

        var plan = AddonFocusCleanup.Compute(state, Settings, SettingsNodes);

        Assert.Equal(new[] { 3, 4 }, plan.ClearEntryIndices);
    }

    [Fact]
    public void Compute_OtherAddonsEntriesAndForeignListenerZeroEntries_Kept()
    {
        var state = State(entries:
        [
            new(0, Gdt, 0x2010),
            new(1, 0, 0x2020),
            new(2, 0, 0x7777),
            new(3, Foreign, 0x7778),
            new(4, 0, 0),
            new(5, Settings, 0x1010),
        ]);

        var plan = AddonFocusCleanup.Compute(state, Settings, SettingsNodes);

        Assert.Equal(new[] { 5 }, plan.ClearEntryIndices);
    }

    [Fact]
    public void Compute_ThreeEntriesOfSameAddon_AllCleared()
    {
        var state = State(entries:
        [
            new(0, Settings, 0x1010),
            new(1, Gdt, 0x2010),
            new(2, 0, 0x1020),
            new(3, Settings, 0),
        ]);

        var plan = AddonFocusCleanup.Compute(state, Settings, SettingsNodes);

        Assert.Equal(new[] { 0, 2, 3 }, plan.ClearEntryIndices);
    }

    [Fact]
    public void Compute_ScalarSlotsOnNodesOfClosingAddon_Reset()
    {
        var state = State(focused: 0x1010, collision: 0x1030);

        var plan = AddonFocusCleanup.Compute(state, Settings, SettingsNodes);

        Assert.True(plan.ResetFocusedNode);
        Assert.True(plan.ResetIntersectingCollisionNode);
    }

    [Fact]
    public void Compute_ScalarSlotsPointingElsewhere_Kept()
    {
        var state = State(focused: 0x2010, collision: 0x7777);

        var plan = AddonFocusCleanup.Compute(state, Settings, SettingsNodes);

        Assert.False(plan.ResetFocusedNode);
        Assert.False(plan.ResetIntersectingCollisionNode);
    }

    [Fact]
    public void Compute_ClosingAddonAlsoSweepsStaleFocusNodes()
    {
        var state = State(
            own: [Own(Settings, 0x1020, SettingsNodes), Own(Gdt, 0x2999, GdtNodes)],
            entries: [new(0, Settings, 0x1020)],
            focused: 0x1020);

        var plan = AddonFocusCleanup.Compute(state, Settings, SettingsNodes);

        Assert.Equal(new nint[] { Gdt }, plan.ResetFocusNodeOf);
        Assert.Equal(new[] { 0 }, plan.ClearEntryIndices);
        Assert.True(plan.ResetFocusedNode);
        Assert.False(plan.ResetIntersectingCollisionNode);
    }

    [Fact]
    public void Compute_ClosingPointerZero_DoesNotMatchEmptyListenerSlots()
    {
        var state = State(
            own: [Own(Settings, 0x1010, SettingsNodes)],
            entries: [new(0, 0, 0), new(1, 0, 0x1010)],
            focused: 0x1010);

        var plan = AddonFocusCleanup.Compute(state, 0, SettingsNodes);

        Assert.Same(FocusCleanupPlan.None, plan);
    }

    [Fact]
    public void Compute_EmptyInput_ChangesNothing()
    {
        var plan = AddonFocusCleanup.Compute(State(), Settings, SettingsNodes);

        Assert.True(plan.IsEmpty);
        Assert.Same(FocusCleanupPlan.None, plan);
    }

    [Fact]
    public void Sweep_NoStaleFocusNode_ChangesNothing()
    {
        var state = State(own: [Own(Settings, 0x1010, SettingsNodes), Own(Gdt, 0, GdtNodes)]);

        var plan = AddonFocusCleanup.Sweep(state);

        Assert.Same(FocusCleanupPlan.None, plan);
    }

    [Fact]
    public void IsEmpty_FalseWhenAnyPartIsSet()
    {
        Assert.False(new FocusCleanupPlan([], [], true, false).IsEmpty);
        Assert.False(new FocusCleanupPlan([], [], false, true).IsEmpty);
        Assert.False(new FocusCleanupPlan([], [7], false, false).IsEmpty);
        Assert.False(new FocusCleanupPlan([Settings], [], false, false).IsEmpty);
        Assert.True(new FocusCleanupPlan([], [], false, false).IsEmpty);
    }
}
