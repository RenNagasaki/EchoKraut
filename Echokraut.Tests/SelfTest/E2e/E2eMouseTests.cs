using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary><see cref="E2eMouse"/> against a simulated desktop: when a button may go down and what is always undone.</summary>
public class E2eMouseTests
{
    private const nint Game = 100;
    private const nint Browser = 200;
    private const string Addon = OwnedWindowIds.Config;
    private static readonly Vector2 Screen = new(1920, 1080);
    private static readonly Vector2 Row = new(600, 400);
    private static readonly Vector2 Title = new(500, 120);
    private static readonly DesktopPoint Rest = new(7, 9);

    /// <summary>A desktop with the game's client area at <see cref="Origin"/>; a press on it brings the game to the front.</summary>
    private sealed class Desktop : IE2eMouseNative
    {
        public nint Window = Game;
        public nint Front = Game;
        public nint Covering = Game;
        public Vector2 Client = Screen;
        public DesktopPoint Origin = new(0, 0);
        public DesktopPoint At = Rest;
        public bool PressActivates = true;
        public bool TakesPress = true;
        public int RefusedReleases;
        public bool Swapped;
        public readonly HashSet<int> Held = [];
        public readonly List<string> Buttons = [];
        public readonly List<DesktopPoint> Presses = [];
        public readonly List<DesktopPoint> Moves = [];

        public nint GameWindow() => Window;
        public nint ForegroundWindow() => Front;
        public nint WindowAt(DesktopPoint point) => Covering;
        public string ClassOf(nint window) => window == Browser ? "BrowserClass" : "GameClass";
        public Vector2 ClientSize(nint window) => Client;
        public DesktopPoint? ClientToDesktop(nint window, DesktopPoint client) => new(client.X + Origin.X, client.Y + Origin.Y);
        public DesktopPoint? Cursor() => At;
        public bool MoveCursor(DesktopPoint point) { At = point; Moves.Add(point); return true; }
        public bool IsDown(int virtualKey) => Held.Contains(virtualKey);
        public bool ButtonsSwapped() => Swapped;

        public bool SendButton(PhysicalMouseButton button, bool down)
        {
            if (down && !TakesPress) return false;
            if (!down && RefusedReleases-- > 0) return false;
            Buttons.Add($"{button} {(down ? "down" : "up")}");
            if (!down) return true;
            Presses.Add(At);
            if (PressActivates) Front = Game;
            return true;
        }
    }

    private readonly Desktop _desktop = new();
    private Func<string?> _hit = () => Addon;
    private Vector2? _title = Title;
    private Func<CancellationToken, Task> _frames = _ => Task.CompletedTask;
    private TimeProvider _time = TimeProvider.System;

    private Task<E2eClickResult> ClickOn(string addon, Vector2? point = null, CancellationToken ct = default) =>
        new E2eMouse(_desktop, Addon, () => Task.FromResult(_hit()), () => Task.FromResult(_title), (_, c) => _frames(c), _time)
            .ClickAsync(addon, point ?? Row, Screen, ct);

    private async Task<string?> Click(Vector2? point = null, CancellationToken ct = default)
    {
        var result = await ClickOn(Addon, point, ct);
        Assert.Equal(_desktop.Presses.Count == 0, result.Outcome == E2eClickOutcome.Refused);
        return result.Problem;
    }

    private void AssertNoPress()
    {
        Assert.Empty(_desktop.Buttons);
        Assert.Equal(Rest, _desktop.At);
    }

    [Theory]
    [InlineData(1920, 1080, 600, 400, 600, 400)]
    [InlineData(2880, 1620, 600, 400, 900, 600)]
    [InlineData(1280, 720, 600, 400, 400, 266)]
    [InlineData(1920, 1080, 0, 0, 0, 0)]
    [InlineData(1920, 1080, 1919, 1079, 1919, 1079)]
    public void ToClient_ScalesGamePixelsToTheClientArea(float clientX, float clientY, float x, float y, int expectedX, int expectedY) =>
        Assert.Equal(new DesktopPoint(expectedX, expectedY), E2eMouse.ToClient(new Vector2(x, y), Screen, new Vector2(clientX, clientY)));

    [Theory]
    [InlineData(-1, 400)]
    [InlineData(600, -0.5f)]
    [InlineData(1920, 400)]
    [InlineData(600, 1080)]
    [InlineData(float.NaN, 400)]
    public void ToClient_OutsideTheClientArea_IsNull(float x, float y) =>
        Assert.Null(E2eMouse.ToClient(new Vector2(x, y), Screen, Screen));

    [Fact]
    public void ToClient_MinimizedWindowOrUnknownScreen_IsNull()
    {
        Assert.Null(E2eMouse.ToClient(Vector2.Zero, Screen, Vector2.Zero));
        Assert.Null(E2eMouse.ToClient(Vector2.Zero, Vector2.Zero, Screen));
    }

    [Fact]
    public void Input_HasTheSizeSendInputExpects() => Assert.Equal(40, Marshal.SizeOf<E2eMouse.Win32Mouse.Input>());

    [Fact]
    public async Task GameInFront_PressesOnceAtTheScaledOffsetTarget_ReleasesAndPutsTheCursorBack()
    {
        _desktop.Client = new Vector2(2880, 1620);
        _desktop.Origin = new DesktopPoint(-2000, 30);

        Assert.Null(await Click());

        Assert.Equal([new DesktopPoint(-1100, 630)], _desktop.Presses);
        Assert.Equal(["Left down", "Left up"], _desktop.Buttons);
        Assert.Equal(Rest, _desktop.At);
    }

    [Fact]
    public async Task SwappedButtons_SendThePhysicalRightOne()
    {
        _desktop.Swapped = true;

        Assert.Null(await Click());

        Assert.Equal(["Right down", "Right up"], _desktop.Buttons);
    }

    [Fact]
    public async Task HitTestIsAskedWhileTheCursorIsOnTheTarget()
    {
        var asked = new List<DesktopPoint>();
        _hit = () => { asked.Add(_desktop.At); return Addon; };

        Assert.Null(await Click());

        Assert.Equal([new DesktopPoint(600, 400)], asked);
    }

    [Theory]
    [InlineData("ChatLog", "ChatLog")]
    [InlineData(null, "no window")]
    public async Task AnotherAddonUnderTheCursor_NoPress(string? hit, string named)
    {
        _hit = () => hit;

        Assert.Equal($"not judged, the game's hit test finds {named} under the cursor instead of {Addon}", await Click());
        AssertNoPress();
    }

    [Fact]
    public async Task CursorMovedDuringTheHover_NoPress()
    {
        _hit = () => { _desktop.At = new DesktopPoint(603, 400); return Addon; };

        Assert.Equal("not judged, the mouse was moved meanwhile", await Click());
        AssertNoPress();
    }

    [Theory]
    [InlineData(0x10, "Shift")]
    [InlineData(0x11, "Ctrl")]
    [InlineData(0x12, "Alt")]
    [InlineData(0x01, "a mouse button")]
    [InlineData(0x02, "a mouse button")]
    [InlineData(0x04, "a mouse button")]
    public async Task HeldKeyOrButton_NoPress_BeforeAndDuringTheHover(int held, string name)
    {
        _desktop.Held.Add(held);
        Assert.Equal($"not judged, {name} is held", await Click());
        AssertNoPress();
        Assert.Empty(_desktop.Moves);

        _desktop.Held.Clear();
        _hit = () => { _desktop.Held.Add(held); return Addon; };
        Assert.Equal($"not judged, {name} is held", await Click());
        AssertNoPress();
    }

    [Fact]
    public async Task AnotherWindowOverTheTarget_NoPress_CursorNeverMoved()
    {
        _desktop.Covering = Browser;

        Assert.Equal("not judged, BrowserClass in front", await Click());
        AssertNoPress();
        Assert.Empty(_desktop.Moves);
    }

    [Fact]
    public async Task AnotherWindowComesOverTheTargetDuringTheHover_NoPress()
    {
        _hit = () => { _desktop.Covering = Browser; return Addon; };

        Assert.Equal("not judged, BrowserClass in front", await Click());
        AssertNoPress();
    }

    [Fact]
    public async Task AnotherWindowComesToTheFrontDuringTheHover_NoPress()
    {
        _hit = () => { _desktop.Front = Browser; return Addon; };

        Assert.Equal("not judged, BrowserClass in front", await Click());
        AssertNoPress();
    }

    [Fact]
    public async Task TargetOutsideTheClientArea_NoPress()
    {
        Assert.Equal("not judged, the target is outside the game's client area", await Click(new Vector2(2000, 400)));
        AssertNoPress();
    }

    [Fact]
    public async Task NoGameWindow_NoPress()
    {
        _desktop.Window = 0;

        Assert.Equal("not judged, no game window found", await Click());
        AssertNoPress();
    }

    [Fact]
    public async Task GameInTheBackground_TitleClickFirst_ThenTheTarget()
    {
        _desktop.Front = Browser;

        Assert.Null(await Click());

        Assert.Equal([new DesktopPoint(500, 120), new DesktopPoint(600, 400)], _desktop.Presses);
        Assert.Equal(["Left down", "Left up", "Left down", "Left up"], _desktop.Buttons);
        Assert.Equal(Rest, _desktop.At);
    }

    [Fact]
    public async Task ExpectedAddonIsTheOnePassedIn()
    {
        _hit = () => "Talk";

        Assert.Equal(E2eClickResult.Clicked, await ClickOn("Talk"));
        Assert.Equal([new DesktopPoint(600, 400)], _desktop.Presses);
    }

    [Fact]
    public async Task MainWindowUnderTheCursorInsteadOfTheExpectedAddon_NoPress()
    {
        Assert.Equal(E2eClickResult.Refused($"not judged, the game's hit test finds {Addon} under the cursor instead of Talk"), await ClickOn("Talk"));
        AssertNoPress();
    }

    [Fact]
    public async Task GameInTheBackground_AnotherExpectedAddon_TheTitleIsStillTheMainWindows()
    {
        _desktop.Front = Browser;
        _hit = () => _desktop.At == new DesktopPoint(500, 120) ? Addon : "Talk";

        Assert.Equal(E2eClickResult.Clicked, await ClickOn("Talk"));

        Assert.Equal([new DesktopPoint(500, 120), new DesktopPoint(600, 400)], _desktop.Presses);
    }

    [Fact]
    public async Task ClickMade_HasNoProblem()
    {
        var result = await ClickOn(Addon);

        Assert.Equal(E2eClickOutcome.Clicked, result.Outcome);
        Assert.Null(result.Problem);
    }

    [Fact]
    public async Task ReleaseNeverTaken_IsAFailureAfterThePress()
    {
        _desktop.RefusedReleases = int.MaxValue;

        Assert.Equal(E2eClickResult.Failed("the system did not take the button release"), await ClickOn(Addon));
    }

    [Theory]
    [InlineData(1)] // while the button is down
    [InlineData(2)] // after the release
    public async Task NoFrameAfterThePress_IsAFailure_NoFrameBeforeIt_ARefusal(int buttonsSent)
    {
        const string problem = "not judged, the game drew no frame within 3 s";
        _frames = _ => _desktop.Buttons.Count == buttonsSent ? Task.FromException(new TimeoutException()) : Task.CompletedTask;
        Assert.Equal(E2eClickResult.Failed(problem), await ClickOn(Addon));
        Assert.Equal(["Left down", "Left up"], _desktop.Buttons);

        _desktop.Buttons.Clear();
        _frames = _ => Task.FromException(new TimeoutException());
        Assert.Equal(E2eClickResult.Refused(problem), await ClickOn(Addon));
        AssertNoPress();
    }

    [Fact]
    public async Task TitleClickedButTheTargetIsCovered_IsARefusal()
    {
        _desktop.Front = Browser;
        _hit = () => _desktop.At == new DesktopPoint(500, 120) ? Addon : "ChatLog";

        Assert.Equal(E2eClickResult.Refused($"not judged, the game's hit test finds ChatLog under the cursor instead of {Addon}"), await ClickOn(Addon));
        Assert.Equal([new DesktopPoint(500, 120)], _desktop.Presses);
    }

    [Fact]
    public async Task GameStaysInTheBackground_OnlyTheTitleClick()
    {
        _desktop.Front = Browser;
        _desktop.PressActivates = false;

        Assert.Equal(E2eClickResult.Refused("not judged, BrowserClass in front"), await ClickOn(Addon));

        Assert.Equal([new DesktopPoint(500, 120)], _desktop.Presses);
        Assert.Equal(["Left down", "Left up"], _desktop.Buttons);
        Assert.Equal(Rest, _desktop.At);
    }

    [Fact]
    public async Task GameInTheBackground_AnotherAddonOverTheTitle_NoPress()
    {
        _desktop.Front = Browser;
        _hit = () => "ChatLog";

        Assert.Equal($"not judged, the game's hit test finds ChatLog under the cursor instead of {Addon}", await Click());
        AssertNoPress();
    }

    [Fact]
    public async Task GameInTheBackground_NoTitleShown_NoPress()
    {
        _desktop.Front = Browser;
        _title = null;

        Assert.Equal($"not judged, BrowserClass in front, and {Addon} shows no title to click", await Click());
        AssertNoPress();
    }

    [Fact]
    public async Task CancelledWhileTheButtonIsDown_ReleasedAndCursorBack()
    {
        using var cancel = new CancellationTokenSource();
        _frames = ct =>
        {
            if (_desktop.Buttons.Count == 1) cancel.Cancel();
            return ct.IsCancellationRequested ? Task.FromCanceled(ct) : Task.CompletedTask;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Click(ct: cancel.Token));

        Assert.Equal(["Left down", "Left up"], _desktop.Buttons);
        Assert.Equal(Rest, _desktop.At);
    }

    [Fact]
    public async Task CancelledDuringTheHover_NoPress()
    {
        using var cancel = new CancellationTokenSource();
        _hit = () => { cancel.Cancel(); return Addon; };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Click(ct: cancel.Token));

        AssertNoPress();
    }

    [Fact]
    public async Task FrameWaitThrowsWhileTheButtonIsDown_ReleasedAndCursorBack()
    {
        _frames = _ => _desktop.Buttons.Count == 1 ? Task.FromException(new InvalidOperationException("unloaded")) : Task.CompletedTask;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Click());

        Assert.Equal(["Left down", "Left up"], _desktop.Buttons);
        Assert.Equal(Rest, _desktop.At);
    }

    [Fact]
    public async Task GameFreezesWhileTheButtonIsDown_ReleasedAfterTheLimit()
    {
        var time = new FakeTimeProvider();
        _time = time;
        _frames = _ => _desktop.Buttons.Count == 1 ? new TaskCompletionSource().Task : Task.CompletedTask;

        var click = Click();
        Assert.Equal(["Left down"], _desktop.Buttons);
        time.Advance(E2eMouse.FrameLimit);

        Assert.Equal("not judged, the game drew no frame within 3 s", await click);
        Assert.Equal(["Left down", "Left up"], _desktop.Buttons);
        Assert.Equal(Rest, _desktop.At);
    }

    [Fact]
    public async Task ReleaseRefusedOnce_IsRepeated()
    {
        _desktop.RefusedReleases = 1;

        Assert.Null(await Click());

        Assert.Equal(["Left down", "Left up"], _desktop.Buttons);
    }

    [Fact]
    public async Task ReleaseNeverTaken_IsReported()
    {
        _desktop.RefusedReleases = int.MaxValue;

        Assert.Equal("the system did not take the button release", await Click());
        Assert.Equal(Rest, _desktop.At);
    }

    [Fact]
    public async Task PressNotTaken_IsReported_NoReleaseSent()
    {
        _desktop.TakesPress = false;

        Assert.Equal("not judged, the system did not take the button press", await Click());
        AssertNoPress();
    }

    private static OwnedWindowState Window(params OwnedWindowText[] texts) =>
        new(Addon, true, true, new Vector2(100, 50), new Vector2(900, 700), Screen, texts, "Echokraut");

    [Fact]
    public void TitlePoint_BetweenTheTitleAndTheRightEdge_OnTheTitlesLine()
    {
        var window = Window(new OwnedWindowText("Echokraut", 300, 80, false, 112, 300, 20, 20),
            new OwnedWindowText("Echokraut", 86, 88, false, 112, 57, 31, 23));

        Assert.Equal(new Vector2(600, 72.5f), E2eMouse.TitlePoint(window));
    }

    [Fact]
    public void TitlePoint_ClosedOrWithoutADrawnTitle_IsNull()
    {
        var titled = Window(new OwnedWindowText("Echokraut", 86, 88, false, 112, 57, 31, 23));

        Assert.Null(E2eMouse.TitlePoint(null));
        Assert.Null(E2eMouse.TitlePoint(titled with { IsOpen = false }));
        Assert.Null(E2eMouse.TitlePoint(Window(new OwnedWindowText("Home", 86, 88, false, 112, 57, 31, 23))));
    }
}
