using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>The driver's dropdown probes: what the window manager answers becomes the stage's read records.</summary>
public class E2eUiDriverTests
{
    private readonly OwnedWindowsService _windows = new();
    private readonly List<(OwnedWindowProbeKind Kind, string? Window)> _sent = [];
    private Action<OwnedWindowsProbe> _answer = _ => { };

    public E2eUiDriverTests()
    {
        _windows.ProbeRequested += p =>
        {
            p.Handled = true;
            _sent.Add((p.Kind, p.WindowId));
            _answer(p);
        };
    }

    private E2eUiDriver Driver() => new(_windows, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1));

    private static readonly OwnedWindowDropDowns OpenState = new("EchokrautSettings", ["backend", "engine"], ["engine"], [], 3, 1, true);

    [Fact]
    public async Task DropDowns_StateOfTheAnswer_NoError()
    {
        _answer = p => p.DropDowns = OpenState;

        var read = await Driver().DropDownsAsync(OwnedWindowIds.Config);

        Assert.Same(OpenState, read.State);
        Assert.Null(read.Error);
        Assert.Equal([(OwnedWindowProbeKind.DropDowns, OwnedWindowIds.Config)], _sent);
    }

    [Fact]
    public async Task DropDowns_ProbeError_NoStateAndTheError()
    {
        _answer = p => p.Error = "unknown window X";

        var read = await Driver().DropDownsAsync("X");

        Assert.Null(read.State);
        Assert.Equal("unknown window X", read.Error);
    }

    [Fact]
    public async Task DropDowns_AnswerWithoutState_IsAnError()
    {
        var read = await Driver().DropDownsAsync(OwnedWindowIds.Talk);

        Assert.Null(read.State);
        Assert.Equal("Talk: no dropdown state in the DropDowns answer", read.Error);
    }

    [Fact]
    public async Task DropDowns_NoWindowManager_IsAnError()
    {
        var read = await new E2eUiDriver(new OwnedWindowsService(), a => { a(); return Task.CompletedTask; }, TimeSpan.Zero)
            .DropDownsAsync(OwnedWindowIds.Config);

        Assert.Null(read.State);
        Assert.Equal("no window manager", read.Error);
    }

    [Theory]
    [InlineData(OwnedWindowProbeKind.Close)]
    [InlineData(OwnedWindowProbeKind.CloseCallback)]
    public async Task CloseReadingDropDowns_SendsThatClosePath_ReturnsTheStateReadAfterIt(OwnedWindowProbeKind kind)
    {
        var closed = OpenState with { AddonVisible = false, Open = [], FocusSlotsUsed = 1, CollisionShown = 0 };
        _answer = p => p.DropDowns = closed;

        var read = await Driver().CloseReadingDropDownsAsync(OwnedWindowIds.Config, kind);

        Assert.Same(closed, read.State);
        Assert.Equal([(kind, OwnedWindowIds.Config)], _sent);
    }

    [Fact]
    public async Task CloseReadingDropDowns_WindowNotOpen_TheProbesError()
    {
        _answer = p => p.Error = "EchokrautSettings is not open";

        var read = await Driver().CloseReadingDropDownsAsync(OwnedWindowIds.Config, OwnedWindowProbeKind.CloseCallback);

        Assert.Null(read.State);
        Assert.Equal("EchokrautSettings is not open", read.Error);
    }

    [Fact]
    public async Task CloseReadingDropDowns_AnotherKind_IsRefusedWithoutAProbe()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Driver().CloseReadingDropDownsAsync(OwnedWindowIds.Config, OwnedWindowProbeKind.Open));

        Assert.Empty(_sent);
    }

    [Fact]
    public async Task DropDownCases_CasesAndSkipsOfTheSweepStepsAnswer()
    {
        OwnedWindowDropDownCase[] cases = [new("backend", ["top-tab", "open-at-home"])];
        OwnedWindowDropDownSkip[] skips = [new("omnivoice-steps", "engine xtts does not show it")];
        _answer = p =>
        {
            p.DropDownCases = cases;
            p.Skips = skips;
        };

        var read = await Driver().DropDownCasesAsync(OwnedWindowIds.Config);

        Assert.Same(cases, read.Cases);
        Assert.Same(skips, read.Skips);
        Assert.Null(read.Error);
        Assert.Equal([(OwnedWindowProbeKind.SweepSteps, OwnedWindowIds.Config)], _sent);
    }

    [Fact]
    public async Task DropDownCases_ProbeError_EmptyListsAndTheError()
    {
        _answer = p => p.Error = "unknown window X";

        var read = await Driver().DropDownCasesAsync("X");

        Assert.Empty(read.Cases);
        Assert.Empty(read.Skips);
        Assert.Equal("unknown window X", read.Error);
    }

    [Fact]
    public async Task Dialogue_AsksTheTalkTarget_AndAnswersItsState()
    {
        var shown = TalkDialogueState.None with { Visible = true, Speaker = "Momodi", Text = "Welcome." };
        _answer = p => p.Dialogue = shown;

        var read = await Driver().DialogueAsync();

        Assert.Same(shown, read.State);
        Assert.Null(read.Error);
        Assert.Equal([(OwnedWindowProbeKind.Dialogue, OwnedWindowIds.Talk)], _sent);
    }

    [Fact]
    public async Task Dialogue_ProbeErrorOrNoAnswer_NoStateAndTheReason()
    {
        Assert.Equal(new E2eDialogueRead(null, "Talk: no dialogue state in the Dialogue answer"), await Driver().DialogueAsync());

        _answer = p => p.Error = "NullReferenceException: x";
        Assert.Equal(new E2eDialogueRead(null, "NullReferenceException: x"), await Driver().DialogueAsync());
    }

    [Fact]
    public async Task Scale_OnlyReads()
    {
        var windows = new FakeWindows();
        windows[OwnedWindowIds.Config].Open = true;
        windows[OwnedWindowIds.Config].Scale = 1.2f;

        Assert.Equal(new E2eScaleRead(1.2f, null), await Driver(windows).ScaleAsync(OwnedWindowIds.Config));
        Assert.Equal(1.2f, windows[OwnedWindowIds.Config].Scale);
    }

    [Fact]
    public async Task SetScale_AnswersTheFormerFactor_ThereAndBack()
    {
        var windows = new FakeWindows();
        windows[OwnedWindowIds.Config].Open = true;
        var driver = Driver(windows);

        Assert.Equal(new E2eScaleRead(1f, null), await driver.SetScaleAsync(OwnedWindowIds.Config, 1.5f, default));
        Assert.Equal(1.5f, windows[OwnedWindowIds.Config].Scale);
        Assert.Equal(new E2eScaleRead(1.5f, null), await driver.SetScaleAsync(OwnedWindowIds.Config, 1f, default));
        Assert.Equal(1f, windows[OwnedWindowIds.Config].Scale);
    }

    [Fact]
    public async Task SetScale_ClosedWindow_TheProbesError_NoSecondProbe()
    {
        _answer = p => p.Error = "EchokrautSettings is not open";

        Assert.Equal(new E2eScaleRead(null, "EchokrautSettings is not open"), await Driver().SetScaleAsync(OwnedWindowIds.Config, 1.5f, default));
        Assert.Equal([(OwnedWindowProbeKind.Scale, OwnedWindowIds.Config)], _sent);
    }

    [Fact]
    public async Task SetScale_FactorDoesNotHold_TheFormerFactorAndTheReason()
    {
        _answer = p => p.FormerScale = 1f;

        Assert.Equal(new E2eScaleRead(1f, "EchokrautSettings is at scale 1 after setting 1.5"),
            await Driver().SetScaleAsync(OwnedWindowIds.Config, 1.5f, default));
    }

    private static E2eUiDriver Driver(FakeWindows windows) =>
        new(windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
}
