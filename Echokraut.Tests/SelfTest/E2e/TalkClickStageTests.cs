using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echotools.Logging.Enums;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Stage <c>talk-click</c> on <see cref="TalkClickRig"/>.</summary>
[Collection(LocOverrideCollection.Name)]
public sealed class TalkClickStageTests : IDisposable
{
    private const string AutoAdvance = nameof(Configuration.AutoAdvanceTextAfterSpeechCompleted);

    private readonly TalkClickRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static void AssertFails(SelfTestResult r, string problem)
    {
        Assert.Contains(problem, r.Detail);
        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
    }

    /// <summary>Scale (at every close, too), voice, mute, seed, windows and options are what they were before the stage.</summary>
    private void AssertPutBack()
    {
        Assert.Equal(TalkClickRig.OwnScale, _rig.Main.Scale);
        Assert.All(_rig.Main.SavedScales, s => Assert.Equal(TalkClickRig.OwnScale, s));
        Assert.Equal(TalkClickRig.OwnPosition, _rig.Main.Position);
        Assert.Equal(TalkClickRig.Original, _rig.StoredVoice);
        Assert.False(_rig.NpcData.IsDialogueMuted(TalkClickRig.NpcBaseId));
        Assert.Null(_rig.State.TalkClick);
        Assert.Empty(_rig.SeededNames);
        Assert.Empty(_rig.State.CreatedIds);
        Assert.Equal(0, _rig.SavedClips);
        Assert.False(_rig.Main.Open);
        Assert.False(_rig.QuestionOpen);
        Assert.False(_rig.DropDownOpen);
        Assert.Empty(_rig.State.TouchedOptions);
        Assert.True(_rig.Config.AutoAdvanceTextAfterSpeechCompleted);
        Assert.False(_rig.Config.CancelSpeechOnTextAdvance);
        Assert.False(_rig.Config.ShowExtraOptionsInDialogue);
    }

    // -- the whole run --

    [Fact]
    public async Task EverythingRight_Passes_InTheOrderOfThePlan_AndListsEveryClick()
    {
        var r = await _rig.RunAsync();

        Assert.True(r.Outcome == SelfTestOutcome.Pass, r.Detail);
        Assert.Equal(
        [
            "tab Voices", "tab Engine", "tab Settings", "tab Developer", "tab Home", "tab Characters", "row", "advanced", "delete", "cancel",
            "tab Home", "window",
            "auto-advance", "auto-advance", "voices", "beside", "voices", "option Voice Two.wav", "voices", "option Voice Three.wav",
            "mute", "mute", "box",
        ], _rig.Clicked);
        Assert.Equal(TalkClickStage.MaxClicks, _rig.Clicked.Count);
        Assert.StartsWith("dialogue Tataru: \"Welcome back.\", NPC 1234, epoch 0; window at scale 1.1 (1100x715); then at scale 1.5 (1500x975); 23 click(s): "
                          + "1. tab Voices - tab active, text unchanged, epoch 0. ", r.Detail);
        Assert.Contains("12. window border at scale 1.5 - no effect of its own, text unchanged, epoch 0. ", r.Detail);
        Assert.Contains("18. voice 'Voice Two.wav' - voice stored, dropdown closed, text unchanged, epoch 0 -> 1 (allowed). ", r.Detail);
        Assert.Contains("22. Mute off - mute off, text unchanged, epoch 2 -> 3 (allowed). 23. dialogue box - next text shown. ", r.Detail);
        Assert.Equal(TalkClickRig.SecondText, _rig.Text);
        AssertPutBack();
    }

    [Fact]
    public async Task TheLogAsksToOpenAndToCloseTheDialogue()
    {
        await _rig.RunAsync();

        Assert.Equal(
        [
            "talk-click: open an NPC dialogue with at least two boxes now",
            "talk-click: dialogue found, leave mouse and keyboard alone until the next talk-click line",
            "talk-click: close the dialogue now",
        ], _rig.Log.Where(l => l.StartsWith("talk-click: ", StringComparison.Ordinal)));
        Assert.False(_rig.Visible);
    }

    [Fact]
    public async Task ToolbarClicksComeOnceTheWindowIsClosed()
    {
        var open = new List<bool>();
        _rig.OnClicked = target => { if (target is "auto-advance" or "voices" or "mute" or "box") open.Add(_rig.Main.Open); };

        await _rig.RunAsync();

        Assert.Equal(8, open.Count);
        Assert.DoesNotContain(true, open);
    }

    [Fact]
    public async Task TheBorderClickLiesOutsideTheUnscaledWindow_AndAwayFromEveryText()
    {
        await _rig.RunAsync();

        var point = _rig.Points[_rig.Clicked.IndexOf("window")];
        Assert.True(point.X > 1000 || point.Y > 650, $"{point}");
        Assert.True(point is { X: < 1500, Y: < 975 }, $"{point}");
    }

    // -- judgement --

    [Theory]
    [InlineData("tab Engine", "tab Engine")]
    [InlineData("cancel", "\"Cancel\" in the question")]
    [InlineData("window", "window border at scale 1.5")]
    [InlineData("beside", "dialogue box beside the open voice dropdown")]
    [InlineData("option Voice Two.wav", "voice 'Voice Two.wav'")]
    [InlineData("mute", "Mute on")]
    public async Task AClickThatChangesTheText_Fails_NamesTheClick_AndEndsTheClicks(string target, string click)
    {
        _rig.OnClicked = t => { if (t == target) _rig.Advance(); };

        var r = await _rig.RunAsync();

        AssertFails(r, $"{click} changed the dialogue from Tataru: \"Welcome back.\" to Tataru: \"The house is in order.\"");
        Assert.Equal(target, _rig.Clicked[^1]);
        AssertPutBack();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATabClickThatCancelsTheLine_Fails_AlsoWhenTheLineHadEnded(bool completed)
    {
        _rig.OnClicked = t =>
        {
            if (t != "tab Settings") return;
            if (completed) _rig.CompleteLines();
            _rig.Queue.CancelBySource(TextSource.AddonTalk);
        };

        var r = await _rig.RunAsync();

        AssertFails(r, "tab Settings cancelled the dialogue line (epoch 0 -> 1)");
        Assert.Equal("tab Settings", _rig.Clicked[^1]);
        AssertPutBack();
    }

    [Theory]
    [InlineData("tab Voices", "tab Voices had no effect: 'Voice Name' is not shown")]
    [InlineData("row", "row Echokraut Selftest Batch A had no effect: its page is not shown")]
    [InlineData("delete", "\"Delete saved\" had no effect: 'Cancel' is not shown")]
    [InlineData("cancel", "\"Cancel\" in the question had no effect: the question is still open")]
    [InlineData("auto-advance", "Auto-advance on had no effect: the option is not on")]
    [InlineData("voices", "voice dropdown had no effect: the dropdown is not open")]
    [InlineData("beside", "dialogue box beside the open voice dropdown had no effect: the dropdown is still open")]
    [InlineData("option Voice Two.wav", "voice 'Voice Two.wav' had no effect: the stored voice is 'Voice One.wav' instead of 'Voice Two.wav'")]
    [InlineData("mute", "Mute on had no effect: the NPC's mute is not on")]
    public async Task AClickWithoutItsEffect_Fails(string target, string problem)
    {
        _rig.Dead.Add(target);

        var r = await _rig.RunAsync();

        AssertFails(r, problem);
        Assert.Equal(target, _rig.Clicked[^1]);
        AssertPutBack();
    }

    [Fact]
    public async Task TheLastClickWithoutEffect_Fails()
    {
        _rig.Dead.Add("box");

        AssertFails(await _rig.RunAsync(), "the click on the dialogue box did not advance the dialogue (Tataru: \"Welcome back.\")");
        AssertPutBack();
    }

    [Fact]
    public async Task TheLastClickClosesTheDialogue_IsNotJudged()
    {
        _rig.LastBox = true;

        AssertFails(await _rig.RunAsync(), "not judged, the click on the dialogue box closed the dialogue instead of showing a next text");
        AssertPutBack();
    }

    [Fact]
    public async Task TheLineEndsWhileAutoAdvanceIsOn_AndTheDialogueAdvances_IsNotJudged()
    {
        _rig.OnClicked = t =>
        {
            if (t != "auto-advance" || !_rig.Config.AutoAdvanceTextAfterSpeechCompleted) return;
            _rig.CompleteLines();
            _rig.Advance();
        };

        var r = await _rig.RunAsync();

        AssertFails(r, "not judged, the line ended while Auto-advance was on, so the dialogue may have advanced by itself");
        AssertPutBack();
    }

    [Fact]
    public async Task TheBorderLiesOffTheScreen_IsNotJudged_TheOtherClicksStillRun()
    {
        _rig.Main.Size = new Vector2(1400, 800);

        var r = await _rig.RunAsync();

        AssertFails(r, "not judged, window border at scale 1.5: the right and the bottom border lie off the screen");
        Assert.DoesNotContain("window", _rig.Clicked);
        Assert.Equal("box", _rig.Clicked[^1]);
        AssertPutBack();
    }

    // -- refused clicks --

    [Fact]
    public async Task AClickRefusedEveryTime_FailsAsNotJudged_AfterFiveTriesTwoSecondsApart()
    {
        _rig.Answer = t => t == "tab Voices" ? E2eClickResult.Refused("not judged, Shift is held") : null;

        var r = await _rig.RunAsync();

        AssertFails(r, "not judged, tab Voices: Shift is held");
        Assert.Contains("1. tab Voices - not judged, tab Voices: Shift is held (5 tries). ", r.Detail);
        Assert.Empty(_rig.Clicked);
        Assert.Equal(5, _rig.PressedAt.Count);
        Assert.All(_rig.PressedAt.Zip(_rig.PressedAt.Skip(1), (a, b) => b - a), gap => Assert.Equal(TimeSpan.FromSeconds(2), gap));
        AssertPutBack();
    }

    [Fact]
    public async Task ARefusalBeforeThePress_IsRepeated()
    {
        var refusals = 2;
        _rig.Answer = t => t == "tab Engine" && refusals-- > 0 ? E2eClickResult.Refused("not judged, the mouse was moved meanwhile") : null;

        var r = await _rig.RunAsync();

        Assert.True(r.Outcome == SelfTestOutcome.Pass, r.Detail);
        Assert.Contains("2. tab Engine - tab active, text unchanged, epoch 0 (3 tries). ", r.Detail);
        Assert.Equal(1, _rig.Clicked.Count(c => c == "tab Engine"));
    }

    [Fact]
    public async Task APressedClickThatFailed_IsNeverRepeated()
    {
        _rig.Answer = t => t == "tab Engine" ? E2eClickResult.Failed("the system did not take the button release") : null;

        var r = await _rig.RunAsync();

        AssertFails(r, "not judged, tab Engine: the system did not take the button release");
        Assert.Equal(2, _rig.PressedAt.Count);
        AssertPutBack();
    }

    [Fact]
    public async Task TheDialogueChangesWhileAClickIsRefused_NoClickIsMadeOnTheNewText()
    {
        _rig.Answer = t =>
        {
            if (t != "tab Engine") return null;
            _rig.Advance();
            return E2eClickResult.Refused("not judged, the mouse was moved meanwhile");
        };

        var r = await _rig.RunAsync();

        AssertFails(r, "tab Voices (seen before tab Engine) changed the dialogue from Tataru: \"Welcome back.\" to Tataru: \"The house is in order.\"");
        Assert.Equal(["tab Voices"], _rig.Clicked);
    }

    // -- the wait for a dialogue --

    [Fact]
    public async Task NoDialogueInTime_Fails_AfterTheRequestedMinutes()
    {
        _rig.OpensWhenAsked = null;
        _rig.State.Request = _rig.State.Request with { TalkClickMinutes = 2 };
        var started = _rig.Time.GetUtcNow();

        AssertFails(await _rig.RunAsync(), "no fitting NPC dialogue within 2 min | 0 click(s): none.");
        Assert.InRange(_rig.Time.GetUtcNow() - started, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2.2));
        Assert.Empty(_rig.Clicked);
        Assert.True(_rig.Config.AutoAdvanceTextAfterSpeechCompleted);
        Assert.Empty(_rig.SeededNames);
    }

    [Fact]
    public async Task NoMinutesInTheRequest_WaitsFive()
    {
        _rig.OpensWhenAsked = null;

        AssertFails(await _rig.RunAsync(), "no fitting NPC dialogue within 5 min");
    }

    [Theory]
    [InlineData("voiced", "the game voices it")]
    [InlineData("not queued", "its line is not queued")]
    [InlineData("no npc", "its speaker is no NPC")]
    [InlineData("one other voice", "its voice dropdown offers 1 other voice(s) instead of two")]
    public async Task ADialogueThatDoesNotFit_IsLoggedOnce_AndNotClicked(string fault, string reason)
    {
        _rig.OpensWhenAsked = () =>
        {
            _rig.Open(baseId: fault == "no npc" ? 0 : TalkClickRig.NpcBaseId, queued: fault != "not queued");
            _rig.Dialog.IsVoiced = fault == "voiced";
            if (fault == "one other voice") _rig.Db.DeleteVoice(TalkClickRig.Third);
        };

        var r = await _rig.RunAsync();

        AssertFails(r, $"no fitting NPC dialogue within 5 min, the last one did not fit: {reason}");
        Assert.Single(_rig.Log, l => l == $"talk-click: this dialogue does not fit, {reason}; go on or open another one");
        Assert.Empty(_rig.Clicked);
    }

    [Fact]
    public async Task ADialogueThatDoesNotFit_DoesNotEndTheWait()
    {
        var misfits = 0;
        var ctx = new E2eContext(_rig.State, () => { }, text =>
        {
            if (text.StartsWith("talk-click: open ", StringComparison.Ordinal)) { _rig.Dialog.IsVoiced = true; _rig.Open(); }
            if (text.StartsWith("talk-click: this dialogue does not fit", StringComparison.Ordinal)) { misfits++; _rig.Dialog.IsVoiced = false; }
            if (text.StartsWith("talk-click: close ", StringComparison.Ordinal)) _rig.Close();
        });

        var r = await _rig.Stage().RunAsync(ctx, CancellationToken.None);

        Assert.True(r.Outcome == SelfTestOutcome.Pass, r.Detail);
        Assert.Equal(1, misfits);
    }

    // -- way back --

    [Fact]
    public async Task TheDialogueStaysOpen_Fails_AndAutoAdvanceStaysOff_AlsoForCleanup()
    {
        _rig.ClosesWhenAsked = false;

        var r = await _rig.RunAsync();

        AssertFails(r, "way back, end of the dialogue: the dialogue is still open after 5 min, Auto-advance stays off");
        Assert.False(_rig.Config.AutoAdvanceTextAfterSpeechCompleted);
        Assert.DoesNotContain(AutoAdvance, _rig.State.TouchedOptions.Keys);
        Assert.NotEmpty(_rig.AutoAdvanceWhileClosing);
        Assert.DoesNotContain(true, _rig.AutoAdvanceWhileClosing);
        Assert.Equal(TalkClickRig.Original, _rig.StoredVoice);
    }

    [Fact]
    public async Task ATimeout_PutsEverythingBack_AndSaysWhereItStopped()
    {
        using var timeout = new CancellationTokenSource();
        _rig.OnClicked = t => { if (t == "option Voice Two.wav") timeout.Cancel(); };

        var r = await _rig.RunAsync(timeout.Token);

        AssertFails(r, "stopped after voice 'Voice Two.wav': the stage ran out of time or the run was cancelled");
        AssertPutBack();
    }

    [Fact]
    public async Task ATimeoutAtTheLargeScale_SavesTheOriginalScale()
    {
        using var timeout = new CancellationTokenSource();
        _rig.OnClicked = t => { if (t == "window") timeout.Cancel(); };

        await _rig.RunAsync(timeout.Token);

        Assert.Equal([TalkClickRig.OwnScale], _rig.Main.SavedScales);
        AssertPutBack();
    }

    [Theory]
    [InlineData("window")]
    [InlineData("option Voice Two.wav")]
    [InlineData("mute")]
    public async Task AnUnload_SendsNoFurtherProbe_AndTheRestartedStagePutsTheOriginalsBack(string target)
    {
        using var stop = new CancellationTokenSource();
        var probes = 0;
        _rig.OnClicked = t =>
        {
            if (t != target) return;
            _rig.Unload();
            stop.Cancel();
            probes = _rig.Probes.Count;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _rig.RunAsync(stop.Token));

        Assert.Equal(probes, _rig.Probes.Count);
        Assert.NotNull(_rig.State.TalkClick);
        Assert.Contains(AutoAdvance, _rig.State.TouchedOptions.Keys);

        _rig.OnClicked = null;
        _rig.Clicked.Clear();
        var restarted = new E2eContext(_rig.State, () => { }, text =>
        {
            if (text.StartsWith("talk-click: close ", StringComparison.Ordinal)) _rig.Close();
        });
        var r = await _rig.Stage().RunAsync(restarted, CancellationToken.None);

        Assert.True(r.Outcome == SelfTestOutcome.Pass, r.Detail);
        Assert.Contains("put back from an earlier attempt: ", r.Detail);
        Assert.Equal(TalkClickStage.MaxClicks, _rig.Clicked.Count);
        AssertPutBack();
    }

    [Fact]
    public void AnOriginalInTheState_IsNeverOverwritten()
    {
        var voice = new E2eTalkClickVoice("Tataru", Genders.Female, NpcRaces.Lalafell, 1, "a");
        _rig.Restorer.KeepWindow(_rig.Ctx, 1.1f, new Vector2(60, 40));
        _rig.Restorer.KeepVoice(_rig.Ctx, voice);
        _rig.Restorer.KeepMute(_rig.Ctx, new E2eTalkClickMute(1, true));

        _rig.Restorer.KeepWindow(_rig.Ctx, 1.5f, Vector2.Zero);
        _rig.Restorer.KeepVoice(_rig.Ctx, voice with { VoiceKey = "b" });
        _rig.Restorer.KeepMute(_rig.Ctx, new E2eTalkClickMute(1, false));

        Assert.Equal(new E2eTalkClickOriginals(1.1f, voice, new E2eTalkClickMute(1, true), new E2eTalkClickPlace(60, 40)), _rig.State.TalkClick);
    }

    [Fact]
    public async Task AMutedNpc_IsUnmutedAndMutedAgain()
    {
        _rig.Open();
        _rig.Close();
        _rig.NpcData.MuteDialogue(TalkClickRig.NpcBaseId);

        var r = await _rig.RunAsync();

        Assert.True(r.Outcome == SelfTestOutcome.Pass, r.Detail);
        Assert.Contains("21. Mute off - ", r.Detail);
        Assert.Contains("22. Mute on - ", r.Detail);
        Assert.True(_rig.NpcData.IsDialogueMuted(TalkClickRig.NpcBaseId));
    }

    // -- when it runs --

    [Fact]
    public async Task TheClipIsNotGenerated_FailsBeforeAskingForADialogue()
    {
        _rig.GenerationWorks = () => false;

        AssertFails(await _rig.RunAsync(), "the clip of Echokraut Selftest Batch A was not saved (BackendFailed)");
        Assert.DoesNotContain("talk-click: open an NPC dialogue with at least two boxes now", _rig.Log);
        Assert.Empty(_rig.SeededNames);
        Assert.True(_rig.Config.AutoAdvanceTextAfterSpeechCompleted);
    }

    [Fact]
    public async Task NotOnTheE2eConfig_NotOnWindows_WithoutLiveGeneration_IsSkipped_AndTouchesNothing()
    {
        Assert.Equal(SelfTestOutcome.Skipped, (await _rig.Stage(TestHost.MacOs).RunAsync(_rig.Ctx, CancellationToken.None)).Outcome);
        _rig.Config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        Assert.Equal(SelfTestOutcome.Skipped, (await _rig.RunAsync()).Outcome);
        _rig.Config.EchokrauTts.InstanceType = AlltalkInstanceType.Local;
        _rig.State.ConfigIsE2e = false;
        Assert.Equal(SelfTestOutcome.Skipped, (await _rig.RunAsync()).Outcome);

        Assert.Empty(_rig.Probes);
        Assert.Empty(_rig.State.TouchedOptions);
    }

    [Fact]
    public void Stage_RunsOnlyWhenListed()
    {
        var request = _rig.State.Request;

        Assert.False(_rig.Stage().IsIn(request));
        Assert.True(_rig.Stage().IsIn(request with { Stages = ["first-time", "talk-click"] }));
        Assert.Equal(["first-time"], _rig.Stage().Needs);
    }

    // -- points --

    private static OwnedWindowState Window(Vector2 size, params OwnedWindowText[] texts) =>
        new("w", true, true, Vector2.Zero, size, new Vector2(1920, 1080), texts);

    [Fact]
    public void StripPoint_TextsAlongTheWholeBorder_IsNoPoint()
    {
        var right = new OwnedWindowText("a", 20, 20, false, 1450, 0, NodeHeight: 975);
        var bottom = new OwnedWindowText("b", 1500, 20, false, 0, 940, NodeHeight: 20);

        Assert.Equal((null, "every point of the border is closer than 40 px to a text"), TalkClickStage.StripPoint(Window(new Vector2(1500, 975), right, bottom), 1.5f));
    }

    [Fact]
    public void StripPoint_BottomOffTheScreen_TakesTheRightBorder()
    {
        var (point, problem) = TalkClickStage.StripPoint(Window(new Vector2(1500, 1200)), 1.5f);

        Assert.Null(problem);
        Assert.Equal(1494, point!.Value.X);
        Assert.InRange(point.Value.Y, 60, 1079);
    }

    [Fact]
    public void FreePoint_KeepsAwayFromToolbarAndOptions_NearestToTheCentre()
    {
        var talk = new ProbeRect(100, 100, 400, 200);
        var state = new TalkDialogueState(true, "a", "b", new Vector2(1920, 1080), talk, new ProbeRect(100, 260, 400, 40), [],
            [new TalkRect("o", new ProbeRect(260, 100, 240, 160))]);

        Assert.Equal(new Vector2(240, 200), TalkClickStage.FreePoint(state));
        Assert.Null(TalkClickStage.FreePoint(state with { Toolbar = talk }));
    }
}
