using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Plugin.Services;
using Echokraut.Windows.Native;
using Echotools.UI;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public class TalkDropDownCollapseTests
{
    private readonly List<(AddonEvent Event, string Addon, IAddonLifecycle.AddonEventDelegate Handler)> _listeners = [];
    private readonly Mock<IAddonLifecycle> _lifecycle = new();
    private readonly DropDownRegistry _registry = new();
    private readonly object _toolbar = new();
    private readonly List<DropDownCollapseResult> _hideCollapses = [];

    public TalkDropDownCollapseTests()
    {
        _lifecycle.Setup(l => l.RegisterListener(It.IsAny<AddonEvent>(), It.IsAny<string>(), It.IsAny<IAddonLifecycle.AddonEventDelegate>()))
            .Callback<AddonEvent, string, IAddonLifecycle.AddonEventDelegate>((e, n, h) => _listeners.Add((e, n, h)));
        _lifecycle.Setup(l => l.UnregisterListener(It.IsAny<AddonEvent>(), It.IsAny<string>(), It.IsAny<IAddonLifecycle.AddonEventDelegate>()))
            .Callback<AddonEvent, string, IAddonLifecycle.AddonEventDelegate>((e, n, h) =>
                _listeners.RemoveAll(l => l.Event == e && l.Addon == n && l.Handler == h));
    }

    private TalkDropDownCollapse Listener() => new(_lifecycle.Object, _registry, _toolbar, _hideCollapses.Add);

    /// <summary>Dispatches like Dalamud: only listeners registered for that event and addon name.</summary>
    private void Fire(AddonEvent type, string addon)
    {
        foreach (var listener in _listeners.Where(l => l.Event == type && l.Addon == addon).ToList())
            listener.Handler(type, null!);
    }

    private FakeDropDown OpenVoiceDropDown()
    {
        var dropDown = new FakeDropDown { IsCollapsed = false };
        _registry.Register(_toolbar, "talk-voice", dropDown);
        return dropDown;
    }

    [Theory]
    [InlineData(AddonEvent.PreHide)]
    [InlineData(AddonEvent.PreFinalize)]
    public void TalkHideOrFinalize_CollapsesTheOwnersOpenDropDown(AddonEvent type)
    {
        var dropDown = OpenVoiceDropDown();
        using var _ = Listener();

        Fire(type, "Talk");

        Assert.True(dropDown.IsCollapsed);
        var result = Assert.Single(_hideCollapses);
        Assert.Equal(new[] { "talk-voice" }, result.Collapsed);
        Assert.Empty(result.Failed);
    }

    [Fact]
    public void TalkHide_LeavesOtherOwnersDropDownsOpen()
    {
        OpenVoiceDropDown();
        var foreign = new FakeDropDown { IsCollapsed = false };
        _registry.Register(new object(), "engine", foreign);
        using var _ = Listener();

        Fire(AddonEvent.PreHide, "Talk");

        Assert.False(foreign.IsCollapsed);
    }

    [Fact]
    public void OtherAddonsEvents_DoNothing()
    {
        var dropDown = OpenVoiceDropDown();
        using var _ = Listener();

        Fire(AddonEvent.PreHide, "SelectString");
        Fire(AddonEvent.PreFinalize, "_TextError");

        Assert.False(dropDown.IsCollapsed);
        Assert.Empty(_hideCollapses);
    }

    [Fact]
    public void TalkHide_NothingOpen_RunsNoHideSideEffects()
    {
        _registry.Register(_toolbar, "talk-voice", new FakeDropDown { IsCollapsed = true });
        using var _ = Listener();

        Fire(AddonEvent.PreHide, "Talk");

        Assert.Empty(_hideCollapses);
    }

    [Fact]
    public void Dispose_UnregistersListeners_LaterEventDoesNothing()
    {
        var dropDown = OpenVoiceDropDown();
        Listener().Dispose();

        Fire(AddonEvent.PreHide, "Talk");
        Fire(AddonEvent.PreFinalize, "Talk");

        Assert.Empty(_listeners);
        Assert.False(dropDown.IsCollapsed);
        Assert.Empty(_hideCollapses);
    }

    [Fact]
    public void AfterHideCollapse_ClearsSuppressionAndPauseAndStopsPausedAudio()
    {
        // OnCollapsed of the collapse itself armed the suppression just before.
        var state = new TalkDropDownState(IsOpen: false, SuppressNextAdvance: true, PausedForDropDown: true);

        var hide = state.AfterHideCollapse();

        Assert.Equal(new TalkDropDownState(false, false, false), hide.State);
        Assert.True(hide.StopPausedAudio);
    }

    [Fact]
    public void AfterHideCollapse_NothingPaused_StopsNoAudio()
    {
        var hide = new TalkDropDownState(IsOpen: true, SuppressNextAdvance: false, PausedForDropDown: false).AfterHideCollapse();

        Assert.Equal(new TalkDropDownState(false, false, false), hide.State);
        Assert.False(hide.StopPausedAudio);
    }

    [Fact]
    public void AfterRowHideCollapse_ClearsTheSuppressionTheCollapseArmedAndResumesPausedAudio()
    {
        var afterCollapseCallback = new TalkDropDownState(IsOpen: true, SuppressNextAdvance: false, PausedForDropDown: true)
            .AfterClickCollapse();

        var hide = afterCollapseCallback.AfterRowHideCollapse();

        Assert.Equal(new TalkDropDownState(false, false, false), hide.State);
        Assert.True(hide.ResumePausedAudio);
    }

    [Fact]
    public void AfterRowHideCollapse_NothingPaused_ResumesNothing()
    {
        var hide = new TalkDropDownState(IsOpen: true, SuppressNextAdvance: true, PausedForDropDown: false).AfterRowHideCollapse();

        Assert.Equal(new TalkDropDownState(false, false, false), hide.State);
        Assert.False(hide.ResumePausedAudio);
    }

    [Fact]
    public void AfterClickCollapse_SuppressesTheNextAdvanceAndKeepsThePause()
    {
        var state = new TalkDropDownState(IsOpen: true, SuppressNextAdvance: false, PausedForDropDown: true);

        Assert.Equal(new TalkDropDownState(false, true, true), state.AfterClickCollapse());
    }

    private static readonly TalkDropDownState Closed = new(IsOpen: false, SuppressNextAdvance: false, PausedForDropDown: false);

    [Fact]
    public void RouteClick_OnToolbar_DropDownClosed_IsConsumed_StateUnchanged()
    {
        var route = Closed.RouteClick(insideOwnedWindow: false, toolbarVisible: true, onToolbar: true);

        Assert.Equal(new TalkClickRoute(Closed, Consumed: true, CollapseDropDown: false), route);
    }

    [Fact]
    public void RouteClick_OutsideToolbar_DropDownClosed_AdvancesTheDialogue()
    {
        var route = Closed.RouteClick(insideOwnedWindow: false, toolbarVisible: true, onToolbar: false);

        Assert.Equal(new TalkClickRoute(Closed, Consumed: false, CollapseDropDown: false), route);
    }

    [Fact]
    public void RouteClick_InsideOwnedWindow_IsConsumed_EvenWithTheToolbarHidden()
    {
        var route = Closed.RouteClick(insideOwnedWindow: true, toolbarVisible: false, onToolbar: false);

        Assert.True(route.Consumed);
        Assert.False(route.CollapseDropDown);
    }

    [Fact]
    public void RouteClick_ToolbarHidden_NotOwned_AdvancesAndKeepsAPendingSuppress()
    {
        var pending = Closed with { SuppressNextAdvance = true };

        var route = pending.RouteClick(insideOwnedWindow: false, toolbarVisible: false, onToolbar: false);

        Assert.Equal(new TalkClickRoute(pending, Consumed: false, CollapseDropDown: false), route);
    }

    [Fact]
    public void RouteClick_OutsideToolbar_DropDownOpen_CollapsesAndConsumes_KeepsThePause()
    {
        var open = new TalkDropDownState(IsOpen: true, SuppressNextAdvance: false, PausedForDropDown: true);

        var route = open.RouteClick(insideOwnedWindow: false, toolbarVisible: true, onToolbar: false);

        Assert.Equal(new TalkClickRoute(new TalkDropDownState(false, false, true), Consumed: true, CollapseDropDown: true), route);
    }

    [Fact]
    public void RouteClick_OnToolbar_DropDownOpen_IsConsumed_WithoutCollapsing()
    {
        var open = Closed with { IsOpen = true };

        var route = open.RouteClick(insideOwnedWindow: false, toolbarVisible: true, onToolbar: true);

        Assert.Equal(new TalkClickRoute(open, Consumed: true, CollapseDropDown: false), route);
    }

    [Fact]
    public void RouteClick_ConfirmInputAfterAPickCollapse_IsSwallowedOnce()
    {
        var picked = Closed with { SuppressNextAdvance = true };

        var first = picked.RouteClick(insideOwnedWindow: false, toolbarVisible: true, onToolbar: false);
        var second = first.State.RouteClick(insideOwnedWindow: false, toolbarVisible: true, onToolbar: false);

        Assert.True(first.Consumed);
        Assert.Equal(Closed, first.State);
        Assert.False(second.Consumed);
    }

    private sealed class FakeDropDown : IRegisteredDropDown
    {
        public bool IsCollapsed { get; set; } = true;
        public bool IsEnabled { get; private set; } = true;
        public void SetEnabled(bool enabled) => IsEnabled = enabled;
        public void Collapse() => IsCollapsed = true;
    }
}
