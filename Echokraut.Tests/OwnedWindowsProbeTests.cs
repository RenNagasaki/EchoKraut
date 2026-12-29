using System.Collections.Generic;
using System.Linq;
using Echokraut.Services;
using Echokraut.Windows.E2eUi;
using Xunit;

namespace Echokraut.Tests;

public class OwnedWindowsProbeTests
{
    [Fact]
    public void NodeRect_ScalesSizeButNotTheScreenPosition()
    {
        var rect = ProbeGeometry.NodeRect(100, 50, 200, 20, 1.5f);

        Assert.Equal(new ProbeRect(100, 50, 300, 30), rect);
        Assert.Equal(400, rect.Right);
        Assert.Equal(80, rect.Bottom);
    }

    [Fact]
    public void Intersect_NoClipYet_TakesTheNextRect()
    {
        Assert.Equal(new ProbeRect(10, 10, 100, 100), ProbeGeometry.Intersect(null, new ProbeRect(10, 10, 100, 100)));
    }

    [Fact]
    public void Intersect_NestedClips_KeepOnlyTheSharedArea()
    {
        var outer = new ProbeRect(0, 0, 300, 200);
        var inner = new ProbeRect(100, 150, 300, 100);

        Assert.Equal(new ProbeRect(100, 150, 200, 50), ProbeGeometry.Intersect(outer, inner));
    }

    [Fact]
    public void Intersect_DisjointClips_GiveAnEmptyArea()
    {
        var clip = ProbeGeometry.Intersect(new ProbeRect(0, 0, 50, 50), new ProbeRect(100, 100, 10, 10))!.Value;

        Assert.Equal(0, clip.Width);
        Assert.Equal(0, clip.Height);
        Assert.False(ProbeGeometry.Inside(new ProbeRect(100, 100, 5, 5), clip));
    }

    [Theory]
    [InlineData(10, 10, 80, 80, true)]     // well inside
    [InlineData(0, 0, 100, 100, true)]     // exactly the clip
    [InlineData(-0.5f, 0, 100.5f, 100, true)] // within the 1 px slack
    [InlineData(10, 95, 50, 20, false)]    // reaches out at the bottom (scrolled below the panel)
    [InlineData(10, -20, 50, 15, false)]   // above the panel (scrolled out at the top)
    public void Inside_JudgesAgainstTheClipWithOnePixelSlack(float x, float y, float w, float h, bool inside)
    {
        Assert.Equal(inside, ProbeGeometry.Inside(new ProbeRect(x, y, w, h), new ProbeRect(0, 0, 100, 100)));
    }

    [Fact]
    public void Inside_WithoutClip_IsAlwaysInside()
    {
        Assert.True(ProbeGeometry.Inside(new ProbeRect(-500, -500, 10, 10), null));
    }

    [Theory]
    [InlineData(0, 0, 50, 20, 40, 10, 50, 20, true)]   // shares 10x10
    [InlineData(0, 0, 50, 20, 0, 20, 50, 20, false)]   // touching rows
    [InlineData(0, 0, 50, 20, 0, 19.5f, 50, 20, false)] // within the slack
    [InlineData(0, 0, 50, 20, 49.5f, 0, 50, 20, false)] // side by side within the slack
    public void Overlap_NeedsMoreThanTheSlackOnBothAxes(float ax, float ay, float aw, float ah, float bx, float by, float bw, float bh, bool overlap)
    {
        Assert.Equal(overlap, ProbeGeometry.Overlap(new ProbeRect(ax, ay, aw, ah), new ProbeRect(bx, by, bw, bh)));
    }

    [Fact]
    public void Text_CutVertically_OnlyForWrappingTextTallerThanItsNode()
    {
        Assert.True(new OwnedWindowText("two lines", 200, 150, Wraps: true, NodeHeight: 20, DrawHeight: 40).CutVertically);
        Assert.False(new OwnedWindowText("fits", 200, 150, Wraps: true, NodeHeight: 40, DrawHeight: 40.5f).CutVertically);
        Assert.False(new OwnedWindowText("single line", 200, 150, Wraps: false, NodeHeight: 20, DrawHeight: 40).CutVertically);
        Assert.False(new OwnedWindowText("no height read", 200, 150, Wraps: true, NodeHeight: 0, DrawHeight: 40).CutVertically);
    }

    [Fact]
    public void Text_Rect_TakesTheLargerOfNodeAndDrawnSize()
    {
        var text = new OwnedWindowText("t", 100, 140, false, 10, 20, NodeHeight: 30, DrawHeight: 15);

        Assert.Equal(new ProbeRect(10, 20, 140, 30), text.Rect);
    }

    [Fact]
    public void Text_AtScaleOne_RowsApart_AtScaleOneAndAHalf_TheyOverlap()
    {
        // Rows 24 px apart on the screen, 20 px high nodes: 30 px once the window is scaled by 1.5.
        var clip = new ProbeRect(0, 0, 1000, 1000);
        var a1 = ProbeGeometry.Text("a", 10, 100, 200, 20, 80, 14, false, 1f, clip);
        var b1 = ProbeGeometry.Text("b", 10, 124, 200, 20, 80, 14, false, 1f, clip);
        var a15 = ProbeGeometry.Text("a", 10, 100, 200, 20, 80, 14, false, 1.5f, clip);
        var b15 = ProbeGeometry.Text("b", 10, 124, 200, 20, 80, 14, false, 1.5f, clip);

        Assert.False(ProbeGeometry.Overlap(a1.Rect, b1.Rect));
        Assert.True(ProbeGeometry.Overlap(a15.Rect, b15.Rect));
        Assert.Equal(new ProbeRect(10, 100, 300, 30), a15.Rect);
        Assert.Equal(120, a15.DrawWidth);
        Assert.Equal(21, a15.DrawHeight);
    }

    [Fact]
    public void Text_ScaledPastTheClip_IsNotInClip()
    {
        var clip = new ProbeRect(0, 0, 400, 125);

        Assert.True(ProbeGeometry.Text("t", 10, 100, 200, 20, 80, 14, false, 1f, clip).InClip);
        Assert.False(ProbeGeometry.Text("t", 10, 100, 200, 20, 80, 14, false, 1.5f, clip).InClip);
    }

    [Theory]
    [InlineData(0f, 100, 220)]    // left
    [InlineData(0.5f, 190, 310)]  // centred
    [InlineData(1f, 280, 400)]    // right
    public void Text_DrawnRect_FollowsTheAlignmentInScreenPixels_AndKeepsTheClip(float alignment, float left, float right)
    {
        var clip = new ProbeRect(0, 0, 350, 400);

        var text = ProbeGeometry.Text("t", 100, 100, 200, 20, 80, 14, false, 1.5f, clip, alignment);

        Assert.Equal(new ProbeRect(left, 100, 120, 30), text.DrawnRect);
        Assert.Equal(right, text.DrawnRect.Right);
        Assert.Equal(clip, text.Clip);
    }

    [Fact]
    public void Opacity_MultipliesDownTheTree()
    {
        // A dimmed button (0.4) whose disabled label is at 153 of 255 itself.
        var button = ProbeGeometry.Opacity(1f, 102);

        Assert.Equal(0.24f, ProbeGeometry.Opacity(button, 153), 3);
        Assert.Equal(1f, ProbeGeometry.Opacity(1f, 255));
    }

    [Fact]
    public void Color_IsZeroToOnePerChannel()
    {
        Assert.Equal(new System.Numerics.Vector4(1f, 0.2f, 0f, 0.4f), ProbeGeometry.Color(255, 51, 0, 102));
    }

    private sealed class FakeEngineStorageWindow
    {
        public readonly List<string> Removed = [];
        public int Confirms;
        public int Refreshes;
        public int Restarts;
        public bool ConfirmOpen;
        public bool RestartOffered;

        public E2eSweepSteps Steps(params string[] rowIds) => EngineStorageE2eSteps.Add(new E2eSweepSteps(), rowIds,
            id => Removed.Add(id),
            () => { if (!ConfirmOpen) return false; Confirms++; return true; },
            () => Refreshes++,
            () => { if (!RestartOffered) return false; Restarts++; return true; });
    }

    [Fact]
    public void EngineRemove_ReachesTheRowWithThatEngineId()
    {
        var window = new FakeEngineStorageWindow();

        var ran = window.Steps("xtts", "qwen_1_7b").Run(OwnedWindowActions.EngineRemove("qwen_1_7b"));

        Assert.True(ran);
        Assert.Equal(["qwen_1_7b"], window.Removed);
    }

    [Theory]
    [InlineData("qwen")]      // prefix of a row id
    [InlineData("QWEN_1_7B")] // ids are case-sensitive
    [InlineData("")]
    public void EngineRemove_UnknownId_IsRefusedAndRemovesNothing(string id)
    {
        var window = new FakeEngineStorageWindow();

        var ran = window.Steps("xtts", "qwen_1_7b").Run(OwnedWindowActions.EngineRemove(id));

        Assert.False(ran);
        Assert.Empty(window.Removed);
    }

    [Fact]
    public void EngineConfirm_ReachesTheOpenPopup_AndIsRefusedWithoutOne()
    {
        var window = new FakeEngineStorageWindow();
        var steps = window.Steps("xtts");

        Assert.False(steps.Run(OwnedWindowActions.EngineConfirm));
        window.ConfirmOpen = true;
        Assert.True(steps.Run(OwnedWindowActions.EngineConfirm));
        Assert.Equal(1, window.Confirms);
    }

    [Fact]
    public void EngineRestart_IsRefusedWhileNotOffered()
    {
        var window = new FakeEngineStorageWindow();
        var steps = window.Steps("xtts");

        Assert.False(steps.Run(OwnedWindowActions.EngineRestart));
        window.RestartOffered = true;
        Assert.True(steps.Run(OwnedWindowActions.EngineRestart));
        Assert.Equal(1, window.Restarts);
    }

    [Fact]
    public void EngineRefresh_IsTheOnlySweepStep_TheClicksWithSideEffectsAreNotListed()
    {
        var window = new FakeEngineStorageWindow();
        var steps = window.Steps("xtts");

        Assert.Equal([EngineStorageE2eSteps.RefreshStep], steps.Names);
        Assert.True(steps.Run(EngineStorageE2eSteps.RefreshStep));
        Assert.True(steps.Run(OwnedWindowActions.EngineRefresh));
        Assert.Equal(2, window.Refreshes);
        Assert.Empty(window.Removed);
        Assert.Equal(0, window.Confirms);
        Assert.Equal(0, window.Restarts);
    }
    [Theory]
    [InlineData(OwnedWindowProbeKind.DropDowns)]
    [InlineData(OwnedWindowProbeKind.SweepSteps)]
    [InlineData(OwnedWindowProbeKind.RunStep)]
    [InlineData(OwnedWindowProbeKind.Dialogue)]
    public void Route_Talk_GoesToTheToolbar_NotToTheWindowLookup(OwnedWindowProbeKind kind)
    {
        Assert.Equal((OwnedWindowProbeTarget.Talk, (string?)null), OwnedWindowProbeRoute.Of(kind, OwnedWindowIds.Talk));
    }

    [Theory]
    [InlineData(OwnedWindowProbeKind.Open)]
    [InlineData(OwnedWindowProbeKind.Close)]
    [InlineData(OwnedWindowProbeKind.CloseCallback)]
    [InlineData(OwnedWindowProbeKind.Scale)]
    public void Route_Talk_RefusesOpenCloseAndScale(OwnedWindowProbeKind kind)
    {
        Assert.Equal((OwnedWindowProbeTarget.Talk, $"Talk answers only DropDowns, SweepSteps, RunStep and Dialogue, not {kind}"),
            OwnedWindowProbeRoute.Of(kind, OwnedWindowIds.Talk));
    }

    [Fact]
    public void Route_OwnWindow_TakesScale_AndRefusesDialogue()
    {
        Assert.Equal((OwnedWindowProbeTarget.Window, (string?)null), OwnedWindowProbeRoute.Of(OwnedWindowProbeKind.Scale, OwnedWindowIds.Config));
        Assert.Equal((OwnedWindowProbeTarget.Window, "only Talk answers Dialogue, not EchokrautSettings"),
            OwnedWindowProbeRoute.Of(OwnedWindowProbeKind.Dialogue, OwnedWindowIds.Config));
    }

    [Theory]
    [InlineData(1.5f, 1.5f, 1f)]     // unscaled window at a HUD scale of 150 %
    [InlineData(2.25f, 1.5f, 1.5f)]  // the same window drawn at 150 % of its own
    [InlineData(1.5f, 1f, 1.5f)]
    [InlineData(0.8f, 0.8f, 1f)]
    [InlineData(1.5f, 0f, 1.5f)]     // global scale not known
    public void Scale_Own_TakesTheGlobalScaleOut(float addonScale, float globalScale, float own)
    {
        Assert.Equal(own, OwnedWindowScale.Own(addonScale, globalScale), 4);
    }

    [Theory]
    [InlineData(0.25f, null)]
    [InlineData(6f, null)]
    [InlineData(0.2f, "scale 0.2 is outside 0.25 to 6")]
    [InlineData(6.5f, "scale 6.5 is outside 0.25 to 6")]
    [InlineData(float.NaN, "scale NaN is outside 0.25 to 6")]
    public void Scale_Problem_OutsideWhatAWindowReopensWith(float factor, string? problem)
    {
        Assert.Equal(problem, OwnedWindowScale.Problem(factor));
    }

    [Fact]
    public void Union_CoversBothRects()
    {
        Assert.Equal(new ProbeRect(5, 10, 105, 60), ProbeGeometry.Union(new ProbeRect(10, 10, 100, 20), new ProbeRect(5, 30, 50, 40)));
        Assert.Equal(new ProbeRect(0, 0, 100, 100), ProbeGeometry.Union(new ProbeRect(0, 0, 100, 100), new ProbeRect(20, 20, 5, 5)));
    }

    /// <summary>A row of the open list: node 135 x 21 px at (300, y).</summary>
    private static OwnedWindowText Row(string text, float y) => new(text, 135, 60, false, 300, y, 21, 14);

    [Fact]
    public void DrawnOptions_ScrolledList_RowsTopToBottomWithTheirNodeRect()
    {
        var options = TalkDialogueState.DrawnOptions(["NPC001", "NPC002", "NPC003", "NPC004"], [Row("NPC003", 122), Row("NPC002", 100)]);

        Assert.Equal([new TalkRect("NPC002", new ProbeRect(300, 100, 135, 21)), new TalkRect("NPC003", new ProbeRect(300, 122, 135, 21))], options);
    }

    [Theory]
    [InlineData("NPC001 (Male_All-El...")]
    [InlineData("NPC001 (Male_All-El\u2026")]
    public void DrawnOptions_ShortenedRow_AnswersTheFullLabel(string shown)
    {
        var options = TalkDialogueState.DrawnOptions(["NPC001 (Male_All)", "NPC001 (Male_All-Elder)", "NPC002"], [Row(shown, 100), Row("NPC002", 122)]);

        Assert.Equal(["NPC001 (Male_All-Elder)", "NPC002"], options.Select(o => o.Name));
    }

    [Fact]
    public void DrawnOptions_ShortenedRowsFitTwice_NoGuess()
    {
        Assert.Empty(TalkDialogueState.DrawnOptions(["NPC001 (Male_A)", "NPC001 (Male_B)"], [Row("NPC001 (Mal...", 100)]));
    }

    [Fact]
    public void DrawnOptions_UnknownOrNoOrTooManyRows_Empty()
    {
        Assert.Empty(TalkDialogueState.DrawnOptions(["NPC001", "NPC002"], [Row("NPC001", 100), Row("Mute", 122)]));
        Assert.Empty(TalkDialogueState.DrawnOptions(["NPC001"], []));
        Assert.Empty(TalkDialogueState.DrawnOptions(["NPC001"], [Row("NPC001", 100), Row("NPC001", 122)]));
    }

    [Fact]
    public void Dialogue_RectsByName_NullForWhatIsNotShown()
    {
        var state = TalkDialogueState.None with
        {
            Controls = [new TalkRect(TalkControls.Mute, new ProbeRect(1, 2, 3, 4))],
            Options = [new TalkRect("NPC001", new ProbeRect(5, 6, 7, 8))],
        };

        Assert.Equal(new ProbeRect(1, 2, 3, 4), state.Control("mute"));
        Assert.Equal(new ProbeRect(5, 6, 7, 8), state.Option("NPC001"));
        Assert.Null(state.Control("auto-advance"));
        Assert.Null(state.Option("npc001"));
    }

    [Fact]
    public void Route_OwnWindowAndSnapshot()
    {
        Assert.Equal((OwnedWindowProbeTarget.Window, (string?)null),
            OwnedWindowProbeRoute.Of(OwnedWindowProbeKind.CloseCallback, OwnedWindowIds.Config));
        Assert.Equal((OwnedWindowProbeTarget.AllWindows, (string?)null),
            OwnedWindowProbeRoute.Of(OwnedWindowProbeKind.Snapshot, OwnedWindowIds.Talk));
    }

    [Fact]
    public void DropDownState_OpenButNotShown_IsOpenHidden_AndCollisionCountsOverAllRegistered()
    {
        var native = new Dictionary<string, DropDownNativeState>
        {
            ["engine"] = new(Shown: false, CollisionShown: true),
            ["backend"] = new(Shown: true, CollisionShown: true),
            ["pocket-layers"] = new(Shown: true, CollisionShown: false),
        };

        var state = OwnedWindowDropDowns.From(OwnedWindowIds.Config, ["backend", "engine", "pocket-layers"], ["engine", "backend"],
            native, 2, true);

        Assert.Equal(OwnedWindowIds.Config, state.WindowId);
        Assert.Equal(["backend", "engine", "pocket-layers"], state.Registered);
        Assert.Equal(["engine", "backend"], state.Open);
        Assert.Equal(["engine"], state.OpenHidden);
        Assert.Equal(2, state.FocusSlotsUsed);
        Assert.Equal(2, state.CollisionShown);
        Assert.True(state.AddonVisible);
    }

    [Fact]
    public void DropDownState_OpenWithoutNativeState_CountsAsHidden_AndNoCollision()
    {
        var state = OwnedWindowDropDowns.From(OwnedWindowIds.Config, ["engine"], ["engine"],
            new Dictionary<string, DropDownNativeState>(), -1, false);

        Assert.Equal(["engine"], state.OpenHidden);
        Assert.Equal(0, state.CollisionShown);
        Assert.Equal(-1, state.FocusSlotsUsed);
        Assert.False(state.AddonVisible);
    }

    [Theory]
    [InlineData(true, 800, 600, true)]
    [InlineData(true, 0, 600, true)]
    [InlineData(true, 0, 0, false)]
    [InlineData(false, 800, 600, false)]
    [InlineData(false, 0, 0, false)]
    public void CollisionShown_OnlyAVisibleNodeWithASizeCatchesClicks(bool visible, int width, int height, bool expected)
    {
        Assert.Equal(expected, DropDownNativeState.CatchesClicks(visible, width, height));
    }

    [Fact]
    public void DropDownState_NeverOpened_IsCleanEverywhere()
    {
        var state = OwnedWindowDropDowns.From(OwnedWindowIds.GameDataTools, ["quest-type"], [],
            new Dictionary<string, DropDownNativeState> { ["quest-type"] = new(Shown: true, CollisionShown: false) }, 0, true);

        Assert.Empty(state.Open);
        Assert.Empty(state.OpenHidden);
        Assert.Equal(0, state.CollisionShown);
    }
}
