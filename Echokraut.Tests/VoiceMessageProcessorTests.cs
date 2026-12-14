using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.ExceptionServices;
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
    private readonly List<VoiceMessage> _queued = new();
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

        var volume = new Mock<IVolumeService>();
        volume.Setup(v => v.GetVoiceVolume(It.IsAny<EKEventId>())).Returns(1f);

        var jsonData = new Mock<IJsonDataService>();
        jsonData.Setup(j => j.GetNpcName(It.IsAny<string>())).Returns<string>(s => s);
        jsonData.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());

        _gameObjects.Setup(g => g.LocalPlayer).Returns(() => OffThreadGuard<IGameObject?>(null));
        _gameObjects.Setup(g => g.GetSpawnedNpcBaseIds()).Returns(() => OffThreadGuard(new HashSet<uint>()));

        var audioFiles = new Mock<IAudioFileService>();
        audioFiles.Setup(a => a.RemovePlayerNameInText(It.IsAny<string>())).Returns<string>(s => s);
        audioFiles.Setup(a => a.VoiceMessageToFileName(It.IsAny<string>())).Returns<string>(s => s);

        var continuation = new Mock<IDialogContinuationService>();
        continuation.Setup(c => c.Apply(It.IsAny<string>(), It.IsAny<TextSource>(), It.IsAny<ClientLanguage>()))
            .Returns<string, TextSource, ClientLanguage>((s, _, _) => new ContinuationResult(s, null, false));

        _queue.Setup(q => q.Enqueue(It.IsAny<VoiceMessage>(), It.IsAny<bool>()))
            .Callback<VoiceMessage, bool>((m, _) => _queued.Add(m));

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
            new Mock<IGameVoiceReferenceService>().Object);

        _sut = new VoiceMessageProcessor(
            _log.Object,
            _text.Object,
            _characterData.Object,
            _lumina.Object,
            volume.Object,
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
            new DialogStateService(),
            new Mock<ILineSubmissionService>().Object,
            continuation.Object);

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
    public async Task UnnamedBubbleOffThread_IsNamedFromTheSnapshotsPosition()
    {
        GameReportsFemaleElezen();
        Vector3? namedAt = null;
        _text.Setup(t => t.GetBubbleName(It.IsAny<Lumina.Excel.Sheets.TerritoryType?>(), It.IsAny<Vector3?>()))
            .Callback<Lumina.Excel.Sheets.TerritoryType?, Vector3?>((_, p) => namedAt = p)
            .Returns("BB-Somewhere (12.0, 13.0)");
        var speaker = ArmedGameObject.Create(ObjectKind.EventNpc, 55, "", new Vector3(10, 0, 20), out var handle);

        await SpeakBubbleOffThread(speaker, handle, "", "Out of my way!");

        Assert.Empty(LoggedErrors());
        Assert.Equal(new Vector3(10, 0, 20), namedAt);
        Assert.Equal("BB-Somewhere (12.0, 13.0)", Assert.Single(_queued).Speaker.Name);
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
