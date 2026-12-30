using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Services;
using Echokraut.Services.Queue;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// <see cref="VoiceMessageProcessor"/> from the speaker to the queued message, against a real
/// in-memory database, <see cref="NpcDataService"/> and <see cref="BackendService"/> (engine None,
/// so no HTTP). Game-side services are mocked; the speaker can be armed to throw like Dalamud does
/// when a game object is read off the framework thread.
/// </summary>
public sealed class VoiceMessageProcessorTests : IDisposable
{
    private const string AdultVoice = "Female_Elezen_Grown.wav";
    private const string ChildVoice = "Female_Elezen-Child_Small.wav";

    private readonly SqliteConnection _connection;
    private readonly EchokrautDbContext _context;
    private readonly DatabaseService _realDb;
    private readonly CallCounter<IDatabaseService> _dbCalls;
    private readonly Mock<ILogService> _log = new();
    private readonly Mock<ITextProcessingService> _text = new();
    private readonly Mock<ICharacterDataService> _characterData = new();
    private readonly Mock<IGameObjectService> _gameObjects = new();
    private readonly Mock<IVoiceMessageQueue> _queue = new();
    private readonly Mock<ILuminaService> _lumina = new();
    private readonly Configuration _config = new();
    private readonly BackendService _backend;
    private readonly VoiceMessageProcessor _sut;
    private readonly ConcurrentQueue<VoiceMessage> _queued = new();
    private readonly Mock<IVolumeService> _volume = new();
    private readonly Mock<IDialogContinuationService> _continuation = new();
    private readonly Mock<ILineSubmissionService> _lineSubmission = new();
    private readonly DialogStateService _dialogState = new();
    private readonly ConcurrentDictionary<TextSource, long> _epochs = new();
    private readonly Func<TaskScheduler?, VoiceMessageProcessor> _newProcessor;
    private bool _offThread;

    public VoiceMessageProcessorTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _context = new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options);
        _realDb = new DatabaseService(_log.Object, _context);
        var db = CallCounter<IDatabaseService>.Wrap(_realDb, out _dbCalls);

        _config.BackendSelection = TTSBackends.EchokrauTTS;
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        _config.LoadFromLocalFirst = false;

        _text.Setup(t => t.StripAngleBracketedText(It.IsAny<string>())).Returns<string>(s => s);
        _text.Setup(t => t.ReplaceSsmlTokens(It.IsAny<string>())).Returns<string>(s => s);
        _text.Setup(t => t.NormalizePunctuation(It.IsAny<string?>())).Returns<string?>(s => s ?? "");
        _text.Setup(t => t.RemoveStutters(It.IsAny<string>())).Returns<string>(s => s);
        _text.Setup(t => t.ReplaceDate(It.IsAny<string>(), It.IsAny<ClientLanguage>())).Returns<string, ClientLanguage>((s, _) => s);
        _text.Setup(t => t.ReplaceTime(It.IsAny<string>(), It.IsAny<ClientLanguage>())).Returns<string, ClientLanguage>((s, _) => s);
        _text.Setup(t => t.ReplaceRomanNumbers(It.IsAny<string>())).Returns<string>(s => s);
        _text.Setup(t => t.ReplaceCurrency(It.IsAny<string>())).Returns<string>(s => s);
        _text.Setup(t => t.ReplaceIntWithVerbal(It.IsAny<string>(), It.IsAny<ClientLanguage>())).Returns<string, ClientLanguage>((s, _) => s);
        _text.Setup(t => t.ReplacePhonetics(It.IsAny<string>(), It.IsAny<List<PhoneticCorrection>>())).Returns<string, List<PhoneticCorrection>>((s, _) => s);
        _text.Setup(t => t.AnalyzeAndImproveText(It.IsAny<string>())).Returns<string>(s => s);
        _text.Setup(t => t.ReplaceEmoticons(It.IsAny<string>())).Returns<string>(s => s);
        _text.Setup(t => t.IsSpeakable(It.IsAny<string>())).Returns(true);
        _text.Setup(t => t.CleanUpName(It.IsAny<string>())).Returns<string>(s => s);

        var clientState = new Mock<IClientState>();
        clientState.Setup(c => c.ClientLanguage).Returns(ClientLanguage.English);

        _volume.Setup(v => v.GetVoiceVolume(It.IsAny<EKEventId>())).Returns(1f);

        var jsonData = new Mock<IJsonDataService>();
        jsonData.Setup(j => j.GetNpcName(It.IsAny<string>())).Returns<string>(s => s);
        jsonData.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());

        _gameObjects.Setup(g => g.LocalPlayer).Returns(() => OffThreadGuard<IGameObject?>(null));
        _gameObjects.Setup(g => g.GetSpawnedNpcBaseIds()).Returns(() => OffThreadGuard(new HashSet<uint>()));

        var audioFiles = new Mock<IAudioFileService>();
        audioFiles.Setup(a => a.RemovePlayerNameInText(It.IsAny<string>())).Returns<string>(s => s);
        audioFiles.Setup(a => a.VoiceMessageToFileName(It.IsAny<string>())).Returns<string>(s => s);

        _continuation.Setup(c => c.Apply(It.IsAny<string>(), It.IsAny<TextSource>(), It.IsAny<ClientLanguage>()))
            .Returns<string, TextSource, ClientLanguage>((s, _, _) => new ContinuationResult(s, null, false));

        _queue.Setup(q => q.Enqueue(It.IsAny<VoiceMessage>(), It.IsAny<bool>()))
            .Callback<VoiceMessage, bool>((m, _) => _queued.Enqueue(m));
        _queue.Setup(q => q.GetEpoch(It.IsAny<TextSource>())).Returns<TextSource>(src => _epochs.GetValueOrDefault(src));

        _characterData.Setup(c => c.GetBodyType(It.IsAny<EKEventId>(), It.IsAny<uint>())).Returns(BodyType.Adult);

        var npcData = new NpcDataService(_log.Object, db, jsonData.Object);
        _backend = new BackendService(
            _queue.Object,
            _log.Object,
            _config,
            new Mock<IAlltalkInstanceService>().Object,
            new Mock<IEchokrauTtsInstanceService>().Object,
            npcData,
            audioFiles.Object,
            db,
            new Mock<IAudioPlaybackService>().Object,
            new Mock<IGameVoiceReferenceService>().Object, TestHost.Windows, createBackend: BackendServiceTests.Offline);

        _newProcessor = scheduler => new VoiceMessageProcessor(
            _log.Object,
            _text.Object,
            _characterData.Object,
            _lumina.Object,
            _volume.Object,
            _backend,
            clientState.Object,
            _config,
            new Mock<ILanguageDetectionService>().Object,
            jsonData.Object,
            npcData,
            _gameObjects.Object,
            db,
            new Mock<ILodestoneService>().Object,
            audioFiles.Object,
            _queue.Object,
            _dialogState,
            _lineSubmission.Object,
            _continuation.Object,
            scheduler);
        _sut = _newProcessor(null);

        _realDb.UpsertVoice(Voice(AdultVoice, child: false));
        _realDb.UpsertVoice(Voice(ChildVoice, child: true));
    }

    public void Dispose()
    {
        _backend.Dispose();
        _realDb.Dispose();
        _connection.Dispose();
    }

    private static VoiceEntity Voice(string key, bool child) => new()
    {
        BackendVoice = key,
        VoiceName = key,
        IsEnabled = true,
        UseAsRandom = true,
        IsAdultVoice = !child,
        IsChildVoice = child,
        Volume = 1f,
        AllowedGenders = [new VoiceAllowedGenderEntity { Gender = (int)Genders.Female }],
        AllowedRaces = [new VoiceAllowedRaceEntity { Race = (int)NpcRaces.Elezen }],
    };

    private T OffThreadGuard<T>(T value)
        => _offThread ? throw new InvalidOperationException("Not on main thread!") : value;

    private void GameReportsFemaleElezen()
    {
        var raceStr = "Elezen";
        var modelId = 7;
        _characterData.Setup(c => c.GetSpeakerRace(It.IsAny<EKEventId>(), It.IsAny<IGameObject?>(), out raceStr, out modelId))
            .Returns(NpcRaces.Elezen);
        byte modelBody = 0;
        _characterData.Setup(c => c.GetCharacterGender(It.IsAny<EKEventId>(), It.IsAny<IGameObject?>(), NpcRaces.Elezen, out modelBody))
            .Returns(Genders.Female);
    }

    private IEnumerable<string> LoggedErrors()
        => _log.Invocations.Where(i => i.Method.Name == nameof(ILogService.Error)).Select(i => (string)i.Arguments[1]);

    private static EKEventId Bubble() => new(1, TextSource.AddonBubble);

    /// <summary>Captures on the "framework thread", then arms the object and the object table, then processes.</summary>
    private async Task<bool> SpeakBubbleOffThread(IGameObject speaker, ArmedGameObject handle, string name, string text)
    {
        var eventId = Bubble();
        var snapshot = _sut.CaptureSpeaker(speaker, eventId);
        handle.Armed = true;
        _offThread = true;
        return await Task.Run(() => _sut.ProcessSpeechAsync(eventId, snapshot, speaker, name, text));
    }

    private string? StoredVoice(string name)
        => _realDb.FindCharacter(name, Genders.Female, NpcRaces.Elezen, (int)ClientLanguage.English)?.VoiceKey;

    [Fact]
    public async Task BubbleOffThread_QueuesWithTheSnapshotsIdentity()
    {
        GameReportsFemaleElezen();
        var speaker = ArmedGameObject.Create(ObjectKind.EventNpc, 1234, "Bubbly", new Vector3(10, 0, 20), out var handle);

        var queued = await SpeakBubbleOffThread(speaker, handle, "Bubbly", "Fine weather today.");

        Assert.Empty(LoggedErrors());
        Assert.True(queued);
        var message = Assert.Single(_queued);
        Assert.Equal((ObjectKind.EventNpc, 1234u, NpcRaces.Elezen, Genders.Female),
            (message.Speaker.ObjectKind, message.NpcBaseId, message.Speaker.Race, message.Speaker.Gender));
        Assert.Same(speaker, message.SpeakerObj);
        Assert.Equal(1234L, _context.VoiceClips.Single().NpcBaseId);
    }

    [Fact]
    public async Task UnnamedBubbleOffThread_IsNamedFromTheSnapshotsZoneAndPosition()
    {
        GameReportsFemaleElezen();
        var speaker = ArmedGameObject.Create(ObjectKind.EventNpc, 55, "", new Vector3(10, 0, 20), out var handle);
        var map = new Echokraut.Helper.Functional.MapParameters(100, 0, 0);
        var snapshot = new SpeakerSnapshot
        {
            ObjectKind = ObjectKind.EventNpc, BaseId = 55, Position = new Vector3(10, 0, 20),
            Race = NpcRaces.Elezen, Gender = Genders.Female, ZoneName = "Limsa Lominsa", Map = map,
        };
        handle.Armed = true;
        _offThread = true;

        await Task.Run(() => _sut.ProcessSpeechAsync(Bubble(), snapshot, speaker, "", "Out of my way!"));

        Assert.Empty(LoggedErrors());
        var (mapX, mapY) = Echokraut.Helper.Functional.TalkTextHelper.MapCoordinates(map, new Vector3(10, 0, 20));
        Assert.Equal((21.7f, 21.9f), ((float)Math.Round(mapX, 1), (float)Math.Round(mapY, 1)));
        Assert.Equal($"BB-Limsa Lominsa ({mapX:F1}, {mapY:F1})", Assert.Single(_queued).Speaker.Name);
    }

    [Fact]
    public void CaptureSpeaker_WithoutObject_IsNoneWithBaseIdZero()
    {
        var snapshot = _sut.CaptureSpeaker(null, Bubble());

        Assert.Equal((ObjectKind.None, 0u, (Vector3?)null), (snapshot.ObjectKind, snapshot.BaseId, snapshot.Position));
    }

    [Fact]
    public void CaptureSpeaker_ReadsTheObjectAndTheCharacterData()
    {
        GameReportsFemaleElezen();
        var speaker = ArmedGameObject.Create(ObjectKind.BattleNpc, 77, "Guard", new Vector3(1, 2, 3), out _);

        var snapshot = _sut.CaptureSpeaker(speaker, Bubble());

        Assert.Equal((ObjectKind.BattleNpc, 77u, "Guard", (Vector3?)new Vector3(1, 2, 3), NpcRaces.Elezen, "Elezen", 7, Genders.Female),
            (snapshot.ObjectKind, snapshot.BaseId, snapshot.Name, snapshot.Position, snapshot.Race, snapshot.RaceStr, snapshot.ModelId, snapshot.Gender));
    }

    [Fact]
    public async Task FirstTimeChild_GetsAChildVoiceAtOnce_WithNoExtraSave()
    {
        GameReportsFemaleElezen();
        var grown = ArmedGameObject.Create(ObjectKind.EventNpc, 10, "Grown", Vector3.Zero, out _);
        var before = _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter));
        await _sut.ProcessSpeechAsync(new EKEventId(1, TextSource.AddonTalk), grown, "Grown", "Hello.");
        var adultSaves = _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter)) - before;

        _characterData.Setup(c => c.GetBodyType(It.IsAny<EKEventId>(), 11)).Returns(BodyType.Child);
        var child = ArmedGameObject.Create(ObjectKind.EventNpc, 11, "Kiddo", Vector3.Zero, out _);
        before = _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter));
        await _sut.ProcessSpeechAsync(new EKEventId(2, TextSource.AddonTalk), child, "Kiddo", "Hi there!");
        var childSaves = _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter)) - before;

        Assert.Equal(ChildVoice, StoredVoice("Kiddo"));
        Assert.Equal(ChildVoice, _queued.Last().Speaker.voice);
        Assert.Equal(adultSaves, childSaves);

        before = _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter));
        await _sut.ProcessSpeechAsync(new EKEventId(3, TextSource.AddonTalk), child, "Kiddo", "Again!");
        Assert.Equal(0, _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter)) - before);
        Assert.Equal(ChildVoice, _queued.Last().Speaker.voice);
    }

    [Fact]
    public async Task ExistingNpcTurnedChild_IsCorrectedBeforeTheFitCheck_InOneSave()
    {
        GameReportsFemaleElezen();
        var npc = ArmedGameObject.Create(ObjectKind.EventNpc, 12, "Shifty", Vector3.Zero, out _);
        await _sut.ProcessSpeechAsync(new EKEventId(1, TextSource.AddonTalk), npc, "Shifty", "First line.");
        Assert.Equal(AdultVoice, StoredVoice("Shifty"));

        _characterData.Setup(c => c.GetBodyType(It.IsAny<EKEventId>(), 12)).Returns(BodyType.Child);
        var before = _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter));
        await _sut.ProcessSpeechAsync(new EKEventId(2, TextSource.AddonTalk), npc, "Shifty", "Second line.");

        Assert.Equal(ChildVoice, _queued.Last().Speaker.voice);
        Assert.Equal(ChildVoice, StoredVoice("Shifty"));
        Assert.Equal(1, _dbCalls.Count(nameof(IDatabaseService.UpsertCharacter)) - before);
    }

    // ---- A disabled voice never speaks ----

    private void DisableAllVoices()
    {
        foreach (var key in new[] { AdultVoice, ChildVoice })
        {
            var voice = Voice(key, child: key == ChildVoice);
            voice.IsEnabled = false;
            _realDb.UpsertVoice(voice);
        }
    }

    private void LiveGeneration()
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;
        _config.EchokrauTts.BaseUrl = "http://192.0.2.1:8765";
    }

    [Theory]
    [InlineData("Grown")]
    [InlineData("")]
    public async Task AssignedVoiceDisabled_NothingElseFits_LineIsSilent_AndSpeaksAgainOnceEnabled(string name)
    {
        LiveGeneration();
        GameReportsFemaleElezen();
        var npc = ArmedGameObject.Create(ObjectKind.EventNpc, 10, name, Vector3.Zero, out _);
        await _sut.ProcessSpeechAsync(Line(1), npc, name, "First line.");
        Assert.Equal(AdultVoice, Assert.Single(_queued).Speaker.voice);

        DisableAllVoices();
        await _sut.ProcessSpeechAsync(Line(2), npc, name, "Second line.");
        Assert.Equal(new[] { "First line." }, QueuedTexts());

        _realDb.UpsertVoice(Voice(AdultVoice, child: false));
        await _sut.ProcessSpeechAsync(Line(3), npc, name, "Third line.");
        Assert.Equal(new[] { "First line.", "Third line." }, QueuedTexts());
        Assert.Equal(AdultVoice, _queued.Last().Speaker.voice);
        Assert.Empty(LoggedErrors());
    }

    // ---- Off the framework thread: prefix on the caller, the rest on the injected scheduler ----

    private (VoiceMessageProcessor Processor, ManualScheduler Scheduler) Manual()
    {
        var scheduler = new ManualScheduler();
        return (_newProcessor(scheduler), scheduler);
    }

    private IGameObject Npc(uint baseId, string name)
        => ArmedGameObject.Create(ObjectKind.EventNpc, baseId, name, Vector3.Zero, out _);

    private static EKEventId Line(int id, TextSource source = TextSource.AddonTalk) => new(id, source);

    private string[] QueuedTexts() => _queued.Select(m => m.Text).ToArray();

    private void ScriptContinuation(Dictionary<string, ContinuationResult> script)
        => _continuation.Setup(c => c.Apply(It.IsAny<string>(), It.IsAny<TextSource>(), It.IsAny<ClientLanguage>()))
            .Returns<string, TextSource, ClientLanguage>((s, _, _) => script[s]);

    [Fact]
    public async Task TalkLine_ReturnsBeforeAnyDbWorkOrQueueing_TheSchedulerDoesIt()
    {
        GameReportsFemaleElezen();
        var (sut, scheduler) = Manual();

        var pending = sut.ProcessSpeechAsync(Line(1), Npc(20, "Glazrael"), "Glazrael", "Welcome to the Octant!");

        Assert.False(pending.IsCompleted);
        Assert.Equal(0, _context.VoiceClips.Count());
        Assert.Equal(0, _dbCalls.Count(nameof(IDatabaseService.GetMutedBaseIds)));
        Assert.Empty(_queued);
        Assert.Equal(1, scheduler.Pending);

        scheduler.RunAll();

        Assert.True(await pending);
        Assert.Equal("Welcome to the Octant!", _context.VoiceClips.Single().OriginalText);
        Assert.Equal(1, _dbCalls.Count(nameof(IDatabaseService.GetMutedBaseIds)));
        Assert.Equal(new[] { "Welcome to the Octant!" }, QueuedTexts());
    }

    [Fact]
    public async Task Continuation_AndAlreadySpoken_HappenOnTheCaller_InCallOrder()
    {
        GameReportsFemaleElezen();
        ScriptContinuation(new()
        {
            ["Box one"] = new("Box one and its end.", "and its end.", false),
            ["and its end. Box two"] = new("Box two", null, true),
            ["and its end."] = new("", null, true),
        });
        var (sut, scheduler) = Manual();
        var spoken = new List<EKEventId>();
        sut.AlreadySpoken += spoken.Add;
        var npc = Npc(21, "Rose");

        var first = sut.ProcessSpeechAsync(Line(1), npc, "Rose", "Box one");
        var second = sut.ProcessSpeechAsync(Line(2), npc, "Rose", "and its end. Box two");
        var third = sut.ProcessSpeechAsync(Line(3), npc, "Rose", "and its end.");

        Assert.Equal(3, _continuation.Invocations.Count(i => i.Method.Name == nameof(IDialogContinuationService.Apply)));
        Assert.Equal(new[] { 3 }, spoken.Select(e => e.Id));
        Assert.False(await third);
        Assert.Equal(2, scheduler.Pending);

        scheduler.RunAll();
        await Task.WhenAll(first, second);

        Assert.Equal(new[] { "Box one and its end.", "Box two" }, QueuedTexts());
        Assert.Equal(new[] { "Box one", "and its end. Box two" }, _queued.Select(m => m.OriginalText));
    }

    [Theory]
    [InlineData(TextSource.AddonTalk)]
    [InlineData(TextSource.AddonBattleTalk)]
    [InlineData(TextSource.AddonSelectString)]
    public async Task OrderedSource_SecondLineStartedFirst_StillQueuesAndPublishesAfterTheFirst(TextSource source)
    {
        GameReportsFemaleElezen();
        var (sut, scheduler) = Manual();
        var npc = Npc(22, "Swozblaet");

        var first = sut.ProcessSpeechAsync(Line(1, source), npc, "Swozblaet", "First line.");
        var second = sut.ProcessSpeechAsync(Line(2, source), npc, "Swozblaet", "Second line.");
        scheduler.RunAll(reverse: true);
        await Task.WhenAll(first, second);

        Assert.Equal(new[] { "First line.", "Second line." }, QueuedTexts());
        Assert.Equal("Second line.", _dialogState.CurrentVoiceMessage?.Text);
    }

    [Fact]
    public async Task TalkLine_IsNotHeldByAPendingBattleTalkLine()
    {
        GameReportsFemaleElezen();
        var (sut, scheduler) = Manual();

        var battle = sut.ProcessSpeechAsync(Line(1, TextSource.AddonBattleTalk), Npc(23, "Raubahn"), "Raubahn", "Hold the line!");
        var talk = sut.ProcessSpeechAsync(Line(2), Npc(24, "Rose"), "Rose", "Over here.");
        scheduler.RunAt(1);

        Assert.True(await talk);
        Assert.Equal(new[] { "Over here." }, QueuedTexts());
        Assert.False(battle.IsCompleted);

        scheduler.RunAll();
        Assert.True(await battle);
    }

    [Fact]
    public async Task FaultedFirstLine_DoesNotHoldTheSecondOfItsSource()
    {
        GameReportsFemaleElezen();
        _text.Setup(t => t.AnalyzeAndImproveText("Boom.")).Throws(new InvalidOperationException("broken text"));
        var (sut, scheduler) = Manual();
        var npc = Npc(25, "Glazrael");

        var first = sut.ProcessSpeechAsync(Line(1), npc, "Glazrael", "Boom.");
        var second = sut.ProcessSpeechAsync(Line(2), npc, "Glazrael", "Still here.");
        scheduler.RunAll();

        Assert.False(await first);
        Assert.True(await second);
        Assert.Equal(new[] { "Still here." }, QueuedTexts());
    }

    [Fact]
    public async Task LinesThatStopInThePrefix_TakeNoSlot()
    {
        GameReportsFemaleElezen();
        ScriptContinuation(new()
        {
            ["only the end."] = new("", null, true),
            ["Next line."] = new("Next line.", null, false),
            ["After the failed start."] = new("After the failed start.", null, false),
        });
        var (sut, scheduler) = Manual();
        var npc = Npc(26, "Rose");

        Assert.False(await sut.ProcessSpeechAsync(Line(1), npc, "Rose", "only the end."));
        scheduler.ThrowOnNextQueue = true;
        Assert.False(await sut.ProcessSpeechAsync(Line(2), npc, "Rose", "Next line."));
        var third = sut.ProcessSpeechAsync(Line(3), npc, "Rose", "After the failed start.");
        scheduler.RunAll();

        Assert.True(await third);
        Assert.Equal(new[] { "After the failed start." }, QueuedTexts());
    }

    [Fact]
    public async Task LineSkippedBeforeItRuns_IsNeitherPublishedNorQueued_ButLoggedAndReported()
    {
        GameReportsFemaleElezen();
        var (sut, scheduler) = Manual();
        var previous = new VoiceMessage { Text = "Earlier speaker" };
        _dialogState.CurrentVoiceMessage = previous;

        var pending = sut.ProcessSpeechAsync(Line(1), Npc(27, "Rose"), "Rose", "Skipped line.");
        _epochs[TextSource.AddonTalk] = 1;
        scheduler.RunAll();

        Assert.False(await pending);
        Assert.Empty(_queued);
        Assert.Same(previous, _dialogState.CurrentVoiceMessage);
        Assert.Equal("Skipped line.", _context.VoiceClips.Single().OriginalText);
        _lineSubmission.Verify(l => l.Report(It.IsAny<NpcMapData>(), 27u, "Skipped line.", TextSource.AddonTalk,
            ClientLanguage.English, false), Times.Once);
    }

    [Fact]
    public async Task LineSkippedWhileItsSpeakerIsResolved_IsNeitherPublishedNorQueued()
    {
        GameReportsFemaleElezen();
        _characterData.Setup(c => c.GetBodyType(It.IsAny<EKEventId>(), 28u))
            .Returns(() => { _epochs[TextSource.AddonTalk] = 1; return BodyType.Adult; });
        var (sut, scheduler) = Manual();

        var pending = sut.ProcessSpeechAsync(Line(1), Npc(28, "Rose"), "Rose", "Skipped mid-way.");
        scheduler.RunAll();

        Assert.False(await pending);
        Assert.Empty(_queued);
        Assert.Null(_dialogState.CurrentVoiceMessage);
        Assert.Equal("Skipped mid-way.", _context.VoiceClips.Single().OriginalText);
        _lineSubmission.Verify(l => l.Report(It.IsAny<NpcMapData>(), 28u, "Skipped mid-way.", TextSource.AddonTalk,
            ClientLanguage.English, false), Times.Once);
    }

    [Fact]
    public async Task DialogClosedWithoutCancel_LineStillPlays_ButIsNotPublished()
    {
        GameReportsFemaleElezen();
        var (sut, scheduler) = Manual();

        var pending = sut.ProcessSpeechAsync(Line(1), Npc(32, "Rose"), "Rose", "Still talking.");
        _dialogState.CurrentVoiceMessage = null;
        _dialogState.EndDialog();
        scheduler.RunAll();

        Assert.True(await pending);
        Assert.Equal(new[] { "Still talking." }, QueuedTexts());
        Assert.Null(_dialogState.CurrentVoiceMessage);
    }

    [Fact]
    public async Task NoBackend_StopsInThePrefix_TakesNoSlot()
    {
        GameReportsFemaleElezen();
        var (sut, scheduler) = Manual();
        var npc = Npc(31, "Rose");
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;
        _config.EchokrauTts.BaseUrl = "";

        Assert.False(await sut.ProcessSpeechAsync(Line(1), npc, "Rose", "No engine yet."));
        Assert.Equal(0, scheduler.Pending);

        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        var next = sut.ProcessSpeechAsync(Line(2), npc, "Rose", "Engine back.");
        scheduler.RunAll();

        Assert.True(await next);
        Assert.Equal(new[] { "Engine back." }, QueuedTexts());
    }

    [Fact]
    public async Task VolumeAndZone_AreReadOnTheCaller_NotAfterTheSwitch()
    {
        GameReportsFemaleElezen();
        _volume.Setup(v => v.GetVoiceVolume(It.IsAny<EKEventId>())).Returns(0.5f);
        var (sut, scheduler) = Manual();

        var pending = sut.ProcessSpeechAsync(Line(1), Npc(29, "Rose"), "Rose", "Volume check.");
        _volume.Setup(v => v.GetVoiceVolume(It.IsAny<EKEventId>())).Returns(0.25f);
        scheduler.RunAll();

        Assert.True(await pending);
        Assert.Equal(0.5f, Assert.Single(_queued).Volume);
        _volume.Verify(v => v.GetVoiceVolume(It.IsAny<EKEventId>()), Times.Once);
        _lumina.Verify(l => l.GetTerritory(), Times.Once);
    }

    [Fact]
    public async Task CallerInsideAnotherScheduler_TheRestStillRunsOnTheInjectedOne()
    {
        GameReportsFemaleElezen();
        var (sut, scheduler) = Manual();
        var framework = new ManualScheduler();

        var outer = Task.Factory.StartNew(() => sut.ProcessSpeechAsync(Line(1), Npc(30, "Rose"), "Rose", "From the framework."),
            CancellationToken.None, TaskCreationOptions.None, framework);
        framework.RunAll();
        var pending = await outer;

        Assert.Equal(0, framework.Pending);
        Assert.Equal(1, scheduler.Pending);
        Assert.Empty(_queued);

        scheduler.RunAll();
        Assert.True(await pending);
    }
}

/// <summary>A game object whose every member throws once armed, like Dalamud's off the framework thread.</summary>
public class ArmedGameObject : DispatchProxy
{
    private readonly Dictionary<string, object?> _values = new();

    public bool Armed { get; set; }

    public static IGameObject Create(ObjectKind kind, uint baseId, string name, Vector3 position, out ArmedGameObject handle)
    {
        var proxy = Create<IGameObject, ArmedGameObject>();
        handle = (ArmedGameObject)(object)proxy;
        handle._values["get_ObjectKind"] = kind;
        handle._values["get_BaseId"] = baseId;
        handle._values["get_Name"] = (SeString)name;
        handle._values["get_Position"] = position;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (Armed) throw new InvalidOperationException("Not on main thread!");
        if (_values.TryGetValue(targetMethod!.Name, out var value)) return value;
        var type = targetMethod.ReturnType;
        return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}

/// <summary>Forwards every call to the real instance and counts them by method name.</summary>
public class CallCounter<T> : DispatchProxy where T : class
{
    private readonly ConcurrentDictionary<string, int> _calls = new();
    private T _target = null!;

    public static T Wrap(T target, out CallCounter<T> counter)
    {
        var proxy = Create<T, CallCounter<T>>();
        counter = (CallCounter<T>)(object)proxy;
        counter._target = target;
        return proxy;
    }

    public int Count(string method) => _calls.TryGetValue(method, out var n) ? n : 0;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        _calls.AddOrUpdate(targetMethod!.Name, 1, (_, n) => n + 1);
        try
        {
            return targetMethod.Invoke(_target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}

/// <summary>Queues tasks until the test runs them, in arrival order, reversed, or one by index.</summary>
public sealed class ManualScheduler : TaskScheduler
{
    private readonly List<Task> _tasks = new();

    public bool ThrowOnNextQueue { get; set; }

    public int Pending { get { lock (_tasks) return _tasks.Count; } }

    protected override void QueueTask(Task task)
    {
        if (ThrowOnNextQueue)
        {
            ThrowOnNextQueue = false;
            throw new InvalidOperationException("scheduler refused the task");
        }
        lock (_tasks) _tasks.Add(task);
    }

    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

    protected override IEnumerable<Task> GetScheduledTasks() { lock (_tasks) return _tasks.ToArray(); }

    public void RunAll(bool reverse = false)
    {
        while (true)
        {
            Task[] batch;
            lock (_tasks)
            {
                if (_tasks.Count == 0) return;
                batch = _tasks.ToArray();
                _tasks.Clear();
            }
            foreach (var task in reverse ? batch.Reverse() : batch)
                TryExecuteTask(task);
        }
    }

    public void RunAt(int index)
    {
        Task task;
        lock (_tasks)
        {
            task = _tasks[index];
            _tasks.RemoveAt(index);
        }
        TryExecuteTask(task);
    }
}
