using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Plugin.Services;
using Echokraut.Helper.Functional;
using Echokraut.Windows;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public class OwnedAddonFocusGuardTests
{
    private const nint Settings = 0x1000;
    private const nint Gdt = 0x2000;
    private const nint Foreign = 0x9000;
    private const nint ForeignNode = 0x9010;
    private const nint StaleSettingsNode = 0x1999;

    private readonly FakeFocusState _focus = new();
    private readonly Mock<IAddonLifecycle> _lifecycle = new();
    private readonly Mock<IFramework> _framework = new();
    private readonly List<nint> _own = [Settings, Gdt];

    public OwnedAddonFocusGuardTests()
    {
        _focus.Addons[Settings] = new FakeAddon(StaleSettingsNode, [0x1010, 0x1020, 0x1030]);
        _focus.Addons[Gdt] = new FakeAddon(0x2010, [0x2010, 0x2020]);
        _focus.Entries.AddRange(
        [
            new FocusEntrySnapshot(0, Settings, 0),
            new FocusEntrySnapshot(1, 0, 0x1010),
            new FocusEntrySnapshot(2, 0, ForeignNode),
            new FocusEntrySnapshot(3, Gdt, 0x2020),
        ]);
        _focus.FocusedNode = 0x1020;
        _focus.IntersectingCollisionNode = 0x1030;
        _framework.SetupGet(f => f.IsInFrameworkUpdateThread).Returns(true);
    }

    private OwnedAddonFocusGuard Guard()
        => new(_lifecycle.Object, _framework.Object, new Mock<ILogService>().Object, () => _own, _focus);

    private int[] EntryIndices() => _focus.Entries.Select(e => e.Index).ToArray();

    [Fact]
    public void ClearFor_OwnAddon_ClearsItsEntriesAndSlotsAndKeepsOthers()
    {
        Guard().ClearFor(Settings);

        Assert.Equal(new[] { 2, 3 }, EntryIndices());
        Assert.Equal((nint)0, _focus.FocusedNode);
        Assert.Equal((nint)0, _focus.IntersectingCollisionNode);
        Assert.Equal((nint)0, _focus.Addons[Settings].FocusNode);
        Assert.Equal((nint)0x2010, _focus.Addons[Gdt].FocusNode);
    }

    [Fact]
    public void PreHide_OwnAddon_ClearsItsEntries()
    {
        Guard().Handle(AddonEvent.PreHide, Gdt);

        Assert.Equal(new[] { 0, 1, 2 }, EntryIndices());
        Assert.Equal((nint)0x1020, _focus.FocusedNode);
        Assert.Equal((nint)0, _focus.Addons[Settings].FocusNode);
    }

    [Fact]
    public void PreFinalize_OwnAddon_ClearsItsEntries()
    {
        Guard().Handle(AddonEvent.PreFinalize, Settings);

        Assert.Equal(new[] { 2, 3 }, EntryIndices());
        Assert.Equal((nint)0, _focus.FocusedNode);
    }

    [Fact]
    public void PreHide_ForeignAddon_ResetsOnlyStaleOwnFocusNode()
    {
        Guard().Handle(AddonEvent.PreHide, Foreign);

        Assert.Equal((nint)0, _focus.Addons[Settings].FocusNode);
        Assert.Equal((nint)0x2010, _focus.Addons[Gdt].FocusNode);
        Assert.Equal(new[] { 0, 1, 2, 3 }, EntryIndices());
        Assert.Equal((nint)0x1020, _focus.FocusedNode);
        Assert.Equal((nint)0x1030, _focus.IntersectingCollisionNode);
    }

    [Fact]
    public void PreOpen_OwnAddon_OnlySweepsFocusNodes()
    {
        Guard().Handle(AddonEvent.PreOpen, Settings);

        Assert.Equal((nint)0, _focus.Addons[Settings].FocusNode);
        Assert.Equal(new[] { 0, 1, 2, 3 }, EntryIndices());
        Assert.Equal((nint)0x1020, _focus.FocusedNode);
    }

    [Fact]
    public void PreFinalize_ForeignAddon_ChangesNothing()
    {
        Guard().Handle(AddonEvent.PreFinalize, Foreign);

        Assert.Equal(0, _focus.ApplyCount);
        Assert.Equal(StaleSettingsNode, _focus.Addons[Settings].FocusNode);
    }

    [Fact]
    public void ClearFor_Zero_ChangesNothing()
    {
        Guard().ClearFor(0);

        Assert.Equal(0, _focus.ReadCount);
        Assert.Equal(new[] { 0, 1, 2, 3 }, EntryIndices());
        Assert.Equal(StaleSettingsNode, _focus.Addons[Settings].FocusNode);
    }

    [Fact]
    public void ClearFor_AddonNotOwn_KeepsItsEntries()
    {
        _focus.Entries.Add(new FocusEntrySnapshot(4, Foreign, ForeignNode));

        Guard().ClearFor(Foreign);

        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, EntryIndices());
        Assert.Equal((nint)0, _focus.Addons[Settings].FocusNode);
    }

    [Fact]
    public void Events_NoOwnAddonAlive_ChangeNothing()
    {
        _own.Clear();
        var guard = Guard();

        guard.Handle(AddonEvent.PreHide, Foreign);
        guard.ClearFor(Settings);

        Assert.Equal(0, _focus.ReadCount);
        Assert.Equal(StaleSettingsNode, _focus.Addons[Settings].FocusNode);
    }

    [Fact]
    public void ClearFor_OffFrameworkThread_TouchesFocusOnlyInsideFrameworkCallback()
    {
        _framework.SetupGet(f => f.IsInFrameworkUpdateThread).Returns(false);
        Action? queued = null;
        _framework.Setup(f => f.RunOnFrameworkThread(It.IsAny<Action>()))
            .Callback<Action>(a => queued = a)
            .Returns(Task.CompletedTask);

        Guard().ClearFor(Settings);

        Assert.Equal(0, _focus.ReadCount);
        Assert.NotNull(queued);
        queued!();
        Assert.Equal(new[] { 2, 3 }, EntryIndices());
    }

    [Fact]
    public void Dispose_UnregistersLifecycleListener()
    {
        var guard = Guard();
        guard.Dispose();

        _lifecycle.Verify(l => l.UnregisterListener(It.IsAny<IAddonLifecycle.AddonEventDelegate[]>()), Times.Once);
    }

    private sealed class FakeAddon(nint focusNode, HashSet<nint> nodes)
    {
        public nint FocusNode { get; set; } = focusNode;
        public HashSet<nint> Nodes { get; } = nodes;
    }

    private sealed class FakeFocusState : IFocusState
    {
        public Dictionary<nint, FakeAddon> Addons { get; } = new();
        public List<FocusEntrySnapshot> Entries { get; } = new();
        public nint FocusedNode { get; set; }
        public nint IntersectingCollisionNode { get; set; }
        public int ReadCount { get; private set; }
        public int ApplyCount { get; private set; }

        public FocusStateSnapshot Read(IReadOnlyList<nint> ownAddons)
        {
            ReadCount++;
            var own = ownAddons.Select(a => new OwnAddonSnapshot(a, Addons[a].FocusNode, Addons[a].Nodes)).ToList();
            return new FocusStateSnapshot(own, Entries.ToList(), FocusedNode, IntersectingCollisionNode);
        }

        public void Apply(FocusCleanupPlan plan)
        {
            ApplyCount++;
            foreach (var addon in plan.ResetFocusNodeOf) Addons[addon].FocusNode = 0;
            Entries.RemoveAll(e => plan.ClearEntryIndices.Contains(e.Index));
            if (plan.ResetFocusedNode) FocusedNode = 0;
            if (plan.ResetIntersectingCollisionNode) IntersectingCollisionNode = 0;
        }
    }
}
