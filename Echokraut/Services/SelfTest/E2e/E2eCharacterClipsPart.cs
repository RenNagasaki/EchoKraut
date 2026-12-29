using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.E2eUi;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>What the ui parts <c>character-clips</c>, <c>character-volume</c> and <c>batch-voiceless</c> need from the plugin.</summary>
/// <param name="Speak">Speaks one live dialogue line and waits until it played; null = played, else why not.</param>
/// <param name="StoredVolume">The dialogue volume the database holds for the character of that name (1 = 100 %), null without one.</param>
/// <param name="Voiceless">Switches every voice off and back on for <c>batch-voiceless</c>; null = that part is skipped.</param>
public sealed record E2eCharacterClipsSeams(E2eCharacterClipsSeed Seed, IVoiceClipManagerService Clips,
    Func<E2eContext, string, CancellationToken, Task<string?>> Speak, Func<string, float?> StoredVolume,
    E2eVoicelessVoices? Voiceless = null);

/// <summary>
/// The Characters tab where it generates, deletes and stores, on <see cref="E2eCharacterClipsSeed"/>.
/// <see cref="ClipsAsync"/>: "Generate all missing" for the filtered list with a live line in between, "Generate missing"
/// of one page, "Delete saved" cancelled, closed and confirmed. <see cref="VolumeAsync"/>: a volume dragged right before
/// "next character" lands on the character it was dragged on. <see cref="VoicelessAsync"/>: the batch's summary names
/// the NPCs that found no usable voice. Clip counts come from <see cref="IVoiceClipManagerService"/>,
/// not only from the window. The seed is removed in any case.
/// </summary>
internal sealed class E2eCharacterClipsPart(E2eUiDriver ui, E2eCharacterClipsSeams seams, TimeProvider time, TimeSpan poll)
{
    private const string Config = OwnedWindowIds.Config;
    private const string Popup = NativeConfigWindow.CharactersConfirmId;
    private const string ListProgress = NativeConfigWindow.CharactersProgressControl;
    private const string PageProgress = NativeConfigWindow.CharacterPageProgressControl;
    private const string PageField = NativeConfigWindow.CharacterVolumeControl;
    private const string A = E2eCharacterClipsSeed.NameA;
    private const string B = E2eCharacterClipsSeed.NameB;
    private const string C = E2eCharacterClipsSeed.NameC;
    private const string GeneratingKey = "Generating voice clips...";
    private const string QuestionKey = "Delete {0} saved clips of {1}?";
    private const string VoicelessBatch = "Generate all missing without a usable voice";
    private const int DraggedPercent = 37;

    internal static readonly TimeSpan BatchWait = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan StopWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DeleteWait = TimeSpan.FromSeconds(30);
    /// <summary>How long the window may take to show or store something, or to accept a step that waits for loaded data.</summary>
    private static readonly TimeSpan ShowWait = TimeSpan.FromSeconds(15);
    /// <summary>How long a value must stay: longer than the volume debounce and the first deletes of a background delete.</summary>
    private static readonly TimeSpan KeepWait = TimeSpan.FromSeconds(2);

    /// <summary>Both batches, their stops and the deletes, plus the steps between them.</summary>
    internal static readonly TimeSpan ClipsBudget = 2 * BatchWait + 2 * StopWait + 2 * DeleteWait + TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan VolumeBudget = TimeSpan.FromMinutes(2);

    private sealed class Run(E2eContext ctx, ClientLanguage language)
    {
        public E2eContext Ctx { get; } = ctx;
        public ClientLanguage Language { get; } = language;
        public List<string> Problems { get; } = [];
        public List<string> Done { get; } = [];
        public string? NotCheckable { get; set; }
    }

    public Task<SelfTestResult> ClipsAsync(E2eContext ctx, ClientLanguage language, string voiceKey, CancellationToken ct) =>
        OnSeedAsync(new Run(ctx, language), voiceKey, async run =>
        {
            await GuardedAsync(run, "Generate all missing", () => ListBatchAsync(run, ct)).ConfigureAwait(false);
            await GuardedAsync(run, "Generate missing", () => PageBatchAsync(run, ct)).ConfigureAwait(false);
            await GuardedAsync(run, "Delete saved", () => DeleteSavedAsync(run, ct)).ConfigureAwait(false);
        }, ct);

    public Task<SelfTestResult> VolumeAsync(E2eContext ctx, ClientLanguage language, string voiceKey, CancellationToken ct) =>
        OnSeedAsync(new Run(ctx, language), voiceKey,
            run => GuardedAsync(run, "volume", () => DragAndNextAsync(run, ct)), ct);

    /// <param name="notCheckable">Why no batch can run now, null when one can. Asked after voices an unload left disabled are back.</param>
    public async Task<SelfTestResult> VoicelessAsync(E2eContext ctx, ClientLanguage language, E2eVoicelessVoices voices,
        Func<CancellationToken, Task<string?>> notCheckable, CancellationToken ct)
    {
        var run = new Run(ctx, language);
        await RestoreVoicesAsync(run, voices, "left by an unload: ").ConfigureAwait(false);
        if (run.Problems.Count > 0) return Result(run);
        run.NotCheckable = await notCheckable(ct).ConfigureAwait(false);
        if (run.NotCheckable != null) return Result(run);
        try
        {
            await GuardedAsync(run, "voices", () => Task.Run(() => voices.Mute(ctx), ct)).ConfigureAwait(false);
            // No voice key on the clips: a pinned one would become the character's voice.
            if (run.Problems.Count == 0)
                await OnSeedAsync(run, "", r => GuardedAsync(r, VoicelessBatch, () => VoicelessBatchAsync(r, ct)), ct).ConfigureAwait(false);
        }
        finally
        {
            if (!ctx.Unloading.IsCancellationRequested) await RestoreVoicesAsync(run, voices, "").ConfigureAwait(false);
        }
        return Result(run);
    }

    private static Task RestoreVoicesAsync(Run run, E2eVoicelessVoices voices, string when) =>
        GuardedAsync(run, "voices", async () =>
        {
            if (await Task.Run(() => voices.Restore(run.Ctx), CancellationToken.None).ConfigureAwait(false) is not { } restored) return;
            run.Done.Add($"{when}{Number(restored.Enabled)} voices enabled again");
            if (restored.Problems.Count > 0) run.Problems.Add($"voices: {string.Join(", ", restored.Problems)}");
        });

    // -- frame of the parts --

    private async Task<SelfTestResult> OnSeedAsync(Run run, string voiceKey, Func<Run, Task> checks, CancellationToken ct)
    {
        try
        {
            await GuardedAsync(run, "seed", async () =>
            {
                // A reopened window lists its old rows until it has loaded: their ids are gone and a batch on them finds no clip.
                await Task.Run(() => seams.Seed.Remove(run.Ctx), ct).ConfigureAwait(false);
                if ((await ShowTabAsync(ct).ConfigureAwait(false)
                     ?? await FilterAsync(E2eCharacterClipsSeed.NamePrefix, 0, ct).ConfigureAwait(false)) is { } error) run.Problems.Add(error);
                else await Task.Run(() => seams.Seed.Seed(run.Ctx, run.Language, voiceKey), ct).ConfigureAwait(false);
            }).ConfigureAwait(false);
            if (run.Problems.Count == 0) await checks(run).ConfigureAwait(false);
        }
        finally
        {
            // On an unload the game thread waits for the run: the next seed (or stage cleanup) removes what is left.
            if (!run.Ctx.Unloading.IsCancellationRequested) await CleanUpAsync(run, run.Ctx.Unloading).ConfigureAwait(false);
        }
        return Result(run);
    }

    private static SelfTestResult Result(Run run)
    {
        var done = string.Join("; ", run.Done);
        if (run.NotCheckable is not { } reason)
            return run.Problems.Count == 0 ? SelfTestResult.Pass($"{done}.") : SelfTestResult.Fail($"{string.Join("; ", run.Problems)} ({done}).");
        return run.Problems.Count == 0
            ? SelfTestResult.Skip(done.Length == 0 ? $"{reason}." : $"{reason} ({done}).")
            : SelfTestResult.Fail($"{string.Join("; ", run.Problems)} ({reason}; {done}).");
    }

    /// <summary>An exception of one check is a problem of that check: the later ones still run and earlier problems stay.</summary>
    private static async Task GuardedAsync(Run run, string what, Func<Task> body)
    {
        try
        {
            await body().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.Problems.Add($"{what}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task CleanUpAsync(Run run, CancellationToken ct)
    {
        try
        {
            await GuardedAsync(run, "clean up", async () =>
            {
                // The stop action presses the list's button, which a character page hides.
                if ((await ShowTabAsync(ct).ConfigureAwait(false)
                     ?? await LeavePageAsync(ct).ConfigureAwait(false)
                     ?? await StopBatchAsync(ct).ConfigureAwait(false)) is { } error) run.Problems.Add($"clean up: {error}");
                if (await ui.StateAsync(Popup).ConfigureAwait(false) is { Alive: true }
                    && await ui.CloseAsync(Popup, ct).ConfigureAwait(false) is { } popupError) run.Problems.Add($"clean up: {popupError}");
                if (await ui.CloseAsync(Config, ct).ConfigureAwait(false) is { } closeError) run.Problems.Add($"clean up: {closeError}");
            }).ConfigureAwait(false);
        }
        finally
        {
            await GuardedAsync(run, "seed removal", async () =>
            {
                IReadOnlyList<string> left = [];
                await Task.Run(() => left = seams.Seed.Remove(run.Ctx), CancellationToken.None).ConfigureAwait(false);
                if (left.Count > 0) run.Problems.Add($"seed not removed: {string.Join(", ", left)}");
            }).ConfigureAwait(false);
        }
    }

    // -- character-clips --

    /// <summary>The list filtered to A: exactly A's clips are generated, and the batch waits while a live line plays.</summary>
    private async Task ListBatchAsync(Run run, CancellationToken ct)
    {
        const string what = "Generate all missing";
        if (await FilterAsync(A, 1, ct).ConfigureAwait(false) is { } filterError) { run.Problems.Add(filterError); return; }
        var started = time.GetUtcNow();
        if (await RetriedStepAsync(OwnedWindowActions.CharactersGenerateAll, ct).ConfigureAwait(false) is { } error)
        {
            run.Problems.Add(error);
            return;
        }
        var first = await PollAsync(async () => (Saved: await SavedAsync(run, A, ct).ConfigureAwait(false), Ended: await EndedAsync(ListProgress).ConfigureAwait(false)),
            s => s.Saved > 0 || s.Ended, BatchWait, ct).ConfigureAwait(false);
        string? line = null;
        if (first.Saved > 0)
        {
            if (seams.Clips.IsGenerating)
            {
                var before = await BarPastAsync(run, what, 0, KeepWait, ct).ConfigureAwait(false);
                line = await LiveLineAsync(run, first.Saved, started + BatchWait, ct).ConfigureAwait(false);
                if (before is { } done && await BarPastAsync(run, what, done, ShowWait, ct).ConfigureAwait(false) is { } later)
                    line += $", bar {Number(done)} -> {Number(later)} of {Number(E2eCharacterClipsSeed.ClipsA)}";
            }
            else run.NotCheckable = $"live line not checkable: the batch ended {Seconds(started)} after its start, before the line was sent";
        }

        if (!await BatchEndsAsync(run, what, ListProgress, started, ct).ConfigureAwait(false)) return;
        var length = Seconds(started);
        var count = Totals(E2eCharacterClipsSeed.ClipsA, E2eCharacterClipsSeed.ClipsA);
        await ExpectProgressAsync(run, what, ListProgress, count, GeneratedSummary(E2eCharacterClipsSeed.ClipsA), ct).ConfigureAwait(false);
        var saved = await ExpectSavedAsync(run, what, ct, (A, E2eCharacterClipsSeed.ClipsA), (B, 0), (C, 0)).ConfigureAwait(false);
        run.Done.Add($"{what} {saved} in {length}{(line == null ? "" : ", " + line)}");
    }

    /// <summary>
    /// Waits until the list's bar counts more than <paramref name="past"/> clips of the running batch; null when it does not
    /// (a problem) or the batch ended first (nothing left to see).
    /// </summary>
    private async Task<int?> BarPastAsync(Run run, string what, int past, TimeSpan wait, CancellationToken ct)
    {
        var (shown, ended) = await PollAsync(
            async () => (Shown: await SelectedAsync(ListProgress).ConfigureAwait(false), Ended: !seams.Clips.IsGenerating),
            s => s.Ended || BatchDone(s.Shown) > past, wait, ct).ConfigureAwait(false);
        if (BatchDone(shown) is { } done && done > past) return done;
        if (!ended) run.Problems.Add($"{what}: the progress stands still at '{shown}' while the batch goes on");
        return null;
    }

    /// <summary>The finished clips of a bar that shows the seeded batch of A ("3 / 8|..."); null for any other text.</summary>
    private static int? BatchDone(string? progress)
    {
        var end = $" / {Number(E2eCharacterClipsSeed.ClipsA)}|";
        var at = progress?.IndexOf(end, StringComparison.Ordinal) ?? -1;
        return at > 0 && int.TryParse(progress![..at], NumberStyles.None, CultureInfo.InvariantCulture, out var done) ? done : null;
    }

    /// <summary>
    /// One live line while the batch runs: until it played, the progress must say at least once that the batch waits, and
    /// at most the clip already in work may be saved.
    /// </summary>
    private async Task<string> LiveLineAsync(Run run, int before, DateTimeOffset deadline, CancellationToken ct)
    {
        var sent = time.GetUtcNow();
        using var lineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var line = seams.Speak(run.Ctx, E2eCharacterClipsSeed.LiveLine(run.Ctx.State.Id), lineCts.Token);
        var waited = false;
        while (!line.IsCompleted && time.GetUtcNow() < deadline)
        {
            waited |= ActionOf(await SelectedAsync(ListProgress).ConfigureAwait(false)) == VoiceClipGenerationText.WaitingForLiveText;
            await Task.Delay(poll, time, ct).ConfigureAwait(false);
        }
        var gained = await SavedAsync(run, A, ct).ConfigureAwait(false) - before;
        string? whyNot;
        try
        {
            if (!line.IsCompleted) await lineCts.CancelAsync().ConfigureAwait(false);
            whyNot = await line.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            whyNot = "not played before the batch's deadline";
        }
        var length = Seconds(sent);
        if (whyNot != null) run.Problems.Add($"the live line did not play: {whyNot}");
        else
        {
            if (!waited) run.Problems.Add($"the batch did not wait for the live line ('{VoiceClipGenerationText.WaitingForLiveText}' never shown in {length})");
            if (gained > 1) run.Problems.Add($"{Number(gained)} clips were saved while the live line was pending, at most 1 may be");
        }
        return $"live line {length}, {Number(gained)} clip(s) saved meanwhile";
    }

    /// <summary>B's page: only B's clips are generated.</summary>
    private async Task PageBatchAsync(Run run, CancellationToken ct)
    {
        const string what = "Generate missing";
        if (await OpenPageAsync(B, ct).ConfigureAwait(false) is { } openError) { run.Problems.Add($"{what}: {openError}"); return; }
        var started = time.GetUtcNow();
        if (await RetriedStepAsync(OwnedWindowActions.CharacterGenerateMissing, ct).ConfigureAwait(false) is { } error)
        {
            run.Problems.Add(error);
            return;
        }
        if (!await BatchEndsAsync(run, what, PageProgress, started, ct).ConfigureAwait(false)) return;
        var length = Seconds(started);
        var count = string.Create(CultureInfo.InvariantCulture, $"{E2eCharacterClipsSeed.ClipsB}/{E2eCharacterClipsSeed.ClipsB}");
        await ExpectProgressAsync(run, what, PageProgress, count, GeneratedSummary(E2eCharacterClipsSeed.ClipsB), ct).ConfigureAwait(false);
        var saved = await ExpectSavedAsync(run, what, ct, (B, E2eCharacterClipsSeed.ClipsB), (C, 0)).ConfigureAwait(false);
        run.Done.Add($"{what} {saved} in {length}");
    }

    /// <summary>A's page: Cancel and the window's X keep every clip, Delete removes A's clips and no other's.</summary>
    private async Task DeleteSavedAsync(Run run, CancellationToken ct)
    {
        const string what = "Delete saved";
        var count = await SavedAsync(run, A, ct).ConfigureAwait(false);
        var other = await SavedAsync(run, B, ct).ConfigureAwait(false);
        if (count == 0) { run.Problems.Add($"{what} not checked: {A} has no saved clip"); return; }
        (string Name, Func<Task<string?>> Answer)[] keeping =
        [
            ("Cancel", () => ui.StepAsync(Config, OwnedWindowActions.CharacterDeleteCancel, ct)),
            ("closing the question", async () =>
                (await ui.SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.CloseCallback, Popup)).ConfigureAwait(false)).Error),
        ];
        foreach (var (name, answer) in keeping)
        {
            if (!await AnswerQuestionAsync(run, count, name, answer, ct).ConfigureAwait(false)) return;
            var kept = await PollAsync(() => SavedAsync(run, A, ct), s => s != count, KeepWait, ct).ConfigureAwait(false);
            if (kept == count) continue;
            run.Problems.Add($"{name} left {A} with {Number(kept)} saved clips instead of {Number(count)}");
            return;
        }

        if (!await AnswerQuestionAsync(run, count, "Delete", () => ui.StepAsync(Config, OwnedWindowActions.CharacterDeleteConfirm, ct), ct).ConfigureAwait(false)) return;
        var after = await PollAsync(() => SavedAsync(run, A, ct), s => s == 0, DeleteWait, ct).ConfigureAwait(false);
        if (after != 0) run.Problems.Add($"Delete left {A} with {Number(after)} saved clips instead of 0");
        var otherAfter = await PollAsync(() => SavedAsync(run, B, ct), s => s != other, KeepWait, ct).ConfigureAwait(false);
        if (otherAfter != other) run.Problems.Add($"Delete for {A} left {B} with {Number(otherAfter)} saved clips instead of {Number(other)}");
        run.Done.Add($"{what}: Cancel and X keep {Number(count)}, Delete leaves A {Number(after)}, B {Number(otherAfter)}");
    }

    /// <summary>Opens A's question, checks its count and name, answers it and waits until it is closed. False = not answered.</summary>
    private async Task<bool> AnswerQuestionAsync(Run run, int count, string name, Func<Task<string?>> answer, CancellationToken ct)
    {
        if ((await OpenPageAsync(A, ct).ConfigureAwait(false)
             ?? await RetriedStepAsync(OwnedWindowActions.CharacterDeleteSaved, ct).ConfigureAwait(false)) is { } error)
        {
            run.Problems.Add($"before {name}: {error}");
            return false;
        }
        var question = string.Format(CultureInfo.InvariantCulture, Loc.S(QuestionKey), count, A);
        var popup = await PollAsync(() => ui.StateAsync(Popup), s => s is { IsOpen: true } && Asks(s, question), ShowWait, ct).ConfigureAwait(false);
        if (popup is not { IsOpen: true }) { run.Problems.Add($"before {name}: 'Delete saved' did not open its question"); return false; }
        if (!Asks(popup, question))
            run.Problems.Add($"before {name}: the question shows '{string.Join("', '", popup.Texts.Select(t => t.Text))}' without '{question}'");
        if (await answer().ConfigureAwait(false) is { } answerError) { run.Problems.Add($"{name}: {answerError}"); return false; }
        if (await PollAsync(() => ui.StateAsync(Popup), s => s is not { Alive: true }, ShowWait, ct).ConfigureAwait(false) is not { Alive: true }) return true;
        run.Problems.Add($"{name} did not close the question");
        return false;
    }

    // The popup wraps the question: where a line breaks says nothing about the text.
    private static bool Asks(OwnedWindowState popup, string question) => popup.Texts.Any(t => Unspaced(t.Text) == Unspaced(question));

    private static string Unspaced(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    // -- character-volume --

    /// <summary>A and B at 100 %, A's slider dragged and "next" clicked in one step: A stores the value, B keeps its own.</summary>
    private async Task DragAndNextAsync(Run run, CancellationToken ct)
    {
        foreach (var name in new[] { A, B })
        {
            if ((await OpenPageAsync(name, ct).ConfigureAwait(false)
                 ?? await RetriedStepAsync(OwnedWindowActions.CharacterSetVolume(100), ct).ConfigureAwait(false)
                 ?? await StoredVolumeProblemAsync(name, 100, ct).ConfigureAwait(false)) is not { } error) continue;
            run.Problems.Add($"before the drag: {error}");
            return;
        }
        if ((await LeavePageAsync(ct).ConfigureAwait(false)
             ?? await FilterAsync(E2eCharacterClipsSeed.NamePrefix, E2eCharacterClipsSeed.Characters.Count, ct).ConfigureAwait(false)
             ?? await RetriedStepAsync(NativeConfigWindow.CharacterPageStep, ct).ConfigureAwait(false)
             ?? await PageProblemAsync(A, ct).ConfigureAwait(false)
             ?? await ui.StepAsync(Config, OwnedWindowActions.CharacterDragVolumeNext(DraggedPercent), ct).ConfigureAwait(false)) is { } dragError)
        {
            run.Problems.Add($"before the drag: {dragError}");
            return;
        }

        if (await PageProblemAsync(B, ct).ConfigureAwait(false) is { } nextError) run.Problems.Add($"after drag and next: {nextError}");
        if (await StoredVolumeProblemAsync(A, DraggedPercent, ct).ConfigureAwait(false) is { } draggedError) run.Problems.Add($"after drag and next: {draggedError}");
        var other = await PollAsync(() => Task.FromResult(StoredPercent(B)), p => p != 100, KeepWait, ct).ConfigureAwait(false);
        if (other != 100) run.Problems.Add($"after drag and next: {VolumeProblem(B, other, 100)}");

        if (await OpenPageAsync(A, ct).ConfigureAwait(false) is { } reopenError) { run.Problems.Add($"reopening: {reopenError}"); return; }
        var expected = Number(DraggedPercent);
        var shown = await PollAsync(() => SelectedAsync(PageField), v => v == expected, ShowWait, ct).ConfigureAwait(false);
        if (shown != expected) run.Problems.Add($"{A}'s reopened page shows volume '{shown}' instead of '{expected}'");
        run.Done.Add($"dragged to {expected} and next in one step: A stores {PercentText(StoredPercent(A))}, B {PercentText(other)}, A's reopened page shows {shown}");
    }

    private int? StoredPercent(string name) => seams.StoredVolume(name) is { } volume ? CharacterPageView.VolumePercent(volume) : null;

    private async Task<string?> StoredVolumeProblemAsync(string name, int percent, CancellationToken ct)
    {
        var stored = await PollAsync(() => Task.FromResult(StoredPercent(name)), p => p == percent, ShowWait, ct).ConfigureAwait(false);
        return stored == percent ? null : VolumeProblem(name, stored, percent);
    }

    private static string VolumeProblem(string name, int? stored, int expected) =>
        $"the stored volume of {name} is {PercentText(stored)} instead of {PercentText(expected)}";

    private static string PercentText(int? percent) => percent is { } value ? CharacterPageView.VolumeText(value) : "not stored";

    // -- batch-voiceless --

    /// <summary>The list filtered to the three NPCs: no clip is generated, and the summary names the speakers, wholly visible.</summary>
    private async Task VoicelessBatchAsync(Run run, CancellationToken ct)
    {
        var characters = E2eCharacterClipsSeed.Characters;
        var clips = characters.Sum(c => c.Clips);
        if (await FilterAsync(E2eCharacterClipsSeed.NamePrefix, characters.Count, ct).ConfigureAwait(false) is { } filterError) { run.Problems.Add(filterError); return; }
        var started = time.GetUtcNow();
        if (await RetriedStepAsync(OwnedWindowActions.CharactersGenerateAll, ct).ConfigureAwait(false) is { } error) { run.Problems.Add(error); return; }
        if (!await BatchEndsAsync(run, VoicelessBatch, ListProgress, started, ct).ConfigureAwait(false)) return;

        var summary = Summary(VoiceClipGenerationResult.NoVoice, characters.SelectMany(c => Enumerable.Repeat(c.Name, c.Clips)));
        var problems = run.Problems.Count;
        await ExpectProgressAsync(run, VoicelessBatch, ListProgress, Totals(0, clips), summary, ct).ConfigureAwait(false);
        // Another summary than expected is one finding, not two.
        if (run.Problems.Count == problems && await SummaryProblemAsync(summary, Totals(0, clips), ct).ConfigureAwait(false) is { } hidden)
            run.Problems.Add($"{VoicelessBatch}: {hidden}");
        var saved = await ExpectSavedAsync(run, VoicelessBatch, ct, characters.Select(c => (c.Name, 0)).ToArray()).ConfigureAwait(false);
        run.Done.Add($"{VoicelessBatch}: {saved}, '{summary}'");
    }

    /// <summary>Why the window does not show the whole summary beside its clip counter; null when it does.</summary>
    private async Task<string?> SummaryProblemAsync(string summary, string counter, CancellationToken ct)
    {
        var state = await PollAsync(() => ui.StateAsync(Config), s => s?.Texts.Any(t => t.Text == summary) == true, ShowWait, ct).ConfigureAwait(false);
        var texts = state?.Texts ?? [];
        if (texts.FirstOrDefault(t => t.Text == summary) is not { } shown)
            return texts.FirstOrDefault(t => IsShortened(t.Text, summary)) is { } cut
                ? $"the window shows the summary shortened: '{cut.Text}'"
                : "the window does not show the summary";
        if (E2eUiChecks.CutProblem([shown]) is { } problem) return problem;
        var beside = texts.FirstOrDefault(t => t.Text == counter && Math.Abs(t.ScreenY - shown.ScreenY) <= ProbeGeometry.Slack);
        if (beside == null) return $"the clip counter '{counter}' is not shown beside the summary";
        return shown.DrawnRect.Right > beside.DrawnRect.X
            ? string.Create(CultureInfo.InvariantCulture, $"the clip counter runs {shown.DrawnRect.Right - beside.DrawnRect.X:0} px into the summary")
            : null;
    }

    private static bool IsShortened(string text, string whole)
    {
        var stem = text.TrimEnd('.', '\u2026').TrimEnd();
        return stem.Length > 0 && stem.Length < text.Length && whole.StartsWith(stem, StringComparison.Ordinal);
    }

    // -- batch --

    private static bool IsRunning(string? action) => action == Loc.S(GeneratingKey) || action == VoiceClipGenerationText.WaitingForLiveText;

    /// <summary>The batch is over: the bar has an action text and it is not one of a running batch. An unwritten bar says nothing.</summary>
    private async Task<bool> EndedAsync(string control)
    {
        var action = ActionOf(await SelectedAsync(control).ConfigureAwait(false));
        return action != null && !IsRunning(action) && !seams.Clips.IsGenerating;
    }

    private async Task<bool> BatchEndsAsync(Run run, string what, string control, DateTimeOffset started, CancellationToken ct)
    {
        var left = started + BatchWait - time.GetUtcNow();
        if (await PollAsync(() => EndedAsync(control), ended => ended, left, ct).ConfigureAwait(false)) return true;
        run.Problems.Add($"{what} still runs {Seconds(started)} after its start");
        if ((await LeavePageAsync(ct).ConfigureAwait(false) ?? await StopBatchAsync(ct).ConfigureAwait(false)) is { } error) run.Problems.Add(error);
        return false;
    }

    /// <summary>Stops a running batch with the list's button and waits for its end; null also when none runs.</summary>
    private async Task<string?> StopBatchAsync(CancellationToken ct)
    {
        await PollAsync(() => SelectedAsync(ListProgress), p => p != null, ShowWait, ct).ConfigureAwait(false);
        var stopped = false;
        var running = await PollAsync(async () =>
        {
            var runs = seams.Clips.IsGenerating || IsRunning(ActionOf(await SelectedAsync(ListProgress).ConfigureAwait(false)));
            if (runs && !stopped)
                stopped = await ui.StepAsync(Config, OwnedWindowActions.CharactersGenerateStop, ct).ConfigureAwait(false) == null;
            return runs;
        }, runs => !runs, StopWait, ct).ConfigureAwait(false);
        return running ? $"the batch does not end ({OwnedWindowActions.CharactersGenerateStop} {(stopped ? "accepted" : "refused")})" : null;
    }

    private static string Totals(int saved, int total) =>
        string.Format(CultureInfo.InvariantCulture, Loc.S(CharacterListView.TotalsFormat), saved, total);

    private static string GeneratedSummary(int clips) =>
        Summary(VoiceClipGenerationResult.Generated, Enumerable.Repeat("", clips));

    private static string Summary(VoiceClipGenerationResult result, IEnumerable<string> speakers)
    {
        var summary = new BulkGenerationSummary();
        foreach (var speaker in speakers) summary.Record(result, speaker);
        return VoiceClipGenerationText.Summary(summary);
    }

    private async Task ExpectProgressAsync(Run run, string what, string control, string count, string summary, CancellationToken ct)
    {
        var expected = $"{count}|{summary}";
        var shown = await PollAsync(() => SelectedAsync(control), p => p == expected, ShowWait, ct).ConfigureAwait(false);
        if (shown != expected) run.Problems.Add($"{what}: the progress shows '{shown}' instead of '{expected}'");
    }

    /// <summary>Compares the saved clips per character; returns them as "A 8, B 0".</summary>
    private async Task<string> ExpectSavedAsync(Run run, string what, CancellationToken ct, params (string Name, int Expected)[] characters)
    {
        var seen = new List<string>();
        foreach (var (name, expected) in characters)
        {
            var saved = await SavedAsync(run, name, ct).ConfigureAwait(false);
            if (saved != expected) run.Problems.Add($"{what}: {name} has {Number(saved)} saved clips instead of {Number(expected)}");
            seen.Add($"{name[^1]} {Number(saved)}");
        }
        return string.Join(", ", seen);
    }

    private async Task<int> SavedAsync(Run run, string name, CancellationToken ct) =>
        (await seams.Clips.SavedClips(seams.Seed.RowOf(name, run.Language), ct).ConfigureAwait(false)).Count;

    // -- window --

    private async Task<string?> ShowTabAsync(CancellationToken ct) =>
        await ui.OpenAsync(Config, ct).ConfigureAwait(false)
        ?? await RetriedStepAsync(NativeConfigWindow.CharactersTabStep, ct).ConfigureAwait(false);

    private async Task<string?> FilterAsync(string search, int rows, CancellationToken ct)
    {
        if (await RetriedStepAsync(E2eSweepSteps.TypeStep(NativeConfigWindow.CharactersSearchControl, search), ct).ConfigureAwait(false) is { } error) return error;
        var list = await PollAsync(() => ControlAsync(NativeConfigWindow.CharactersListName), c => c?.Max == rows, ShowWait, ct).ConfigureAwait(false);
        return list?.Max == rows ? null : $"Characters search '{search}' lists {(list == null ? "no" : Number(list.Max))} rows instead of {Number(rows)}";
    }

    /// <summary>Back to the list first (a page that stays open would keep its character), then the page of that name.</summary>
    private async Task<string?> OpenPageAsync(string name, CancellationToken ct) =>
        await LeavePageAsync(ct).ConfigureAwait(false)
        ?? await RetriedStepAsync(OwnedWindowActions.EditCharacter(name), ct).ConfigureAwait(false)
        ?? await PageProblemAsync(name, ct).ConfigureAwait(false);

    private async Task<string?> PageProblemAsync(string name, CancellationToken ct) =>
        UiStage.ShowsPageOf(await PollAsync(() => ui.StateAsync(Config), s => UiStage.ShowsPageOf(s, name), ShowWait, ct).ConfigureAwait(false), name)
            ? null
            : $"the page of {name} is not shown";

    private async Task<string?> LeavePageAsync(CancellationToken ct)
    {
        // A page field has a value only while a page is shown.
        if (await SelectedAsync(PageField).ConfigureAwait(false) == null) return null;
        if (await RetriedStepAsync(NativeConfigWindow.CharacterBackStep, ct).ConfigureAwait(false) is { } error) return error;
        return await PollAsync(() => SelectedAsync(PageField), v => v == null, ShowWait, ct).ConfigureAwait(false) == null
            ? null
            : "Back does not leave the character page";
    }

    /// <summary>Runs the step again while the window refuses it (rows and clip groups load off the frame thread).</summary>
    private async Task<string?> RetriedStepAsync(string step, CancellationToken ct) =>
        await PollAsync(() => ui.StepAsync(Config, step, ct), error => error == null, ShowWait, ct).ConfigureAwait(false) is { } refused
            ? $"{step}: {refused}"
            : null;

    private async Task<OwnedWindowControl?> ControlAsync(string name) =>
        (await ui.ControlsAsync(Config).ConfigureAwait(false)).FirstOrDefault(c => c.Name == name);

    private async Task<string?> SelectedAsync(string control) => (await ControlAsync(control).ConfigureAwait(false))?.Selected;

    /// <summary>The action text of a progress control's <c>&lt;count text&gt;|&lt;action text&gt;</c>.</summary>
    private static string? ActionOf(string? progress) => progress?[(progress.IndexOf('|') + 1)..];

    private async Task<T> PollAsync<T>(Func<Task<T>> read, Func<T, bool> done, TimeSpan wait, CancellationToken ct)
    {
        var deadline = time.GetUtcNow() + wait;
        while (true)
        {
            var last = await read().ConfigureAwait(false);
            if (done(last) || time.GetUtcNow() >= deadline) return last;
            await Task.Delay(poll, time, ct).ConfigureAwait(false);
        }
    }

    private string Seconds(DateTimeOffset since) => (time.GetUtcNow() - since).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
