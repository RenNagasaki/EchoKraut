using System.Collections.Generic;
using Echokraut.Services;
using Echokraut.Windows.E2eUi;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public class E2eSweepStepsTests
{
    [Theory]
    [InlineData("pick:quest-type:3", "quest-type", "3")]
    [InlineData("pick:logs/dialogue:0", "logs/dialogue", "0")]
    [InlineData("slide:global-volume=150", "global-volume", "150")]
    [InlineData("slide:3d-range=-1", "3d-range", "-1")]
    [InlineData("type:voice-search=a=b", "voice-search", "a=b")]
    [InlineData("type:search=", "search", "")]
    public void ParseControlStep_SplitsNameAndArgument(string step, string name, string arg)
    {
        Assert.Equal((name, arg), E2eSweepSteps.ParseControlStep(step));
    }

    [Theory]
    [InlineData("tab:voices")]
    [InlineData("pick:noindex")]
    [InlineData("slide:novalue")]
    [InlineData("dropdown:engine:open")]
    public void ParseControlStep_NoControlStep_IsNull(string step)
    {
        Assert.Equal((null, null), E2eSweepSteps.ParseControlStep(step));
    }

    [Fact]
    public void StepNames_RoundTripThroughTheParser()
    {
        Assert.Equal(("quest-type", "7"), E2eSweepSteps.ParseControlStep(E2eSweepSteps.PickStep("quest-type", 7)));
        Assert.Equal(("3d-range", "42"), E2eSweepSteps.ParseControlStep(E2eSweepSteps.SlideStep("3d-range", 42)));
        Assert.Equal(("search", "Echokraut Selftest 01"), E2eSweepSteps.ParseControlStep(E2eSweepSteps.TypeStep("search", "Echokraut Selftest 01")));
    }

    // The windows register these names as literals (config Logs tab, VC detail window).
    [Theory]
    [InlineData("developer", "text:developer:open-first")]
    [InlineData("clips", "text:clips:open-first")]
    public void TextOpenFirstStep_IsTheNameTheWindowsRegister(string list, string step)
    {
        Assert.Equal(step, E2eSweepSteps.TextOpenFirstStep(list));
        Assert.StartsWith(E2eSweepSteps.TextStepPrefix, step);
    }

    [Fact]
    public void Run_UnknownControl_ReturnsFalse()
    {
        Assert.False(new E2eSweepSteps().Run(E2eSweepSteps.PickStep("quest-type", 0)));
    }

    private sealed class FakeListView : IListScrollView
    {
        public int Total { get; set; }
        public int FirstVisible { get; set; }
        public int VisibleRows { get; set; }
        public readonly List<int> ScrolledTo = [];
        public void ScrollTo(int firstRow) => ScrolledTo.Add(firstRow);
    }

    [Fact]
    public void List_RegistersAListControlReadFromTheView()
    {
        var view = new FakeListView { Total = 150, FirstVisible = 12, VisibleRows = 10 };
        var steps = new E2eSweepSteps().List("voices", view);
        view.FirstVisible = 140;

        var control = Assert.Single(steps.Controls);

        Assert.Equal(new OwnedWindowControl("voices", OwnedWindowControlKind.List, control.Options, null, 140, 150, 10), control);
        Assert.Empty(control.Options);
    }

    [Fact]
    public void List_EndAndStartSteps_ScrollToTheEndAndToRowZero()
    {
        var view = new FakeListView { Total = 150, VisibleRows = 10 };
        var steps = new E2eSweepSteps().List("voices", view);

        Assert.True(steps.Run("list:voices:end"));
        Assert.True(steps.Run("list:voices:start"));

        Assert.Equal([int.MaxValue, 0], view.ScrolledTo);
        Assert.Equal(["list:voices:end", "list:voices:start"], steps.Names);
    }

    [Fact]
    public void List_IsNoPickOrSlideTarget()
    {
        var view = new FakeListView { Total = 150, VisibleRows = 10 };
        var steps = new E2eSweepSteps().List("voices", view);

        Assert.False(steps.Run(E2eSweepSteps.PickStep("voices", 0)));
        Assert.False(steps.Run(E2eSweepSteps.SlideStep("voices", 5)));
        Assert.False(steps.Run(E2eSweepSteps.TypeStep("voices", "x")));
        Assert.Empty(view.ScrolledTo);
    }

    [Fact]
    public void List_NoView_RegistersNothing()
    {
        var steps = new E2eSweepSteps().List("voices", null);

        Assert.Empty(steps.Controls);
        Assert.Empty(steps.Names);
    }
    private sealed class FakeDropDown(List<string> calls) : ISweepDropDown
    {
        public void Open() => calls.Add("open");
        public void Close() => calls.Add("close");
        public nint Node => 0;
        public nint FocusCollisionNode => 0;
    }

    [Fact]
    public void DropDownCase_OpenRunsNavigateBeforeTheOpen_CloseCollapses()
    {
        var calls = new List<string>();
        var steps = new E2eSweepSteps().DropDownCase("engine", new FakeDropDown(calls),
            () => { calls.Add("navigate"); return true; }, []);

        Assert.True(steps.Run("dropdown:engine:open"));
        Assert.True(steps.Run("dropdown:engine:close"));

        Assert.Equal(["navigate", "open", "close"], calls);
        Assert.Equal(["dropdown:engine:open", "dropdown:engine:close"], steps.Names);
    }

    [Fact]
    public void DropDownCase_RefusedNavigate_RefusesTheStepAndLeavesTheDropDownClosed()
    {
        var calls = new List<string>();
        var steps = new E2eSweepSteps().DropDownCase("page-voice", new FakeDropDown(calls), () => false, []);

        Assert.False(steps.Run("dropdown:page-voice:open"));
        Assert.Empty(calls);
    }

    [Fact]
    public void DropDownCase_Switches_AreRunnableButNotListed_AndDeclaredInTheCase()
    {
        var calls = new List<string>();
        var steps = new E2eSweepSteps().DropDownCase("characters:show", new FakeDropDown(calls), () => true,
        [
            DropDownSwitch.Of("top-tab", () => calls.Add("top-tab")),
            new DropDownSwitch("open-other-character", () => false),
        ]);

        Assert.True(steps.Run("switch:characters:show:top-tab"));
        Assert.False(steps.Run("switch:characters:show:open-other-character"));

        Assert.Equal(["top-tab"], calls);
        Assert.Equal(["dropdown:characters:show:open", "dropdown:characters:show:close"], steps.Names);
        var declared = Assert.Single(steps.DropDownCases);
        Assert.Equal("characters:show", declared.Name);
        Assert.Equal(["top-tab", "open-other-character"], declared.Switches);
        Assert.Equal(["characters:show"], steps.DropDowns.Keys);
    }

    [Fact]
    public void SkipDropDown_IsListedWithItsReason_AndHasNoStep()
    {
        var calls = new List<string>();
        var steps = new E2eSweepSteps().SkipDropDown("omnivoice-steps", new FakeDropDown(calls), "engine xtts does not show it");

        Assert.Equal([new OwnedWindowDropDownSkip("omnivoice-steps", "engine xtts does not show it")], steps.Skips);
        Assert.Empty(steps.Names);
        Assert.Empty(steps.DropDownCases);
        Assert.False(steps.Run("dropdown:omnivoice-steps:open"));
        Assert.Empty(calls);
        Assert.Equal(["omnivoice-steps"], steps.DropDowns.Keys);
    }

    [Fact]
    public void DropDownCase_NoNode_DeclaresNothing()
    {
        var steps = new E2eSweepSteps().DropDownCase("engine", null, () => true, []);

        Assert.Empty(steps.Names);
        Assert.Empty(steps.DropDownCases);
    }

    [Theory]
    [InlineData("characters:quests")]
    [InlineData("engine")]
    public void DropDownStepNames_RoundTripThroughTheParser_AlsoWithAColonInTheName(string name)
    {
        Assert.Equal(name, DropDownSteps.NameOf(DropDownSteps.Open(name)));
        Assert.Equal(name, DropDownSteps.NameOf(DropDownSteps.Close(name)));
        Assert.Equal((name, "top-tab"), DropDownSteps.ParseSwitch(DropDownSteps.Switch(name, "top-tab")));
    }

    [Theory]
    [InlineData("tab:characters")]
    [InlineData("dropdown::open")]
    [InlineData("dropdown:engine")]
    [InlineData("pick:quest-type:3")]
    public void DropDownStepNames_OtherSteps_HaveNoName(string step)
    {
        Assert.Null(DropDownSteps.NameOf(step));
        Assert.Equal((null, null), DropDownSteps.ParseSwitch(step));
    }

    [Theory]
    [InlineData("switch:engine")]
    [InlineData("switch:engine:")]
    [InlineData("switch::top-tab")]
    public void ParseSwitch_Malformed_IsNull(string step)
    {
        Assert.Equal((null, null), DropDownSteps.ParseSwitch(step));
    }
}
