using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Plugin.Services;
using Echokraut.Helper.Functional;
using Echokraut.Windows;
using Echotools.Logging.Services;
using Echotools.UI;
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
    private const nint GdtPopupNode = 0x2F00;

    private readonly FakeFocusState _focus = new();
    private readonly Mock<IAddonLifecycle> _lifecycle = new();
    private readonly Mock<IFramework> _framework = new();
    private readonly List<nint> _own = [Settings, Gdt];
    private readonly Mock<ILogService> _log = new();
    private readonly DropDownRegistry _registry = new();
    private readonly object _settingsWindow = new();
    private readonly object _gdtWindow = new();
    private readonly List<string> _calls = [];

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
        _focus.OnRead = () => _calls.Add("read");
    }

    private object? WindowAt(nint addon) => addon == Settings ? _settingsWindow : addon == Gdt ? _gdtWindow : null;

    private OwnedAddonFocusGuard Guard(Func<nint, DropDownCollapseResult?>? collapse = null)
        => new(_lifecycle.Object, _framework.Object, _log.Object, () => _own, _focus,
            collapse ?? (addon =>
            {
                _calls.Add($"collapse:{addon:X}");
                return WindowAt(addon) is { } w ? _registry.CollapseOpen(w) : null;
            }),
            addon =>
            {
                _calls.Add($"forget:{addon:X}");
                if (WindowAt(addon) is { } w) _registry.Forget(w);
            });

    /// <summary>An open dropdown of the Game Data Tools window whose popup holds a focus entry while it is open.</summary>
    private FakeDropDown OpenGdtDropDownWithFocusEntry()
    {
        var dropDown = new FakeDropDown { IsCollapsed = false };
        _registry.Register(_gdtWindow, "quest-type", dropDown);
        _focus.ExtraEntries = () => dropDown.IsCollapsed ? [] : [new FocusEntrySnapshot(7, 0, GdtPopupNode)];
        return dropDown;
    }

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
        Assert.Empty(_calls);
        Assert.NotNull(queued);
        queued!();
        Assert.Equal(new[] { 2, 3 }, EntryIndices());
        Assert.Equal(new[] { "collapse:1000", "read" }, _calls);
    }

    [Fact]
    public void PreHide_OwnAddon_CollapsesItsDropDownBeforeReadingFocus()
    {
        var dropDown = OpenGdtDropDownWithFocusEntry();

        Guard().Handle(AddonEvent.PreHide, Gdt);

        Assert.True(dropDown.IsCollapsed);
        Assert.Equal(new[] { "collapse:2000", "read" }, _calls);
        Assert.DoesNotContain(7, EntryIndices());
        Assert.Equal(new[] { 0, 1, 2 }, EntryIndices());
    }

    [Fact]
    public void PreFinalize_OwnAddon_CollapsesThenCleansThenForgets()
    {
        var dropDown = OpenGdtDropDownWithFocusEntry();

        Guard().Handle(AddonEvent.PreFinalize, Gdt);

        Assert.True(dropDown.IsCollapsed);
        Assert.Equal(new[] { "collapse:2000", "read", "forget:2000" }, _calls);
        Assert.Empty(_registry.Registered(_gdtWindow));
        Assert.Equal(new[] { 0, 1, 2 }, EntryIndices());
    }

    [Fact]
    public void PreFinalize_OwnAddon_ForgetsEvenWhenTheCollapseThrows()
    {
        _registry.Register(_gdtWindow, "quest-type", new FakeDropDown { IsCollapsed = false });

        Guard(_ => throw new InvalidOperationException("boom")).Handle(AddonEvent.PreFinalize, Gdt);

        Assert.Equal(new[] { "read", "forget:2000" }, _calls);
        Assert.Empty(_registry.Registered(_gdtWindow));
    }

    [Fact]
    public void ClearFor_OwnAddon_CollapsesBeforeCleaning()
    {
        var dropDown = OpenGdtDropDownWithFocusEntry();

        Guard().ClearFor(Gdt);

        Assert.True(dropDown.IsCollapsed);
        Assert.Equal(new[] { "collapse:2000", "read" }, _calls);
        Assert.Equal(new[] { 0, 1, 2 }, EntryIndices());
    }

    [Fact]
    public void ForeignAddon_NeitherCollapsesNorForgets()
    {
        var dropDown = OpenGdtDropDownWithFocusEntry();
        var guard = Guard();

        guard.Handle(AddonEvent.PreHide, Foreign);
        guard.Handle(AddonEvent.PreFinalize, Foreign);
        guard.ClearFor(Foreign);

        Assert.DoesNotContain(_calls, c => c.StartsWith("collapse") || c.StartsWith("forget"));
        Assert.False(dropDown.IsCollapsed);
        Assert.Equal(new[] { "quest-type" }, _registry.Registered(_gdtWindow));
    }

    [Fact]
    public void PreHide_DropDownThatStaysOpen_IsLoggedAsWarning()
    {
        _registry.Register(_gdtWindow, "quest-type", new FakeDropDown { IsCollapsed = false, IgnoresCollapse = true });

        Guard().Handle(AddonEvent.PreHide, Gdt);

        _log.Verify(l => l.Warning(It.IsAny<string>(), It.Is<string>(m => m.Contains("quest-type") && m.Contains("still open")),
            It.IsAny<Echotools.Logging.DataClasses.EchoEventId>()), Times.Once);
    }

    [Fact]
    public void Dispose_UnregistersLifecycleListener()
    {
        var guard = Guard();
        guard.Dispose();

        _lifecycle.Verify(l => l.UnregisterListener(It.IsAny<IAddonLifecycle.AddonEventDelegate[]>()), Times.Once);
    }

    private sealed class FakeDropDown : IRegisteredDropDown
    {
        public bool IsCollapsed { get; set; } = true;
        public bool IsEnabled { get; private set; } = true;
        public bool IgnoresCollapse { get; init; }
        public void SetEnabled(bool enabled) => IsEnabled = enabled;
        public void Collapse() { if (!IgnoresCollapse) IsCollapsed = true; }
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
        public Action? OnRead { get; set; }
        public Func<IEnumerable<FocusEntrySnapshot>> ExtraEntries { get; set; } = () => [];

        public FocusStateSnapshot Read(IReadOnlyList<nint> ownAddons)
        {
            ReadCount++;
            OnRead?.Invoke();
            Entries.RemoveAll(e => e.Index == 7);
            Entries.AddRange(ExtraEntries());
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
