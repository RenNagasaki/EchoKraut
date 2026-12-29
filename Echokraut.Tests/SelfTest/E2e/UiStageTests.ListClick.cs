using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Part <c>ui:list-click</c>: the click on the second row of the filtered Characters list.</summary>
public partial class UiStageTests
{
    private const string ListClick = UiStage.ListClickPartId;
    private static readonly string SecondRow = E2eListSeed.CharacterName(11);

    /// <summary>Clicks like the game: the row drawn at the point decides which page opens.</summary>
    private sealed class RowMouse(FakeWindows windows, Action<string?> open) : IE2eMouse
    {
        public string? Refuses;
        public readonly List<(string? Row, Vector2 Screen)> Clicks = [];
        public readonly List<string> Addons = [];

        public Task<E2eClickResult> ClickAsync(string addon, Vector2 gamePoint, Vector2 gameScreen, CancellationToken ct)
        {
            Addons.Add(addon);
            if (Refuses != null) return Task.FromResult(E2eClickResult.Refused(Refuses));
            var row = windows[OwnedWindowIds.Config].Items!()
                .FirstOrDefault(t => gamePoint.X > t.Rect.X && gamePoint.X < t.Rect.Right && Math.Abs(t.Rect.Y + t.Rect.Height / 2 - gamePoint.Y) < 1)?.Text;
            Clicks.Add((row, gameScreen));
            open(row);
            return Task.FromResult(E2eClickResult.Clicked);
        }
    }

    private static string SearchStep(string text) => $"type:{NativeConfigWindow.CharactersSearchControl}={text}";

    [Fact]
    public async Task ListClick_TheClickedRowsPageOpens_Pass_NoStepOpensIt()
    {
        var chars = SeededCharacters();
        var window = _windows[OwnedWindowIds.Config];
        var counts = new List<int>();
        var type = window.Commands["type"];
        window.Commands["type"] = arg =>
        {
            var ran = type(arg);
            counts.Add(chars.List.Count);
            return ran;
        };
        var mouse = new RowMouse(_windows, row => chars.PageName = row);
        _mouse = mouse;

        var r = await RunPart(ListClick, Seeded(ListClick));

        Assert.Equal($"After 0 and then 10 rows a mouse click on row 2 opened {SecondRow}'s page.", r.Detail);
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal([(SecondRow, _windows.Screen)], mouse.Clicks);
        Assert.Equal([OwnedWindowIds.Config], mouse.Addons);
        Assert.Equal([0, 10], counts);
        Assert.Equal([NativeConfigWindow.CharactersTabStep, SearchStep(UiStage.NoMatch), SearchStep(UiStage.CharactersTerm)], window.Asked);
        Assert.False(window.Open);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(1)]
    public async Task ListClick_AnotherRowsPageOpens_FailsAndNamesIt(int opened)
    {
        var chars = SeededCharacters();
        _mouse = new RowMouse(_windows, _ => chars.PageName = E2eListSeed.CharacterName(opened));

        var r = await RunPart(ListClick, Seeded(ListClick));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"the click on row 2 ({SecondRow}) opened {E2eListSeed.CharacterName(opened)}'s page.", r.Detail);
    }

    [Fact]
    public async Task ListClick_NothingOpens_Fails()
    {
        SeededCharacters();
        _mouse = new RowMouse(_windows, _ => { });

        var r = await RunPart(ListClick, Seeded(ListClick));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"the click on row 2 ({SecondRow}) opened no page.", r.Detail);
    }

    [Fact]
    public async Task ListClick_BlockedClick_FailsWithItsReason()
    {
        SeededCharacters();
        _mouse = new RowMouse(_windows, _ => { }) { Refuses = "not judged, SomeWindowClass in front" };

        var r = await RunPart(ListClick, Seeded(ListClick));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"no click on row 2 ({SecondRow}): not judged, SomeWindowClass in front.", r.Detail);
    }

    [Fact]
    public async Task ListClick_TheNoMatchSearchStillListsRows_FailsWithoutAClick()
    {
        SeededCharacters().List.CountOf = () => 120;
        var mouse = new RowMouse(_windows, _ => { });
        _mouse = mouse;

        var r = await RunPart(ListClick, Seeded(ListClick));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal($"Characters search '{UiStage.NoMatch}' counts 120 rows instead of 0.", r.Detail);
        Assert.Empty(mouse.Clicks);
    }

    [Fact]
    public async Task ListClick_RowsCountedButNotDrawn_FailsWithoutAClick()
    {
        SeededCharacters().List.Visible = 1;
        var mouse = new RowMouse(_windows, _ => { });
        _mouse = mouse;

        var r = await RunPart(ListClick, Seeded(ListClick));

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Equal("the filtered Characters list draws 1 of its 10 rows, no second one to click.", r.Detail);
        Assert.Empty(mouse.Clicks);
    }

    [Fact]
    public async Task ListClick_NotWindows_IsSkippedBeforeAnything()
    {
        _platform = TestHost.MacOs;
        SeededCharacters();
        var mouse = new RowMouse(_windows, _ => { });
        _mouse = mouse;
        var state = OnlyPart(ListClick);

        var r = await RunPart(ListClick, state);

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Equal("Mouse input is only wired for Windows, this host is OSX.", r.Detail);
        Assert.Empty(mouse.Clicks);
        Assert.False(state.Marks.ContainsKey(UiStage.SeedMark));
    }

    [Fact]
    public async Task ListClick_NoMouse_IsSkipped()
    {
        SeededCharacters();

        var r = await RunPart(ListClick, Seeded(ListClick));

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Equal("No mouse wired.", r.Detail);
    }
}
