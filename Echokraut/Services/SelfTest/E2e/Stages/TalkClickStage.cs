using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services.Queue;
using Echokraut.Services.SelfTest.Checks;
using Echokraut.Windows.E2eUi;
using Echokraut.Windows.Native;
using Echotools.Logging.Enums;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Opt-in stage <c>talk-click</c> (plan 2026-12-29-e2e-talk-click, <c>start.sh --talk-click MIN</c>): the developer opens one NPC
/// dialogue, the stage clicks the main window and the dialogue toolbar with the real mouse. No click may change the
/// dialogue's text or cancel its line; the last one, on the dialogue box, must advance it. Every click is judged by its own
/// effect, the unchanged speaker and text, and the cancel epoch; a click that was not made fails as "not judged".
/// </summary>
public sealed class TalkClickStage : E2eStage
{
    public const string StageId = "talk-click";
    internal const int DefaultMinutes = 5;
    internal const float LargeScale = 1.5f;
    internal const int Tries = 5;
    /// <summary>With every tab shown: 10 in the window, 2 at the large scale, 11 on the dialogue.</summary>
    internal const int MaxClicks = 23;

    internal const string OpenLine = "talk-click: open an NPC dialogue with at least two boxes now";
    internal const string HandsOffLine = "talk-click: dialogue found, leave mouse and keyboard alone until the next talk-click line";
    internal const string CloseLine = "talk-click: close the dialogue now";

    internal static readonly TimeSpan GenerationWait = TimeSpan.FromMinutes(3);
    internal static readonly TimeSpan ClosingWait = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SetupWait = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan WayBackWait = TimeSpan.FromMinutes(2);
    /// <summary>One attempt of the mouse: hover, hold and release.</summary>
    private static readonly TimeSpan MouseWait = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan TargetWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan EffectWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan EpochWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TextWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Steady = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest one click may take: its target, every try, its effect and the epoch coming to rest.</summary>
    internal static readonly TimeSpan ClickBudget =
        TargetWait + Tries * MouseWait + (Tries - 1) * RetryPause + EffectWait + EpochWait;

    private const string Config = OwnedWindowIds.Config;
    private const string Question = NativeConfigWindow.CharactersConfirmId;
    private const string AutoAdvanceOption = nameof(Configuration.AutoAdvanceTextAfterSpeechCompleted);
    private const string CancelOption = nameof(Configuration.CancelSpeechOnTextAdvance);
    private const string ToolbarOption = nameof(Configuration.ShowExtraOptionsInDialogue);
    private const float StripInset = 6;
    private const float StripCorner = 60;
    private const float StripTextDistance = 40;
    private const float DialogueMargin = 20;
    private const float PointStep = 20;
    private const float FullOpacity = 0.9f;

    private readonly Configuration _config;
    private readonly E2eUiDriver _ui;
    private readonly IE2eMouse _mouse;
    private readonly IDialogStateService _dialog;
    private readonly IVoiceMessageQueue _queue;
    private readonly INpcDataService _npcData;
    private readonly IDatabaseService _db;
    private readonly E2eCharacterClipsSeed _seed;
    private readonly IVoiceClipManagerService _clips;
    private readonly E2eTalkClickRestorer _restorer;
    private readonly IHostPlatformService _platform;
    private readonly Func<ClientLanguage> _language;
    private readonly Func<string?> _voiceKey;
    private readonly TimeProvider _time;

    /// <param name="voiceKey">The voice of the seeded clips; null = no voice enabled.</param>
    public TalkClickStage(Configuration config, E2eUiDriver ui, IE2eMouse mouse, IDialogStateService dialog, IVoiceMessageQueue queue,
        INpcDataService npcData, IDatabaseService db, E2eCharacterClipsSeed seed, IVoiceClipManagerService clips,
        E2eTalkClickRestorer restorer, IHostPlatformService platform, Func<ClientLanguage> language, Func<string?> voiceKey,
        TimeProvider? time = null)
    {
        _config = config;
        _ui = ui;
        _mouse = mouse;
        _dialog = dialog;
        _queue = queue;
        _npcData = npcData;
        _db = db;
        _seed = seed;
        _clips = clips;
        _restorer = restorer;
        _platform = platform;
        _language = language;
        _voiceKey = voiceKey;
        _time = time ?? TimeProvider.System;
    }

    public override string Id => StageId;
    public override bool ExplicitOnly => true;
    public override IReadOnlyList<string> Needs => [FirstTimeStage.StageId];

    public override TimeSpan Timeout => SetupWait + GenerationWait + TimeSpan.FromMinutes(E2eRequest.MaxTalkClickMinutes) + TextWait
                                        + MaxClicks * ClickBudget + WayBackWait + ClosingWait;

    private sealed class Run(E2eContext ctx)
    {
        public E2eContext Ctx { get; } = ctx;
        public List<string> Problems { get; } = [];
        public List<string> Notes { get; } = [];
        public List<string> Clicks { get; } = [];
        public List<string> WayBack { get; } = [];
        public VoiceClipEntity? SavedClip { get; set; }
        public E2eTalkClickBaseline Baseline { get; set; } = new("", "");
        public uint NpcBaseId { get; set; }
        /// <summary>The epoch the next click is judged against.</summary>
        public long Epoch { get; set; }
        public string LastClick { get; set; } = "opening the dialogue";

        public void Problem(string text)
        {
            Problems.Add(text);
            Ctx.Progress($"talk-click: {text}");
        }
    }

    /// <summary>Where to click, or why not (yet).</summary>
    private readonly record struct Target(Vector2 Point, Vector2 Screen, string? Problem)
    {
        public static Target At(ProbeRect rect, Vector2 screen) => new(new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), screen, null);
        public static Target None(string problem) => new(default, default, problem);
    }

    /// <summary>
    /// One click. <see cref="Effect"/> answers null once it is there, else what is missing; without one only text and epoch
    /// count. <see cref="Shown"/> is the effect in the report. <see cref="MayCancel"/>: the plugin stops the line by design
    /// (a pick, Mute), so only the text counts.
    /// </summary>
    private sealed record Click(string Name, string Addon, Func<Task<Target>> Target, Func<Task<string?>>? Effect, string Shown, bool MayCancel = false);

    public override async Task<SelfTestResult> RunAsync(E2eContext ctx, CancellationToken ct)
    {
        if (!ctx.State.ConfigIsE2e) return SelfTestResult.Skip("Only on an E2E config (after reset), never on the real one.");
        if (LiveGeneration.SkipIfNone(_config) is { } skip) return skip;
        if (!_platform.IsWindows) return SelfTestResult.Skip($"Mouse input is only wired for Windows, this host is {_platform.Host}.");
        if (_voiceKey() is not { Length: > 0 } voice) return SelfTestResult.Fail("No enabled voice for the seeded character.");

        var run = new Run(ctx);
        try
        {
            if (await PlayAsync(run, voice, ct).ConfigureAwait(false) is { } problem) run.Problem(problem);
        }
        catch (OperationCanceledException) when (!ctx.Unloading.IsCancellationRequested)
        {
            run.Problem($"stopped after {run.LastClick}: the stage ran out of time or the run was cancelled");
        }
        finally
        {
            if (!ctx.Unloading.IsCancellationRequested) await WayBackAsync(run).ConfigureAwait(false);
        }
        return FromProblems(run.Problems, Detail(run));
    }

    private static string Detail(Run run) =>
        $"{string.Join("; ", run.Notes)}{(run.Notes.Count > 0 ? "; " : "")}{Number(run.Clicks.Count)} click(s): " +
        $"{(run.Clicks.Count == 0 ? "none." : string.Join(" ", run.Clicks))} Way back: {(run.WayBack.Count == 0 ? "nothing" : string.Join(", ", run.WayBack))}.";

    private async Task<string?> PlayAsync(Run run, string voice, CancellationToken ct) =>
        await SetUpAsync(run, voice, ct).ConfigureAwait(false)
        ?? await WaitForDialogueAsync(run, ct).ConfigureAwait(false)
        ?? await ClickWindowAsync(run, ct).ConfigureAwait(false)
        ?? await ClickLargeWindowAsync(run, ct).ConfigureAwait(false)
        ?? await CloseWindowAsync(run, ct).ConfigureAwait(false)
        ?? await ClickAutoAdvanceAsync(run, ct).ConfigureAwait(false)
        ?? await ClickVoicesAsync(run, ct).ConfigureAwait(false)
        ?? await ClickMuteAsync(run, ct).ConfigureAwait(false)
        ?? await ClickDialogueBoxAsync(run, ct).ConfigureAwait(false);

    // -- before the clicks --

    private async Task<string?> SetUpAsync(Run run, string voice, CancellationToken ct)
    {
        var ctx = run.Ctx;
        // What an unloaded run left changed goes first: read as an original it would stay changed for good.
        var left = await _restorer.RestoreAsync(ctx, ct).ConfigureAwait(false);
        if (left.Problems.Count > 0) return $"left by an earlier attempt: {string.Join(", ", left.Problems)}";
        if (left.Restored.Count > 0) run.Notes.Add($"put back from an earlier attempt: {string.Join(", ", left.Restored)}");

        E2eOptions.Set(ctx.State, _config, AutoAdvanceOption, false);
        E2eOptions.Set(ctx.State, _config, CancelOption, true);
        E2eOptions.Set(ctx.State, _config, ToolbarOption, true);
        ctx.Save();
        _config.Save();

        if (await DropStaleRowsAsync(ctx, ct).ConfigureAwait(false) is { } stale) return stale;
        var language = _language();
        _seed.Seed(ctx, language, voice);
        var row = _seed.RowOf(E2eCharacterClipsSeed.NameA, language);
        if ((await _clips.MissingClips([row], null, ct).ConfigureAwait(false)).FirstOrDefault() is not { } clip)
            return $"{row.Name} has no clip to generate";
        VoiceClipGenerationResult generated;
        try
        {
            generated = await _clips.GenerateForVoiceClip(clip, ct).WaitAsync(GenerationWait, _time, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return $"the clip of {row.Name} was not generated within {Number((int)GenerationWait.TotalMinutes)} min";
        }
        if (generated != VoiceClipGenerationResult.Generated || !_clips.HasLocalAudio(clip))
            return $"the clip of {row.Name} was not saved ({generated}), its \"Delete saved\" would stay dimmed";
        run.SavedClip = clip;
        return null;
    }

    /// <summary>A reopened window first shows the rows it had: without this a click could open the page of a removed character.</summary>
    private async Task<string?> DropStaleRowsAsync(E2eContext ctx, CancellationToken ct)
    {
        if (!ctx.State.CreatedIds.Contains(CleanupStage.CharacterPrefix + E2eCharacterClipsSeed.NameA)) return null;
        if (_seed.Remove(ctx) is { Count: > 0 } left) return $"an earlier seed is still there: {string.Join(", ", left)}";
        return await _ui.OpenAsync(Config, ct).ConfigureAwait(false)
               ?? await FilterAsync(0, ct).ConfigureAwait(false)
               ?? await _ui.CloseAsync(Config, ct).ConfigureAwait(false);
    }

    private async Task<string?> FilterAsync(int rows, CancellationToken ct)
    {
        var step = E2eSweepSteps.TypeStep(NativeConfigWindow.CharactersSearchControl, E2eCharacterClipsSeed.NamePrefix);
        if (await PollAsync(() => _ui.StepAsync(Config, step, ct), refused => refused == null, TargetWait, ct).ConfigureAwait(false) is { } error)
            return $"{step}: {error}";
        var shown = await PollAsync(async () => (await _ui.ControlsAsync(Config).ConfigureAwait(false))
            .FirstOrDefault(c => c.Name == NativeConfigWindow.CharactersListName)?.Max, max => max == rows, TargetWait, ct).ConfigureAwait(false);
        return shown == rows ? null : $"the Characters search lists {shown?.ToString(CultureInfo.InvariantCulture) ?? "no"} rows instead of {Number(rows)}";
    }

    private async Task<string?> WaitForDialogueAsync(Run run, CancellationToken ct)
    {
        run.Ctx.Progress(OpenLine);
        var minutes = run.Ctx.Request.TalkClickMinutes ?? DefaultMinutes;
        var deadline = _time.GetUtcNow() + TimeSpan.FromMinutes(minutes);
        (string Dialogue, DateTimeOffset Since)? misfit = null;
        string? logged = null, lastReason = null;
        while (true)
        {
            var read = await _ui.DialogueAsync().ConfigureAwait(false);
            var reason = read.Error;
            if (read.State is { Visible: true } state)
            {
                reason = Fit(state).Misfit;
                if (reason == null && await SettledAsync(ct).ConfigureAwait(false) is { } settled)
                {
                    TakeBaseline(run, settled.State, settled.Message);
                    return null;
                }
                reason ??= "its text or its line did not come to rest";
            }
            if (reason == null) misfit = null;
            else
            {
                // A line needs a moment from the box to the queue: only a reason that stays is one.
                var dialogue = $"{read.State?.Speaker}|{read.State?.Text}|{reason}";
                if (misfit?.Dialogue != dialogue) misfit = (dialogue, _time.GetUtcNow());
                else if (logged != dialogue && _time.GetUtcNow() - misfit.Value.Since >= 2 * Steady)
                {
                    logged = dialogue;
                    lastReason = reason;
                    run.Ctx.Progress($"talk-click: this dialogue does not fit, {reason}; go on or open another one");
                }
            }
            if (_time.GetUtcNow() >= deadline)
                return $"no fitting NPC dialogue within {Number(minutes)} min{(lastReason == null ? "" : $", the last one did not fit: {lastReason}")}";
            await Task.Delay(Poll, _time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The message of a dialogue the clicks can be judged on, or why this one is none.</summary>
    private (VoiceMessage? Message, string? Misfit) Fit(TalkDialogueState state)
    {
        if (_dialog.IsVoiced) return (null, "the game voices it");
        if (_dialog.CurrentVoiceMessage is not { Speaker: { } speaker, Source: TextSource.AddonTalk } message) return (null, "Echokraut has no line for it");
        var entry = PlaybackWatch.AllEntries(_queue).FirstOrDefault(e => ReferenceEquals(e.Message, message));
        if (entry is null or { State: VoiceMessageState.Cancelled or VoiceMessageState.Failed }) return (null, "its line is not queued");
        if (message.NpcBaseId == 0) return (null, "its speaker is no NPC");
        if (state.Text.Length == 0) return (null, "it shows no text");
        var others = OtherVoices(speaker, speaker.voice).Count;
        return others >= 2 ? (message, null) : (null, $"its voice dropdown offers {Number(others)} other voice(s) instead of two");
    }

    /// <summary>The same text and line in two reads (the box writes letter by letter); null when they do not come to rest.</summary>
    private async Task<(TalkDialogueState State, VoiceMessage Message)?> SettledAsync(CancellationToken ct)
    {
        await Task.Delay(Steady, _time, ct).ConfigureAwait(false);
        var deadline = _time.GetUtcNow() + TextWait;
        (E2eTalkClickBaseline Shown, VoiceMessage Message)? last = null;
        while (_time.GetUtcNow() < deadline)
        {
            if ((await _ui.DialogueAsync().ConfigureAwait(false)).State is not { Visible: true } state
                || Fit(state).Message is not { } message) return null;
            var shown = E2eTalkClickBaseline.Of(state);
            if (last is { } before && before.Shown == shown && ReferenceEquals(before.Message, message)) return (state, message);
            last = (shown, message);
            await Task.Delay(2 * Poll, _time, ct).ConfigureAwait(false);
        }
        return null;
    }

    private void TakeBaseline(Run run, TalkDialogueState state, VoiceMessage message)
    {
        run.Baseline = E2eTalkClickBaseline.Of(state);
        run.NpcBaseId = message.NpcBaseId;
        run.Epoch = Epoch();
        run.Notes.Add(string.Create(CultureInfo.InvariantCulture, $"dialogue {run.Baseline}, NPC {run.NpcBaseId}, epoch {run.Epoch}"));
        run.Ctx.Progress(HandsOffLine);
    }

    // -- the main window --

    /// <summary>A text only that tab's page shows (English key).</summary>
    private static string MarkerOf(int tab) => tab switch
    {
        DeveloperModeView.HomeTab => HomeView.WhatIsVoicedLabel,
        DeveloperModeView.CharactersTab => "Race - gender",
        DeveloperModeView.VoicesTab => "Voice Name",
        DeveloperModeView.BackendTab => "Remote Server",
        DeveloperModeView.SettingsTab => SettingsPageView.TitleKeyOf(SettingsPageView.Storage),
        DeveloperModeView.DeveloperTab => "Clear logs",
        _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, "no marker text"),
    };

    private async Task<string?> ClickWindowAsync(Run run, CancellationToken ct)
    {
        if (await _ui.OpenAsync(Config, ct).ConfigureAwait(false) is { } openError) return openError;
        var scale = await _ui.ScaleAsync(Config).ConfigureAwait(false);
        if (scale.Factor is not { } factor) return $"window scale: {scale.Error}";
        if (await _ui.StateAsync(Config).ConfigureAwait(false) is not { } opened) return $"{Config} is not in the snapshot";
        _restorer.KeepWindow(run.Ctx, factor, opened.Position);
        run.Notes.Add($"window at scale {Factor(factor)} ({SizeOf(opened)})");

        // The window opens on Home: Home after the others makes every click change the tab, Characters last is for the row.
        foreach (var (index, label) in DeveloperModeView.MainTabs(_config.HasLiveGeneration, _config.DeveloperMode)
                     .OrderBy(t => t.Index switch { DeveloperModeView.CharactersTab => 2, DeveloperModeView.HomeTab => 1, _ => 0 }))
            if (await ClickTabAsync(run, index, label, "", ct).ConfigureAwait(false) is { } tabProblem) return tabProblem;

        if (await FilterAsync(E2eCharacterClipsSeed.Characters.Count, ct).ConfigureAwait(false) is { } filterError) return filterError;
        const string name = E2eCharacterClipsSeed.NameA;
        var advanced = Loc.S("Advanced");
        var delete = Loc.S("Delete saved");
        var cancel = Loc.S("Cancel");
        return await ClickAsync(run, new Click($"row {name}", Config, TextIn(Config, name), async () =>
                       UiStage.ShowsPageOf(await _ui.StateAsync(Config).ConfigureAwait(false), name) ? null : "its page is not shown", "page shown"), ct)
                   .ConfigureAwait(false)
               ?? await ClickAsync(run, new Click("\"Advanced\" on the page", Config, TextIn(Config, $"[+] {advanced}"),
                   ShowsIn(Config, $"[-] {advanced}"), "fold open"), ct).ConfigureAwait(false)
               // Dimmed until the page has loaded its clips.
               ?? await ClickAsync(run, new Click("\"Delete saved\"", Config, TextIn(Config, delete, undimmed: true),
                   ShowsIn(Question, cancel), "question open"), ct).ConfigureAwait(false)
               ?? await ClickAsync(run, new Click("\"Cancel\" in the question", Question, TextIn(Question, cancel), async () =>
                   await _ui.StateAsync(Question).ConfigureAwait(false) is { IsOpen: true } ? "the question is still open"
                   : _clips.HasLocalAudio(run.SavedClip!) ? null : "the saved clip is gone", "question closed, clip kept"), ct).ConfigureAwait(false);
    }

    private async Task<string?> ClickTabAsync(Run run, int tab, string label, string where, CancellationToken ct)
    {
        var name = $"tab {label}{where}";
        var content = Loc.S(MarkerOf(tab));
        if (await _ui.StateAsync(Config).ConfigureAwait(false) is { } before && before.Shows(content))
            return E2eTalkClickChecks.NotJudged($"{name}: '{content}' is already shown before the click");
        return await ClickAsync(run, new Click(name, Config, TextIn(Config, Loc.S(label)), ShowsIn(Config, content), "tab active"), ct).ConfigureAwait(false);
    }

    private async Task<string?> ClickLargeWindowAsync(Run run, CancellationToken ct)
    {
        var set = await _ui.SetScaleAsync(Config, LargeScale, ct).ConfigureAwait(false);
        if (set.Error != null) return $"window scale: {set.Error}";
        if (await _ui.MoveAsync(Config, Vector2.Zero, ct).ConfigureAwait(false) is { } moveError) return $"window to the top left: {moveError}";
        if (await _ui.StateAsync(Config).ConfigureAwait(false) is not { } large) return $"{Config} is not in the snapshot";
        run.Notes.Add($"then at scale {Factor(LargeScale)} ({SizeOf(large)})");

        var where = $" at scale {Factor(LargeScale)}";
        if (await ClickTabAsync(run, DeveloperModeView.HomeTab, "Home", where, ct).ConfigureAwait(false) is { } tabProblem) return tabProblem;

        if (await _ui.StateAsync(Config).ConfigureAwait(false) is not { } home) return $"{Config} is not in the snapshot";
        var strip = StripPoint(home, LargeScale);
        if (strip.Point is { } point)
            return await ClickAsync(run, new Click($"window border{where}", Config, () => Task.FromResult(new Target(point, home.Screen, null)),
                null, "no effect of its own"), ct).ConfigureAwait(false);
        // The other clicks do not depend on this one: it fails the stage, they still run.
        run.Problem(E2eTalkClickChecks.NotJudged($"window border{where}: {strip.Problem}"));
        return null;
    }

    /// <summary>
    /// The point of the window's right or bottom border that lies farthest from every text, at least 40 px. It is outside the
    /// rectangle the window would have without its scale, so a hit test that forgets the scale misses it.
    /// </summary>
    internal static (Vector2? Point, string? Problem) StripPoint(OwnedWindowState window, float scale)
    {
        var (from, to) = (window.Position, window.Position + window.Size);
        var unscaled = window.Position + window.Size / scale;
        var candidates = new List<Vector2>();
        for (var y = from.Y + StripCorner; y <= to.Y - StripCorner; y += PointStep) candidates.Add(new Vector2(to.X - StripInset, y));
        for (var x = from.X + StripCorner; x <= to.X - StripCorner; x += PointStep) candidates.Add(new Vector2(x, to.Y - StripInset));
        var onScreen = candidates.Where(p => (p.X > unscaled.X || p.Y > unscaled.Y) && IsOn(p, window.Screen)).ToList();
        if (onScreen.Count == 0) return (null, "the right and the bottom border lie off the screen");
        var (point, distance) = onScreen
            .Select(p => (Point: p, Distance: window.Texts.Select(t => DistanceTo(t.Rect, p)).DefaultIfEmpty(float.MaxValue).Min()))
            .MaxBy(c => c.Distance);
        return distance >= StripTextDistance
            ? (point, null)
            : (null, string.Create(CultureInfo.InvariantCulture, $"every point of the border is closer than {StripTextDistance} px to a text"));
    }

    private async Task<string?> CloseWindowAsync(Run run, CancellationToken ct)
    {
        var (done, problem) = await _restorer.RestoreScaleAsync(run.Ctx, ct).ConfigureAwait(false);
        if (problem != null) return problem;
        if (done != null) run.WayBack.Add(done);
        return await _ui.CloseAsync(Config, ct).ConfigureAwait(false);
    }

    // -- the dialogue --

    private async Task<string?> ClickAutoAdvanceAsync(Run run, CancellationToken ct)
    {
        var speaking = PlaybackWatch.AllEntries(_queue).Where(e => !e.IsTerminal && e.Message.Source == TextSource.AddonTalk).ToList();
        var problem = await ClickOptionAsync(true).ConfigureAwait(false) ?? await ClickOptionAsync(false).ConfigureAwait(false);
        if (problem == null || !speaking.Any(e => e.State == VoiceMessageState.Completed)
            || await UnchangedAsync(run, "Auto-advance", ct).ConfigureAwait(false) == null) return problem;
        return E2eTalkClickChecks.NotJudged($"the line ended while Auto-advance was on, so the dialogue may have advanced by itself: {problem}");

        Task<string?> ClickOptionAsync(bool on) => ClickAsync(run, new Click($"Auto-advance {OnOff(on)}", OwnedWindowIds.Talk,
            () => OnToolbarAsync(run, TalkControls.AutoAdvance),
            () => Task.FromResult(_config.AutoAdvanceTextAfterSpeechCompleted == on ? null : $"the option is not {OnOff(on)}"),
            $"option {OnOff(on)}"), ct);
    }

    private async Task<string?> ClickVoicesAsync(Run run, CancellationToken ct)
    {
        if (await OpenVoicesAsync(run, ct).ConfigureAwait(false) is { } openProblem) return openProblem;
        if (await ClickAsync(run, new Click("dialogue box beside the open voice dropdown", OwnedWindowIds.Talk, () => FreePointAsync(dropDownOpen: true),
                () => VoicesOpenAsync(false), "dropdown closed"), ct).ConfigureAwait(false) is { } outsideProblem) return outsideProblem;
        for (var i = 0; i < 2; i++)
            if ((await OpenVoicesAsync(run, ct).ConfigureAwait(false) ?? await PickAsync(run, ct).ConfigureAwait(false)) is { } pickProblem)
                return pickProblem;
        return null;
    }

    private Task<string?> OpenVoicesAsync(Run run, CancellationToken ct) =>
        ClickAsync(run, new Click("voice dropdown", OwnedWindowIds.Talk, () => OnToolbarAsync(run, TalkControls.Voice),
            () => VoicesOpenAsync(true), "dropdown open"), ct);

    private async Task<string?> VoicesOpenAsync(bool expected)
    {
        var read = await _ui.DropDownsAsync(OwnedWindowIds.Talk).ConfigureAwait(false);
        if (read.State is not { } state) return read.Error;
        return state.Open.Contains(DropDownNames.TalkVoice) == expected ? null : $"the dropdown is {(expected ? "not" : "still")} open";
    }

    /// <summary>Picks a drawn voice that is neither the current nor the original one, so every pick changes the stored voice.</summary>
    private async Task<string?> PickAsync(Run run, CancellationToken ct)
    {
        if (_dialog.CurrentVoiceMessage?.Speaker is not { } speaker) return E2eTalkClickChecks.NotJudged("voice pick: the dialogue has no speaker");
        _restorer.KeepVoice(run.Ctx, new E2eTalkClickVoice(speaker.Name, speaker.Gender, speaker.Race, (int)speaker.Language, StoredVoice(speaker)));
        var original = run.Ctx.State.TalkClick?.Voice?.VoiceKey;
        var others = OtherVoices(speaker, speaker.voice).Where(v => !SameKey(v.VoiceKey, original)).ToList();
        var options = await PollAsync(async () => (await _ui.DialogueAsync().ConfigureAwait(false)).State?.Options ?? [],
            o => o.Count > 0, TargetWait, ct).ConfigureAwait(false);
        var (label, picked) = others.Find(v => options.Any(o => o.Name == v.Label));
        if (label == null) return E2eTalkClickChecks.NotJudged($"voice pick: none of the {Number(options.Count)} options drawn is another voice");

        return await ClickAsync(run, new Click($"voice '{label}'", OwnedWindowIds.Talk, async () =>
            {
                var read = await _ui.DialogueAsync().ConfigureAwait(false);
                return read.State?.Option(label) is { } rect ? Target.At(rect, read.State.Screen) : Target.None(read.Error ?? "the option is not drawn");
            },
            async () => SameKey(StoredVoice(speaker), picked)
                ? await VoicesOpenAsync(false).ConfigureAwait(false)
                : $"the stored voice is '{StoredVoice(speaker)}' instead of '{picked}'",
            "voice stored, dropdown closed", MayCancel: true), ct).ConfigureAwait(false);
    }

    private async Task<string?> ClickMuteAsync(Run run, CancellationToken ct)
    {
        var npc = run.NpcBaseId;
        var muted = _npcData.IsDialogueMuted(npc);
        _restorer.KeepMute(run.Ctx, new E2eTalkClickMute(npc, muted));
        return await ClickBoxAsync(!muted).ConfigureAwait(false) ?? await ClickBoxAsync(muted).ConfigureAwait(false);

        Task<string?> ClickBoxAsync(bool on) => ClickAsync(run, new Click($"Mute {OnOff(on)}", OwnedWindowIds.Talk, () => OnToolbarAsync(run, TalkControls.Mute),
            () => Task.FromResult(_npcData.IsDialogueMuted(npc) == on ? null : $"the NPC's mute is not {OnOff(on)}"),
            $"mute {OnOff(on)}", MayCancel: true), ct);
    }

    private async Task<string?> ClickDialogueBoxAsync(Run run, CancellationToken ct)
    {
        const string name = "dialogue box";
        var (problem, tries) = await PressAsync(run, new Click(name, OwnedWindowIds.Talk, () => FreePointAsync(dropDownOpen: false), null, ""), ct)
            .ConfigureAwait(false);
        problem ??= await PollAsync(async () =>
        {
            var read = await _ui.DialogueAsync().ConfigureAwait(false);
            return read.State is { } now ? E2eTalkClickChecks.Advanced(run.Baseline, now) : E2eTalkClickChecks.NotJudged($"{name}: {read.Error}");
        }, p => p == null, EffectWait, ct).ConfigureAwait(false);
        Record(run, name, problem ?? "next text shown", tries);
        return problem;
    }

    /// <summary>The voices the dropdown offers except the one with that key.</summary>
    private List<(string Label, string VoiceKey)> OtherVoices(NpcMapData speaker, string? except)
    {
        var model = DialogVoiceDropdown.Build(speaker, _npcData.GetEchokrautVoices());
        return model.Labels.Zip(model.Voices, (label, voice) => (Label: label, VoiceKey: voice.BackendVoice)).Where(v => !SameKey(v.VoiceKey, except)).ToList();
    }

    private string StoredVoice(NpcMapData speaker) =>
        _db.FindCharacter(speaker.Name, speaker.Gender, speaker.Race, (int)speaker.Language)?.VoiceKey ?? "";

    private async Task<Target> OnToolbarAsync(Run run, string control)
    {
        var read = await _ui.DialogueAsync().ConfigureAwait(false);
        if (read.State is not { } state) return Target.None($"{read.Error}");
        // After a pick or Mute the line is created anew; without its speaker the toolbar dims these two.
        if (control != TalkControls.AutoAdvance
            && (_dialog.CurrentVoiceMessage is not { Speaker: not null } message || message.NpcBaseId != run.NpcBaseId))
            return Target.None("the line's speaker is not there");
        return state.Control(control) is { } rect ? Target.At(rect, state.Screen) : Target.None($"the toolbar shows no '{control}'");
    }

    private async Task<Target> FreePointAsync(bool dropDownOpen)
    {
        var read = await _ui.DialogueAsync().ConfigureAwait(false);
        if (read.State is not { } state) return Target.None($"{read.Error}");
        if (dropDownOpen && state.Options.Count == 0) return Target.None("the place of the open option list is not known");
        return FreePoint(state) is { } point ? new Target(point, state.Screen, null) : Target.None("the dialogue box has no free point on the screen");
    }

    /// <summary>The point of the Talk addon nearest to its centre that keeps 20 px from the toolbar and the open option list.</summary>
    internal static Vector2? FreePoint(TalkDialogueState state)
    {
        if (state.Talk is not { } talk) return null;
        var taken = state.Options.Select(o => o.Rect).Concat(state.Toolbar is { } bar ? [bar] : []).ToList();
        var centre = new Vector2(talk.X + talk.Width / 2, talk.Y + talk.Height / 2);
        var free = new List<Vector2>();
        for (var x = talk.X + DialogueMargin; x <= talk.Right - DialogueMargin; x += PointStep)
            for (var y = talk.Y + DialogueMargin; y <= talk.Bottom - DialogueMargin; y += PointStep)
                if (IsOn(new Vector2(x, y), state.Screen) && taken.All(r => DistanceTo(r, new Vector2(x, y)) >= DialogueMargin))
                    free.Add(new Vector2(x, y));
        return free.Count == 0 ? null : free.MinBy(p => Vector2.Distance(p, centre));
    }

    // -- one click --

    /// <summary>Makes the click and judges it: the unchanged speaker and text, the epoch, its effect. Null = right.</summary>
    private async Task<string?> ClickAsync(Run run, Click click, CancellationToken ct)
    {
        var (problem, tries) = await PressAsync(run, click, ct).ConfigureAwait(false);
        if (problem != null)
        {
            Record(run, click.Name, problem, tries);
            return problem;
        }
        var missing = click.Effect == null
            ? null
            : await PollAsync(click.Effect, m => m == null, EffectWait, ct).ConfigureAwait(false);
        var before = run.Epoch;
        var after = await SteadyEpochAsync(ct).ConfigureAwait(false);
        // An advanced dialogue is the finding this stage is for: it goes before a missing effect.
        problem = await UnchangedAsync(run, click.Name, ct).ConfigureAwait(false)
                  ?? (click.MayCancel ? null : E2eTalkClickChecks.SameEpoch(before, after, click.Name))
                  ?? (missing == null ? null : $"{click.Name} had no effect: {missing}");
        run.Epoch = after;
        var epoch = before == after ? Number(after) : $"{Number(before)} -> {Number(after)} (allowed)";
        Record(run, click.Name, problem ?? $"{click.Shown}, text unchanged, epoch {epoch}", tries);
        return problem;
    }

    /// <summary>Presses once the target is there. Only a refusal, which comes before the press, is repeated.</summary>
    private async Task<(string? Problem, int Tries)> PressAsync(Run run, Click click, CancellationToken ct)
    {
        var refused = "";
        for (var i = 1; i <= Tries; i++)
        {
            if (i > 1) await Task.Delay(RetryPause, _time, ct).ConfigureAwait(false);
            var target = await PollAsync(click.Target, t => t.Problem == null, i == 1 ? TargetWait : TimeSpan.Zero, ct).ConfigureAwait(false);
            // What changed since the last judgement came late from the click before.
            var since = $"{run.LastClick} (seen before {click.Name})";
            if ((await UnchangedAsync(run, since, ct).ConfigureAwait(false) ?? E2eTalkClickChecks.SameEpoch(run.Epoch, Epoch(), since)) is { } late)
                return (late, i);
            refused = target.Problem;
            if (refused != null) continue;
            var result = await _mouse.ClickAsync(click.Addon, target.Point, target.Screen, ct).ConfigureAwait(false);
            if (result.Problem == null)
            {
                run.LastClick = click.Name;
                return (null, i);
            }
            refused = result.Problem;
            if (result.Outcome != E2eClickOutcome.Refused) return (NotMade(refused), i);
        }
        return (NotMade(refused), Tries);

        string NotMade(string? why) => E2eTalkClickChecks.NotJudged($"{click.Name}: {why?.Replace(E2eTalkClickChecks.NotJudgedPrefix, "", StringComparison.Ordinal)}");
    }

    private static void Record(Run run, string click, string outcome, int tries)
    {
        var line = $"{Number(run.Clicks.Count + 1)}. {click} - {outcome}{(tries > 1 ? $" ({Number(tries)} tries)" : "")}.";
        run.Clicks.Add(line);
        run.Ctx.Progress(line);
    }

    private async Task<string?> UnchangedAsync(Run run, string click, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var read = await _ui.DialogueAsync().ConfigureAwait(false);
        return read.State is { } now
            ? E2eTalkClickChecks.Unchanged(run.Baseline, now, click)
            : E2eTalkClickChecks.NotJudged($"{click}: {read.Error}");
    }

    private long Epoch() => _queue.GetEpoch(TextSource.AddonTalk);

    /// <summary>The epoch once it stayed the same for a second: a line created anew cancels the old one some frames later.</summary>
    private async Task<long> SteadyEpochAsync(CancellationToken ct)
    {
        var deadline = _time.GetUtcNow() + EpochWait;
        var (epoch, since) = (Epoch(), _time.GetUtcNow());
        while (_time.GetUtcNow() - since < Steady && _time.GetUtcNow() < deadline)
        {
            await Task.Delay(Poll, _time, ct).ConfigureAwait(false);
            if (Epoch() is var now && now != epoch) (epoch, since) = (now, _time.GetUtcNow());
        }
        return epoch;
    }

    // -- way back --

    /// <summary>Puts everything back without the stage's token, which a timeout has cancelled; an unload ends it at once.</summary>
    private async Task WayBackAsync(Run run)
    {
        var ctx = run.Ctx;
        var ct = ctx.Unloading;
        // The stage may have stopped between the two clicks: a line that ends now would advance the open dialogue.
        if (ctx.State.TouchedOptions.ContainsKey(AutoAdvanceOption) && _config.AutoAdvanceTextAfterSpeechCompleted)
        {
            _config.AutoAdvanceTextAfterSpeechCompleted = false;
            _config.Save();
        }
        await GuardedAsync(run, "window scale", async () =>
        {
            var (done, problem) = await _restorer.RestoreScaleAsync(ctx, ct).ConfigureAwait(false);
            if (done != null) run.WayBack.Add(done);
            return problem;
        }).ConfigureAwait(false);
        await GuardedAsync(run, "question", () => CloseIfOpenAsync(Question, ct)).ConfigureAwait(false);
        await GuardedAsync(run, "window", () => CloseIfOpenAsync(Config, ct)).ConfigureAwait(false);
        await GuardedAsync(run, "voice dropdown", async () =>
        {
            if ((await _ui.DialogueAsync().ConfigureAwait(false)).State is not { Visible: true }
                || await VoicesOpenAsync(true).ConfigureAwait(false) != null) return null;
            return await _ui.StepAsync(OwnedWindowIds.Talk, DropDownSteps.Close(DropDownNames.TalkVoice), ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
        await GuardedAsync(run, "voice and mute", () =>
        {
            var restored = _restorer.RestoreSpeaker(ctx);
            run.WayBack.AddRange(restored.Restored);
            return Task.FromResult(restored.Problems.Count == 0 ? null : string.Join(", ", restored.Problems));
        }).ConfigureAwait(false);
        await GuardedAsync(run, "seeded characters", () =>
        {
            var left = _seed.Remove(ctx);
            return Task.FromResult(left.Count == 0 ? null : $"still there: {string.Join(", ", left)}");
        }).ConfigureAwait(false);
        await GuardedAsync(run, "options", () =>
        {
            RestoreOptions(run, CancelOption, ToolbarOption);
            return Task.FromResult<string?>(null);
        }).ConfigureAwait(false);
        await GuardedAsync(run, "end of the dialogue", () => EndDialogueAsync(run, ct)).ConfigureAwait(false);
    }

    private static async Task GuardedAsync(Run run, string what, Func<Task<string?>> step)
    {
        if (run.Ctx.Unloading.IsCancellationRequested) return;
        try
        {
            if (await step().ConfigureAwait(false) is { } problem) run.Problem($"way back, {what}: {problem}");
        }
        catch (OperationCanceledException) when (run.Ctx.Unloading.IsCancellationRequested)
        {
            // What is not back yet is in the state: the restarted stage or cleanup puts it back.
        }
        catch (Exception ex)
        {
            run.Problem($"way back, {what}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task<string?> CloseIfOpenAsync(string window, CancellationToken ct) =>
        await _ui.StateAsync(window).ConfigureAwait(false) is { IsOpen: true } ? await _ui.CloseAsync(window, ct).ConfigureAwait(false) : null;

    private void RestoreOptions(Run run, params string[] names)
    {
        var restored = E2eOptions.Restore(run.Ctx.State, _config, names);
        if (restored.Count == 0) return;
        _config.Save();
        run.Ctx.Save();
        run.WayBack.AddRange(restored);
    }

    /// <summary>Auto-advance comes back only once the dialogue is closed: on, it could advance it by itself.</summary>
    private async Task<string?> EndDialogueAsync(Run run, CancellationToken ct)
    {
        var closed = await IsClosedAsync(ct).ConfigureAwait(false);
        if (!closed)
        {
            run.Ctx.Progress(CloseLine);
            closed = await PollAsync(() => IsClosedAsync(ct), c => c, ClosingWait, ct).ConfigureAwait(false);
        }
        if (closed)
        {
            RestoreOptions(run, AutoAdvanceOption);
            return null;
        }
        // No longer touched = cleanup leaves it off too; the run's restore brings the real config back.
        run.Ctx.State.TouchedOptions.Remove(AutoAdvanceOption);
        run.Ctx.Save();
        return $"the dialogue is still open after {Number((int)ClosingWait.TotalMinutes)} min, Auto-advance stays off";
    }

    /// <summary>Hidden in two reads a second apart: between two boxes the addon may be hidden for a moment.</summary>
    private async Task<bool> IsClosedAsync(CancellationToken ct)
    {
        if (!await IsHiddenAsync().ConfigureAwait(false)) return false;
        await Task.Delay(Steady, _time, ct).ConfigureAwait(false);
        return await IsHiddenAsync().ConfigureAwait(false);

        async Task<bool> IsHiddenAsync() => (await _ui.DialogueAsync().ConfigureAwait(false)).State is { Visible: false };
    }

    // -- helpers --

    /// <summary>The topmost place inside the clip where the window draws exactly that text: a tab's label also occurs on pages.</summary>
    private Func<Task<Target>> TextIn(string window, string text, bool undimmed = false) => async () =>
    {
        if (await _ui.StateAsync(window).ConfigureAwait(false) is not { IsOpen: true } state) return Target.None($"{window} is not open");
        var drawn = state.Texts.Where(t => t.InClip && t.Text == text).MinBy(t => t.ScreenY);
        if (drawn == null) return Target.None($"{window} shows no '{text}'");
        return undimmed && drawn.Opacity < FullOpacity ? Target.None($"'{text}' stays dimmed") : Target.At(drawn.Rect, state.Screen);
    };

    private Func<Task<string?>> ShowsIn(string window, string text) => async () =>
        await _ui.StateAsync(window).ConfigureAwait(false) is { IsOpen: true } state && state.Shows(text) ? null : $"'{text}' is not shown";

    private async Task<T> PollAsync<T>(Func<Task<T>> read, Func<T, bool> done, TimeSpan wait, CancellationToken ct)
    {
        var deadline = _time.GetUtcNow() + wait;
        while (true)
        {
            // An unload makes the game thread wait for the run: a probe sent now would wait for the game thread.
            ct.ThrowIfCancellationRequested();
            var last = await read().ConfigureAwait(false);
            if (done(last) || _time.GetUtcNow() >= deadline) return last;
            await Task.Delay(Poll, _time, ct).ConfigureAwait(false);
        }
    }

    private static bool IsOn(Vector2 point, Vector2 screen) => point.X >= 0 && point.Y >= 0 && point.X < screen.X && point.Y < screen.Y;

    private static float DistanceTo(ProbeRect rect, Vector2 point) =>
        Vector2.Distance(point, Vector2.Clamp(point, new Vector2(rect.X, rect.Y), new Vector2(rect.Right, rect.Bottom)));

    private static bool SameKey(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
    private static string OnOff(bool on) => on ? "on" : "off";
    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Factor(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string SizeOf(OwnedWindowState window) => string.Create(CultureInfo.InvariantCulture, $"{window.Size.X:0}x{window.Size.Y:0}");
}

/// <summary>What <see cref="E2eTalkClickRestorer"/> put back and what it could not.</summary>
public sealed record E2eTalkClickRestored(IReadOnlyList<string> Restored, IReadOnlyList<string> Problems);

/// <summary>
/// Keeps the originals of stage <c>talk-click</c> in <see cref="E2eState.TalkClick"/> and puts them back: from the stage's own way
/// back, a restarted stage and <c>cleanup</c>. An original leaves the state only once it is back. Sends no probe during an unload.
/// </summary>
public sealed class E2eTalkClickRestorer(E2eUiDriver ui, INpcDataService npcData, IDatabaseService db)
{
    private const string Config = OwnedWindowIds.Config;

    public void KeepWindow(E2eContext ctx, float factor, Vector2 position) =>
        Keep(ctx, o => o.Scale == null ? o with { Scale = factor, Place = new E2eTalkClickPlace(position.X, position.Y) } : o);
    public void KeepVoice(E2eContext ctx, E2eTalkClickVoice voice) => Keep(ctx, o => o.Voice == null ? o with { Voice = voice } : o);
    public void KeepMute(E2eContext ctx, E2eTalkClickMute mute) => Keep(ctx, o => o.Mute == null ? o with { Mute = mute } : o);

    public async Task<E2eTalkClickRestored> RestoreAsync(E2eContext ctx, CancellationToken ct)
    {
        var (done, problem) = await RestoreScaleAsync(ctx, ct).ConfigureAwait(false);
        var speaker = RestoreSpeaker(ctx);
        return new E2eTalkClickRestored([.. OneOf(done), .. speaker.Restored], [.. OneOf(problem), .. speaker.Problems]);

        static string[] OneOf(string? text) => text == null ? [] : [text];
    }

    /// <summary>
    /// The window's own scale factor. KamiToolKit saves the factor when a window closes, so a closed window is opened for it,
    /// and an open one must get it before it closes.
    /// </summary>
    public async Task<(string? Done, string? Problem)> RestoreScaleAsync(E2eContext ctx, CancellationToken ct)
    {
        if (ctx.State.TalkClick?.Scale is not { } factor) return (null, null);
        ctx.Unloading.ThrowIfCancellationRequested();
        var wasOpen = await ui.StateAsync(Config).ConfigureAwait(false) is { IsOpen: true };
        if (!wasOpen && await ui.OpenAsync(Config, ct).ConfigureAwait(false) is { } openError) return (null, $"window scale: {openError}");
        ctx.Unloading.ThrowIfCancellationRequested();
        var set = await ui.SetScaleAsync(Config, factor, ct).ConfigureAwait(false);
        ctx.Unloading.ThrowIfCancellationRequested();
        var moveError = ctx.State.TalkClick?.Place is { } place
            ? await ui.MoveAsync(Config, new Vector2(place.X, place.Y), ct).ConfigureAwait(false)
            : null;
        ctx.Unloading.ThrowIfCancellationRequested();
        if (!wasOpen && await ui.CloseAsync(Config, ct).ConfigureAwait(false) is { } closeError) return (null, $"window scale: {closeError}");
        if (set.Error != null) return (null, $"window scale: {set.Error}");
        if (moveError != null) return (null, $"window back to its place: {moveError}");
        Drop(ctx, o => o with { Scale = null, Place = null });
        return (string.Create(CultureInfo.InvariantCulture, $"window scale {factor:0.##}"), null);
    }

    /// <summary>The speaker's stored voice and the NPC's mute.</summary>
    public E2eTalkClickRestored RestoreSpeaker(E2eContext ctx)
    {
        var (restored, problems) = (new List<string>(), new List<string>());
        if (ctx.State.TalkClick?.Voice is { } voice)
        {
            if (VoiceProblem(voice) is { } problem) problems.Add(problem);
            else
            {
                restored.Add($"voice '{voice.VoiceKey}' of {voice.Name}");
                Drop(ctx, o => o with { Voice = null });
            }
        }
        if (ctx.State.TalkClick?.Mute is { } mute)
        {
            if (npcData.IsDialogueMuted(mute.NpcBaseId) != mute.Muted)
            {
                if (mute.Muted) npcData.MuteDialogue(mute.NpcBaseId);
                else npcData.UnmuteDialogue(mute.NpcBaseId);
            }
            var npc = mute.NpcBaseId.ToString(CultureInfo.InvariantCulture);
            if (npcData.IsDialogueMuted(mute.NpcBaseId) != mute.Muted) problems.Add($"the mute of NPC {npc} is not back");
            else
            {
                restored.Add($"mute of NPC {npc} {(mute.Muted ? "on" : "off")}");
                Drop(ctx, o => o with { Mute = null });
            }
        }
        return new E2eTalkClickRestored(restored, problems);
    }

    private string? VoiceProblem(E2eTalkClickVoice voice)
    {
        if (Stored() == voice.VoiceKey) return null;
        var npc = npcData.MappedNpcs.FirstOrDefault(n => n.Name == voice.Name && n.Gender == voice.Gender && n.Race == voice.Race
                                                         && (int)n.Language == voice.Language);
        if (npc == null) return $"{voice.Name} is not mapped any more, its voice is not back";
        npc.voice = voice.VoiceKey;
        npcData.SaveCharacter(npc);
        return Stored() == voice.VoiceKey ? null : $"the voice of {voice.Name} is '{Stored()}' instead of '{voice.VoiceKey}'";

        string Stored() => db.FindCharacter(voice.Name, voice.Gender, voice.Race, voice.Language)?.VoiceKey ?? "";
    }

    private static void Keep(E2eContext ctx, Func<E2eTalkClickOriginals, E2eTalkClickOriginals> add)
    {
        ctx.State.TalkClick = add(ctx.State.TalkClick ?? E2eTalkClickOriginals.None);
        ctx.Save();
    }

    private static void Drop(E2eContext ctx, Func<E2eTalkClickOriginals, E2eTalkClickOriginals> remove)
    {
        var left = remove(ctx.State.TalkClick ?? E2eTalkClickOriginals.None);
        ctx.State.TalkClick = left == E2eTalkClickOriginals.None ? null : left;
        ctx.Save();
    }
}
