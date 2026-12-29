using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Echotools.Logging.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>
/// The Characters tab's generate, delete and drag clicks over a real in-memory database: a batch that saves one clip per
/// <see cref="ClipTime"/> of virtual time and waits for a live line, the "Delete saved" question, a background delete.
/// The fault fields break one rule each.
/// </summary>
internal sealed class CharacterClipsRig : IDisposable
{
    public const string A = "Echokraut Selftest Batch A";
    public const string B = "Echokraut Selftest Batch B";
    public const string C = "Echokraut Selftest Batch C";
    private const string Generating = "Generating voice clips...";
    private const string Paused = "Generating voice clips... (paused for live dialogue)";

    /// <summary>Every wait of the part passes at once: a timer moves the clock by its own due time.</summary>
    private sealed class PassingTime(CharacterClipsRig rig) : FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero))
    {
        private static readonly TimeSpan AtLeast = TimeSpan.FromMilliseconds(250);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime < TimeSpan.Zero) return timer;
            Advance(dueTime > AtLeast ? dueTime : AtLeast);
            rig.Tick();
            return timer;
        }
    }

    private readonly SqliteConnection _connection;
    private readonly FakeWindows _windows;
    private readonly FakeConfigWindow _window;
    private readonly FakeWindows.Window _popup;
    private readonly Dictionary<string, float> _volumes = [];

    private readonly HashSet<int> _saved = [];
    private readonly Queue<VoiceClipEntity> _missing = new();
    private readonly Queue<VoiceClipEntity> _deleting = new();
    private IReadOnlyList<VoiceClipEntity> _asked = [];
    private VoiceClipEntity? _inWork;
    private DateTimeOffset _inWorkDone;
    private int _generated;
    private readonly List<string> _voiceless = [];
    private int _batchTotal;
    private string? _summary;
    private (int Saved, int Total)? _frozen;
    private string? _barFor;
    private string? _refusedDeleteFor;
    private TaskCompletionSource<string?>? _line;
    private DateTimeOffset _liveUntil;

    public readonly DatabaseService Db;
    public readonly TimeProvider Time;
    public readonly E2eCharacterClipsSeed Seed;
    public readonly E2eCharacterClipsSeams Seams;
    public readonly NpcDataService NpcData;
    public readonly E2eVoicelessVoices Voiceless;
    /// <summary>The live lines spoken.</summary>
    public readonly List<string> Spoken = [];
    public bool Generates;

    public TimeSpan ClipTime = TimeSpan.FromSeconds(1);
    public string? LineProblem;
    public bool PageBatchMissesOne;
    public bool ListBatchTakesEveryone;
    public bool IgnoresLiveLine;
    public bool OnlySaysItWaits;
    public bool NoSummary;
    public bool BarStandsStill;
    public bool NeverEndsByItself;
    public bool CancelDeletes;
    public bool CloseDeletes;
    public bool ConfirmDeletesOther;
    public bool ConfirmKeeps;
    public bool QuestionNamesOther;
    public bool WavsStay;
    public bool NextStays;
    public bool SummaryWithoutNames;
    /// <summary>The reopened window lists the rows of an earlier seed (their ids are gone) until its load is through.</summary>
    public bool StaleRowsAtFirst;
    private DateTimeOffset? _staleUntil;
    public bool SavesOneVoicelessClip;
    /// <summary>The list batch throws, like a window that breaks under it.</summary>
    public bool BatchThrows;
    /// <summary>What the window draws for the finished batch's summary; default the whole text in a wide node.</summary>
    public Func<string, IReadOnlyList<OwnedWindowText>> SummaryTexts = summary =>
        [new OwnedWindowText(summary, 750, 600, false, 200, 600), new OwnedWindowText("0 / 11 clips", 750, 80, false, 200, 600, DrawX: 870)];
    /// <summary>Set by the stop action.</summary>
    public bool Stopped;

    public CharacterClipsRig(FakeWindows windows, FakeConfigWindow window)
    {
        _windows = windows;
        _window = window;
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var log = new Mock<ILogService>();
        Db = new DatabaseService(log.Object,
            new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options));
        var json = new Mock<IJsonDataService>();
        json.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());
        NpcData = new NpcDataService(log.Object, Db, json.Object);
        Voiceless = new E2eVoicelessVoices(Db, NpcData);
        Time = new PassingTime(this);

        var clips = new Mock<IVoiceClipManagerService>();
        clips.Setup(m => m.IsGenerating).Returns(() => Generates);
        clips.Setup(m => m.HasLocalAudio(It.IsAny<VoiceClipEntity>())).Returns((VoiceClipEntity c) => _saved.Contains(c.Id));
        clips.Setup(m => m.SavedClips(It.IsAny<CharacterRow>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CharacterRow r, CancellationToken _) => ClipsOf(r.CharacterId).Where(c => _saved.Contains(c.Id)).ToList());
        clips.Setup(m => m.DeleteAllSaved(It.IsAny<IEnumerable<VoiceClipEntity>>(), It.IsAny<Action<int, int>?>()))
            .Callback((IEnumerable<VoiceClipEntity> gone, Action<int, int>? _) =>
            {
                if (!WavsStay) _saved.ExceptWith(gone.Select(c => c.Id));
            });
        Seed = new E2eCharacterClipsSeed(Db, NpcData, new Mock<IBackendService>().Object, clips.Object);
        Seams = new E2eCharacterClipsSeams(Seed, clips.Object, Speak, name => _volumes.TryGetValue(name, out var v) ? v : null,
            Voiceless);

        var tab = window.Characters;
        tab.NpcSource = () => ShowsStaleRows() ? [A, B, C] : Db.GetAllCharacters().Select(c => c.Name).ToList();
        tab.ClipsOf = name => ClipsOf(name).Count;
        tab.StoreVolume = (name, percent) => _volumes[name] = percent / 100f;
        var main = windows[OwnedWindowIds.Config];
        main.Actions[OwnedWindowActions.CharactersGenerateAll] = () =>
        {
            if (BatchThrows) throw new InvalidOperationException("window broke");
            return tab.PageName == null && Start(ShowsStaleRows() ? [] : ListBatchTakesEveryone ? [A, B, C] : tab.Filtered());
        };
        main.Actions[OwnedWindowActions.CharacterGenerateMissing] = () => tab.PageName is { } name && Start([name], PageBatchMissesOne ? 1 : 0);
        main.Actions[OwnedWindowActions.CharactersGenerateStop] = () =>
        {
            if (!Generates || tab.PageName != null) return false;
            Stopped = true;
            _missing.Clear();
            _inWork = null;
            End();
            return true;
        };
        main.Actions[OwnedWindowActions.CharacterDeleteSaved] = AskDelete;
        main.Actions[OwnedWindowActions.CharacterDeleteConfirm] = () => Answer(!ConfirmKeeps);
        main.Actions[OwnedWindowActions.CharacterDeleteCancel] = () => Answer(CancelDeletes);
        main.Extra.Add(() => Progress(NativeConfigWindow.CharactersProgressControl, null, "{0} / {1} clips"));
        main.Extra.Add(() => Progress(NativeConfigWindow.CharacterPageProgressControl, tab.PageName, "{0}/{1}"));
        var items = main.Items!;
        main.Items = () => _summary is { } summary && tab.PageName == null ? [.. items(), .. SummaryTexts(summary)] : items();
        var drag = main.Commands[OwnedWindowActions.CharacterDragVolumeNextPrefix];
        main.Commands[OwnedWindowActions.CharacterDragVolumeNextPrefix] = arg =>
        {
            var dragged = tab.PageName;
            if (!drag(arg)) return false;
            if (NextStays) tab.PageName = dragged;
            return true;
        };
        _popup = windows[NativeConfigWindow.CharactersConfirmId];
        _popup.OnClosed = () => Resolve(CloseDeletes);
    }

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
    }

    public FakeCharactersTab Tab => _window.Characters;
    public bool PopupOpen => _popup.Open;
    public bool WindowOpen => _windows[OwnedWindowIds.Config].Open;
    public IReadOnlyList<string> Asked => _windows[OwnedWindowIds.Config].Asked;
    public int SavedFiles => _saved.Count;

    public List<string> SeededNames() =>
        Db.GetAllCharacters().Select(c => c.Name).Where(n => n.StartsWith("Echokraut Selftest Batch", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();

    public IReadOnlyList<VoiceClipEntity> ClipsOf(string name) =>
        Db.GetAllCharacters().Where(c => c.Name == name).SelectMany(c => ClipsOf(c.Id)).ToList();

    private IReadOnlyList<VoiceClipEntity> ClipsOf(int characterId) => Db.GetVoiceClipsForCharacter(characterId, 1000);

    /// <summary>Gives every clip of the character a WAV, as a run that was unloaded after a batch leaves it.</summary>
    public void SaveAll(string name) => _saved.UnionWith(ClipsOf(name).Select(c => c.Id));

    private bool Start(IReadOnlyList<string> names, int leaveOut = 0)
    {
        if (Generates) return false;
        _frozen = Totals(names);
        foreach (var clip in names.SelectMany(ClipsOf).Where(c => !_saved.Contains(c.Id)).SkipLast(leaveOut)) _missing.Enqueue(clip);
        _generated = 0;
        _voiceless.Clear();
        _batchTotal = _missing.Count;
        _summary = null;
        Generates = true;
        Work();
        return true;
    }

    private bool LiveActive => _line != null || Time.GetUtcNow() < _liveUntil;
    private bool Waits => LiveActive && !IgnoresLiveLine && _inWork == null;

    private void Work()
    {
        while (Generates)
        {
            if (_inWork is { } clip)
            {
                if (Time.GetUtcNow() < _inWorkDone) return;
                _saved.Add(clip.Id);
                _generated++;
                _inWork = null;
            }
            if (Waits && !OnlySaysItWaits) return;
            if (!_missing.TryDequeue(out var next))
            {
                if (!NeverEndsByItself) End();
                return;
            }
            if (!HasUsableVoice(next))
            {
                if (SavesOneVoicelessClip && _voiceless.Count == 0) _saved.Add(next.Id);
                _voiceless.Add(next.Character!.Name);
                continue;
            }
            _inWork = next;
            _inWorkDone = Time.GetUtcNow() + ClipTime;
        }
    }

    /// <summary>A key the store does not know is left to the engine; without a usable one any enabled voice is assigned.</summary>
    private bool HasUsableVoice(VoiceClipEntity clip) =>
        clip.VoiceKey != "" && Db.GetVoiceByKey(clip.VoiceKey) == null || Db.GetVoices().Any(v => v.IsEnabled);

    private bool ShowsStaleRows()
    {
        if (!StaleRowsAtFirst) return false;
        _staleUntil ??= Time.GetUtcNow() + TimeSpan.FromSeconds(3);
        return Time.GetUtcNow() < _staleUntil;
    }

    private void End()
    {
        Generates = false;
        _frozen = null;
        if (NoSummary) return;
        _summary = $"{_generated} generated";
        if (_voiceless.Count > 0)
            _summary += SummaryWithoutNames
                ? $" \u00b7 {_voiceless.Count} without a voice"
                : $" \u00b7 {_voiceless.Count} without a voice ({string.Join(", ", _voiceless.Distinct().Take(2))}{(_voiceless.Distinct().Count() > 2 ? ", \u2026" : "")})";
    }

    private void Tick()
    {
        if (_line is { } line && Time.GetUtcNow() >= _liveUntil)
        {
            _line = null;
            // The batch waits on for a short while after the line.
            _liveUntil = Time.GetUtcNow() + TimeSpan.FromSeconds(2);
            line.TrySetResult(LineProblem);
        }
        Work();
        if (_deleting.TryDequeue(out var gone)) _saved.Remove(gone.Id);
    }

    private Task<string?> Speak(E2eContext ctx, string text, CancellationToken ct)
    {
        Spoken.Add(text);
        _line = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _liveUntil = Time.GetUtcNow() + TimeSpan.FromSeconds(4);
        return _line.Task;
    }

    private (int, int) Totals(IReadOnlyList<string> names)
    {
        var clips = names.SelectMany(ClipsOf).ToList();
        return (clips.Count(c => _saved.Contains(c.Id)), clips.Count);
    }

    /// <summary>Not written yet on the first read after another level or filter is shown; counts the batch while one runs.</summary>
    private OwnedWindowControl Progress(string name, string? page, string format)
    {
        var shown = page != null || name == NativeConfigWindow.CharactersProgressControl && Tab.PageName == null;
        string? text = null;
        if (shown)
        {
            var level = $"{name}|{page}|{Tab.Search}";
            if (_barFor == level)
            {
                var (saved, total) = _frozen ?? Totals(page != null ? [page] : Tab.Filtered());
                var action = !Generates ? _summary ?? "Generation progress" : (OnlySaysItWaits ? LiveActive : Waits) ? Paused : Generating;
                if (Generates && !BarStandsStill) (saved, total, format) = (_generated, _batchTotal, "{0} / {1}");
                text = $"{string.Format(CultureInfo.InvariantCulture, format, saved, total)}|{action}";
            }
            _barFor = level;
        }
        return new OwnedWindowControl(name, OwnedWindowControlKind.Button, [], text, 0, 1, text == null ? 0 : 1);
    }

    /// <summary>Refused once per page: the button is dimmed until the clip groups are loaded.</summary>
    private bool AskDelete()
    {
        if (Tab.PageName is not { } name || Generates) return false;
        if (_refusedDeleteFor != name) { _refusedDeleteFor = name; return false; }
        _refusedDeleteFor = null;
        _asked = ClipsOf(name).Where(c => _saved.Contains(c.Id)).ToList();
        if (_asked.Count == 0) return false;
        _popup.Open = true;
        _popup.Texts = [$"Delete {_asked.Count} saved clips\nof {(QuestionNamesOther ? B : name)}?", "Delete", "Cancel"];
        return true;
    }

    private bool Answer(bool deletes)
    {
        if (!_popup.Open) return false;
        if (deletes && ConfirmDeletesOther) foreach (var clip in ClipsOf(B)) _deleting.Enqueue(clip);
        Resolve(deletes);
        _popup.Open = false;
        return true;
    }

    private void Resolve(bool deletes)
    {
        if (deletes) foreach (var clip in _asked) _deleting.Enqueue(clip);
        _asked = [];
    }
}

/// <summary><see cref="E2eCharacterClipsPart"/> and <see cref="E2eCharacterClipsSeed"/> on <see cref="CharacterClipsRig"/>.</summary>
[Collection(LocOverrideCollection.Name)]
public sealed class E2eCharacterClipsPartTests : IDisposable
{
    private const string A = CharacterClipsRig.A;
    private const string B = CharacterClipsRig.B;
    private const string C = CharacterClipsRig.C;

    private readonly CharacterClipsRig _rig;
    private readonly E2eState _state = E2eStateStoreTests.State();
    private readonly E2eContext _ctx;
    private readonly E2eCharacterClipsPart _part;

    public E2eCharacterClipsPartTests()
    {
        var windows = new FakeWindows();
        var config = new Configuration
        {
            FirstTime = false,
            BackendSelection = TTSBackends.EchokrauTTS,
            EchokrauTts = { InstanceType = AlltalkInstanceType.Local, LocalInstall = true, TtsEngine = "xtts" },
        };
        _rig = new CharacterClipsRig(windows, new FakeConfigWindow(windows, config));
        _ctx = new E2eContext(_state, () => { }, _ => { });
        _part = new E2eCharacterClipsPart(
            new E2eUiDriver(windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(200)),
            _rig.Seams, _rig.Time, TimeSpan.FromMilliseconds(250));
    }

    public void Dispose() => _rig.Dispose();

    private Task<SelfTestResult> Clips() => _part.ClipsAsync(_ctx, ClientLanguage.English, "voice-a", CancellationToken.None);
    private Task<SelfTestResult> Volume() => _part.VolumeAsync(_ctx, ClientLanguage.English, "voice-a", CancellationToken.None);

    /// <summary>Fails with <paramref name="problem"/> and leaves neither the seed nor a window nor a batch behind.</summary>
    private void AssertFailedAndCleanedUp(SelfTestResult result, string problem)
    {
        Assert.Contains(problem, result.Detail);
        Assert.Equal(SelfTestOutcome.Fail, result.Outcome);
        AssertCleanedUp();
    }

    private void AssertCleanedUp()
    {
        Assert.Empty(_rig.SeededNames());
        Assert.Equal(0, _rig.SavedFiles);
        Assert.Empty(_state.CreatedIds);
        Assert.False(_rig.PopupOpen);
        Assert.False(_rig.WindowOpen);
        Assert.False(_rig.Generates);
    }

    // -- character-clips --

    [Fact]
    public async Task Clips_EverythingRight_Passes_WithTheCountsOfEveryStep()
    {
        var r = await Clips();

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("Generate all missing A 8, B 0, C 0 in ", r.Detail);
        Assert.Contains("Generate missing B 2, C 0 in ", r.Detail);
        Assert.Contains("Cancel and X keep 8, Delete leaves A 0, B 2", r.Detail);
        Assert.Contains("live line 4.0 s, ", r.Detail);
        Assert.Matches(@"bar 1 -> [2-7] of 8 *", r.Detail);
        Assert.Equal([E2eCharacterClipsSeed.LiveLine(_state.Id)], _rig.Spoken);
        AssertCleanedUp();
    }

    [Fact]
    public async Task Clips_GenerateMissingLeavesOneOut_Fails()
    {
        _rig.PageBatchMissesOne = true;

        AssertFailedAndCleanedUp(await Clips(), $"Generate missing: {B} has 1 saved clips instead of 2");
    }

    [Fact]
    public async Task Clips_GenerateAllMissingTakesCharactersOutsideTheFilter_Fails()
    {
        _rig.ListBatchTakesEveryone = true;

        var r = await Clips();

        Assert.Contains($"Generate all missing: {B} has 2 saved clips instead of 0", r.Detail);
        AssertFailedAndCleanedUp(r, $"Generate all missing: {C} has 1 saved clips instead of 0");
    }

    [Fact]
    public async Task Clips_BarStandsStillDuringTheBatch_Fails()
    {
        _rig.BarStandsStill = true;

        AssertFailedAndCleanedUp(await Clips(), "Generate all missing: the progress stands still at '0 / 8 clips|");
    }

    [Fact]
    public async Task Clips_BatchNeverSaysItWaitsForTheLiveLine_Fails()
    {
        _rig.IgnoresLiveLine = true;

        AssertFailedAndCleanedUp(await Clips(), "the batch did not wait for the live line");
    }

    [Fact]
    public async Task Clips_BatchSaysItWaitsButGoesOn_Fails()
    {
        _rig.OnlySaysItWaits = true;

        var r = await Clips();

        Assert.DoesNotContain("did not wait", r.Detail);
        AssertFailedAndCleanedUp(r, "clips were saved while the live line was pending, at most 1 may be");
    }

    [Fact]
    public async Task Clips_LiveLineDoesNotPlay_Fails()
    {
        _rig.LineProblem = "no audio";

        AssertFailedAndCleanedUp(await Clips(), "the live line did not play: no audio");
    }

    [Fact]
    public async Task Clips_CancelDeletes_Fails()
    {
        _rig.CancelDeletes = true;

        AssertFailedAndCleanedUp(await Clips(), $"Cancel left {A} with 7 saved clips instead of 8");
    }

    [Fact]
    public async Task Clips_ClosingTheQuestionDeletes_Fails()
    {
        _rig.CloseDeletes = true;

        AssertFailedAndCleanedUp(await Clips(), $"closing the question left {A} with 7 saved clips instead of 8");
    }

    [Fact]
    public async Task Clips_ConfirmDeletesAnotherCharactersClips_Fails()
    {
        _rig.ConfirmDeletesOther = true;

        AssertFailedAndCleanedUp(await Clips(), $"Delete for {A} left {B} with 0 saved clips instead of 2");
    }

    [Fact]
    public async Task Clips_ConfirmDeletesNothing_Fails()
    {
        _rig.ConfirmKeeps = true;

        AssertFailedAndCleanedUp(await Clips(), $"Delete left {A} with 8 saved clips instead of 0");
    }

    [Fact]
    public async Task Clips_QuestionNamesAnotherCharacter_Fails()
    {
        _rig.QuestionNamesOther = true;

        AssertFailedAndCleanedUp(await Clips(), $"without 'Delete 8 saved clips of {A}?'");
    }

    [Fact]
    public async Task Clips_NoSummary_FailsForBothBatches()
    {
        _rig.NoSummary = true;

        var r = await Clips();

        Assert.Contains("Generate all missing: the progress shows '8 / 8 clips|Generation progress' instead of '8 / 8 clips|8 generated'", r.Detail);
        AssertFailedAndCleanedUp(r, "Generate missing: the progress shows '2/2|Generation progress' instead of '2/2|2 generated'");
    }

    [Fact]
    public async Task Clips_BatchDoesNotEnd_FailsAndStopsIt_TheLaterChecksStillRun()
    {
        _rig.NeverEndsByItself = true;

        var r = await Clips();

        Assert.True(_rig.Stopped);
        Assert.Contains("Cancel and X keep 8", r.Detail);
        Assert.Contains("Generate missing still runs 180.", r.Detail);
        AssertFailedAndCleanedUp(r, "Generate all missing still runs 180.");
    }

    [Fact]
    public async Task Clips_BatchOverBeforeTheLine_IsSkipped_WithTheTime_AfterTheOtherChecksRan()
    {
        _rig.ClipTime = TimeSpan.Zero;

        var r = await Clips();

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Contains("live line not checkable: the batch ended 0.0 s after its start", r.Detail);
        Assert.Contains("Delete leaves A 0, B 2", r.Detail);
        Assert.Empty(_rig.Spoken);
        AssertCleanedUp();
    }

    [Fact]
    public async Task Clips_LineNotCheckable_AndCancelDeletes_FailsInsteadOfSkipping()
    {
        _rig.ClipTime = TimeSpan.Zero;
        _rig.CancelDeletes = true;

        var r = await Clips();

        Assert.Contains("live line not checkable", r.Detail);
        AssertFailedAndCleanedUp(r, $"Cancel left {A} with 7 saved clips instead of 8");
    }

    [Fact]
    public async Task Clips_AudioCannotBeRemoved_FailsAndNamesIt()
    {
        _rig.WavsStay = true;

        var r = await Clips();

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains($"seed not removed: 2 audio file(s) of {B}", r.Detail);
    }

    // -- character-volume --

    [Fact]
    public async Task Volume_DraggedValueStaysOnItsCharacter_Passes_WithOneStepAndNoWriteBeforeThePageChanged()
    {
        var r = await Volume();

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Contains("A stores 37%, B 100%, A's reopened page shows 37", r.Detail);
        Assert.Equal([$"{OwnedWindowActions.CharacterDragVolumeNextPrefix}:37"],
            _rig.Asked.Where(s => s.StartsWith(OwnedWindowActions.CharacterDragVolumeNextPrefix, StringComparison.Ordinal)));
        Assert.DoesNotContain(NativeConfigWindow.CharacterNextStep, _rig.Asked);
        // Only the two 100 % of the preparation were written when the page changed.
        Assert.Equal([2], _rig.Tab.VolumeWritesAtPageChange);
        Assert.Equal([(A, "volume", "100"), (B, "volume", "100"), (A, "volume", "37")], _rig.Tab.Writes);
        AssertCleanedUp();
    }

    [Fact]
    public async Task Volume_SecondCharacterGetsItToo_Fails()
    {
        _rig.Tab.DragStoresFor = (dragged, next) => [dragged, next];

        var r = await Volume();

        Assert.DoesNotContain($"the stored volume of {A} is", r.Detail);
        AssertFailedAndCleanedUp(r, $"the stored volume of {B} is 37% instead of 100%");
    }

    [Fact]
    public async Task Volume_FirstCharacterDoesNotGetIt_Fails()
    {
        _rig.Tab.DragStoresFor = (_, _) => [];

        AssertFailedAndCleanedUp(await Volume(), $"the stored volume of {A} is 100% instead of 37%");
    }

    [Fact]
    public async Task Volume_ReopenedPageShowsAnotherValue_Fails()
    {
        _rig.Tab.DragShows = _ => 100;

        AssertFailedAndCleanedUp(await Volume(), $"{A}'s reopened page shows volume '100' instead of '37'");
    }

    [Fact]
    public async Task Volume_NextDoesNotChangeThePage_Fails()
    {
        _rig.NextStays = true;

        AssertFailedAndCleanedUp(await Volume(), $"after drag and next: the page of {B} is not shown");
    }

    [Fact]
    public async Task Volume_ListShowsMoreThanTheThree_FailsBeforeTheDrag()
    {
        _rig.Tab.NpcSource = () => _rig.Db.GetAllCharacters().Count == 0 ? [] : [A, B, C, "Echokraut Selftest Batch D"];

        var r = await Volume();

        Assert.Empty(_rig.Tab.VolumeWritesAtPageChange);
        AssertFailedAndCleanedUp(r, "Characters search 'Echokraut Selftest Batch' lists 4 rows instead of 3");
    }

    // -- batch-voiceless --

    private const string VoicelessSummary =
        "0 generated \u00b7 11 without a voice (Echokraut Selftest Batch A, Echokraut Selftest Batch B, \u2026)";

    private Task<SelfTestResult> Voiceless(string? notCheckable = null, E2eContext? ctx = null) =>
        _part.VoicelessAsync(ctx ?? _ctx, ClientLanguage.English, _rig.Voiceless, _ => Task.FromResult(notCheckable), CancellationToken.None);

    private List<string> SeedVoices()
    {
        _state.ConfigIsE2e = true;
        return VoiceRows.Seed(_rig.Db);
    }

    /// <summary>Fails with <paramref name="problem"/>, and every voice row is as before.</summary>
    private void AssertFailedWithVoicesBack(SelfTestResult result, string problem, List<string> voices)
    {
        AssertFailedAndCleanedUp(result, problem);
        AssertVoicesBack(voices);
    }

    private void AssertVoicesBack(List<string> voices)
    {
        Assert.Equal(voices, VoiceRows.Of(_rig.Db));
        Assert.DoesNotContain(E2eVoicelessVoices.Mark, _state.Marks.Keys);
    }

    [Fact]
    public async Task Voiceless_SummaryNamesTheFirstTwo_NothingSaved_Passes_AndTheVoicesAreBack()
    {
        var voices = SeedVoices();

        var r = await Voiceless();

        Assert.Equal($"Generate all missing without a usable voice: A 0, B 0, C 0, '{VoicelessSummary}'; 3 voices enabled again.", r.Detail);
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        AssertCleanedUp();
        AssertVoicesBack(voices);
    }

    [Fact]
    public async Task Voiceless_WindowStillListsTheEarlierSeed_WaitsForItsOwnRows()
    {
        SeedVoices();
        _rig.StaleRowsAtFirst = true;

        var r = await Voiceless();

        Assert.Equal($"Generate all missing without a usable voice: A 0, B 0, C 0, '{VoicelessSummary}'; 3 voices enabled again.", r.Detail);
    }

    [Fact]
    public async Task Voiceless_SummaryWithoutTheNames_Fails()
    {
        var voices = SeedVoices();
        _rig.SummaryWithoutNames = true;

        AssertFailedWithVoicesBack(await Voiceless(),
            $"the progress shows '0 / 11 clips|0 generated \u00b7 11 without a voice' instead of '0 / 11 clips|{VoicelessSummary}'", voices);
    }

    [Fact]
    public async Task Voiceless_AClipIsSavedAnyway_Fails()
    {
        var voices = SeedVoices();
        _rig.SavesOneVoicelessClip = true;

        AssertFailedWithVoicesBack(await Voiceless(), "has 1 saved clips instead of 0", voices);
    }

    [Fact]
    public async Task Voiceless_BatchBreaks_Fails()
    {
        var voices = SeedVoices();
        _rig.BatchThrows = true;

        AssertFailedWithVoicesBack(await Voiceless(), "window broke", voices);
    }

    [Fact]
    public async Task Voiceless_WindowShortensTheSummary_FailsWithWhatItShows()
    {
        var voices = SeedVoices();
        _rig.SummaryTexts = _ => [new OwnedWindowText("0 generated \u00b7 11 without a voice (Echokraut Self...", 300, 300, false, 200, 600)];

        AssertFailedWithVoicesBack(await Voiceless(),
            "the window shows the summary shortened: '0 generated \u00b7 11 without a voice (Echokraut Self...'", voices);
    }

    [Fact]
    public async Task Voiceless_SummaryWiderThanItsNode_Fails()
    {
        var voices = SeedVoices();
        _rig.SummaryTexts = summary => [new OwnedWindowText(summary, 500, 600, false, 200, 600)];

        AssertFailedWithVoicesBack(await Voiceless(), "cut off (600 px text in 500 px)", voices);
    }

    [Theory]
    [InlineData(149, true)]
    [InlineData(151, false)]
    public async Task Voiceless_ClipCounterOnTheSameLine_MustNotRunIntoTheSummary(float counterWidth, bool passes)
    {
        var voices = SeedVoices();
        _rig.SummaryTexts = summary =>
        [
            new OwnedWindowText(summary, 750, 600, false, 200, 600),
            new OwnedWindowText("0 / 11 clips", 750, counterWidth, false, 200, 600, DrawX: 950 - counterWidth),
        ];

        var r = await Voiceless();

        if (passes) Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        else AssertFailedWithVoicesBack(r, "the clip counter runs 1 px into the summary", voices);
        AssertVoicesBack(voices);
    }

    [Fact]
    public async Task Voiceless_ClipCounterMissing_Fails()
    {
        var voices = SeedVoices();
        _rig.SummaryTexts = summary => [new OwnedWindowText(summary, 750, 600, false, 200, 600)];

        AssertFailedWithVoicesBack(await Voiceless(), "the clip counter '0 / 11 clips' is not shown beside the summary", voices);
    }

    [Fact]
    public async Task Voiceless_WindowDoesNotShowTheSummary_Fails()
    {
        var voices = SeedVoices();
        _rig.SummaryTexts = _ => [];

        AssertFailedWithVoicesBack(await Voiceless(), "the window does not show the summary", voices);
    }

    [Fact]
    public async Task Voiceless_NoEngine_IsSkipped_WithoutTouchingAVoice()
    {
        SeedVoices();
        var revision = _rig.Db.VoicesRevision;

        var r = await Voiceless("no engine");

        Assert.Equal((SelfTestOutcome.Skipped, "no engine."), (r.Outcome, r.Detail));
        Assert.Equal(revision, _rig.Db.VoicesRevision);
        Assert.Empty(_rig.Asked);
    }

    [Fact]
    public async Task Voiceless_VoicesLeftDisabledByAnUnload_AreRestoredAtTheStart_AlsoWithoutAnEngine()
    {
        var voices = SeedVoices();
        _rig.Voiceless.Mute(_ctx);
        Assert.NotEqual(voices, VoiceRows.Of(_rig.Db));

        var r = await Voiceless("no engine");

        Assert.Equal((SelfTestOutcome.Skipped, "no engine (left by an unload: 3 voices enabled again)."), (r.Outcome, r.Detail));
        AssertVoicesBack(voices);
    }

    [Fact]
    public async Task Voiceless_RestartedAfterAnUnload_RunsWhole_AndTheVoicesAreBack()
    {
        var voices = SeedVoices();
        _rig.Voiceless.Mute(_ctx);
        _rig.Seed.Seed(_ctx, ClientLanguage.English, "");

        var r = await Voiceless();

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        AssertCleanedUp();
        AssertVoicesBack(voices);
    }

    [Fact]
    public async Task Voiceless_Unloading_LeavesTheRestoreToTheNextStart()
    {
        var voices = SeedVoices();
        using var unloading = new CancellationTokenSource();
        _rig.SummaryTexts = _ => { unloading.Cancel(); return []; };

        await Voiceless(ctx: new E2eContext(_state, () => { }, _ => { }, unloading: unloading.Token));

        Assert.Contains(E2eVoicelessVoices.Mark, _state.Marks.Keys);
        Assert.NotNull(_rig.Voiceless.Restore(_ctx));
        AssertVoicesBack(voices);
    }

    [Fact]
    public async Task Voiceless_AVoiceDisappearsMeanwhile_FailsAndNamesIt()
    {
        SeedVoices();
        _rig.SummaryTexts = summary =>
        {
            _rig.Db.DeleteVoice(VoiceRows.Second);
            return [new OwnedWindowText(summary, 750, 600, false, 200, 600)];
        };

        AssertFailedAndCleanedUp(await Voiceless(), $"voices: {VoiceRows.Second} is gone");
    }

    [Fact]
    public async Task Voiceless_NotAnE2eConfig_FailsAndTouchesNothing()
    {
        SeedVoices();
        _state.ConfigIsE2e = false;
        var revision = _rig.Db.VoicesRevision;

        var r = await Voiceless();

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains("only on an E2E config", r.Detail);
        Assert.Equal(revision, _rig.Db.VoicesRevision);
        Assert.DoesNotContain(OwnedWindowActions.CharactersGenerateAll, _rig.Asked);
    }

    // -- seed --

    [Fact]
    public void Seed_WritesEightTwoAndOneClip_WithTheVoice_AndListsTheNamesForTheCleanup()
    {
        _rig.Seed.Seed(_ctx, ClientLanguage.German, "voice-a");

        Assert.Equal([A, B, C], _rig.SeededNames());
        Assert.Equal((8, 2, 1), (_rig.ClipsOf(A).Count, _rig.ClipsOf(B).Count, _rig.ClipsOf(C).Count));
        Assert.Equal(["voice-a"], _rig.ClipsOf(A).Select(c => c.VoiceKey).Distinct());
        Assert.Equal([(int)ClientLanguage.German], _rig.ClipsOf(B).Select(c => c.Language).Distinct());
        Assert.Equal(new[] { A, B, C }.Select(n => CleanupStage.CharacterPrefix + n), _state.CreatedIds.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SeedTexts_AreAllDifferent_AlsoFromTheLiveLineAndAnotherRun_WithoutDigits()
    {
        var texts = new[] { "run-1", "run-2" }.SelectMany(run => Enumerable.Range(0, 11)
            .Select(i => E2eCharacterClipsSeed.ClipText(run, i)).Append(E2eCharacterClipsSeed.LiveLine(run))).ToList();

        Assert.Equal(24, texts.Distinct().Count());
        Assert.DoesNotContain(texts, t => t.Any(char.IsDigit));
        Assert.All(texts, t => Assert.InRange(t.Split(' ').Length, 14, 18));
    }

    [Fact]
    public void Seed_AfterAnUnloadedRun_RemovesItsAudioAndRowsFirst()
    {
        _rig.Seed.Seed(_ctx, ClientLanguage.English, "voice-a");
        _rig.SaveAll(A);
        Assert.Equal(8, _rig.SavedFiles);

        _rig.Seed.Seed(_ctx, ClientLanguage.English, "voice-b");

        Assert.Equal(0, _rig.SavedFiles);
        Assert.Equal([A, B, C], _rig.SeededNames());
        Assert.Equal(["voice-b"], _rig.ClipsOf(A).Select(c => c.VoiceKey).Distinct());
        Assert.Equal(8, _rig.ClipsOf(A).Count);
    }

    [Fact]
    public void Remove_KeepsOtherCharacters_AndClearsTheIds()
    {
        _rig.Db.UpsertCharacter(new CharacterEntity { Name = "Alphinaud", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Male, Language = (int)ClientLanguage.English });
        _rig.Seed.Seed(_ctx, ClientLanguage.English, "voice-a");
        _rig.SaveAll(B);

        Assert.Empty(_rig.Seed.Remove(_ctx));

        Assert.Equal(["Alphinaud"], _rig.Db.GetAllCharacters().Select(c => c.Name));
        Assert.Equal(0, _rig.SavedFiles);
        Assert.Empty(_state.CreatedIds);
    }
}
