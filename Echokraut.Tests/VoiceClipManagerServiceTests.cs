using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Tests.SelfTest;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// Generation in the Voice Clip Manager: the reason a clip was not generated reaches the caller, and
/// a clip that gave way to a live line is retried instead of saved. Real in-memory DB; the backend
/// (HTTP) and the audio file writer (disk) are the mocked boundaries.
/// </summary>
public sealed class VoiceClipManagerServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DatabaseService _db;
    private readonly Mock<IBackendService> _backend = new();
    private readonly Mock<IAudioFileService> _audioFiles = new();
    private readonly NpcDataService _npcData;
    private readonly Mock<IGameObjectService> _gameObjects = new();
    private readonly Mock<IAudioPlaybackService> _playback = new();
    private readonly List<VoiceMessage> _sentToBackend = new();
    private readonly Configuration _config = new() { BackendSelection = TTSBackends.EchokrauTTS };
    private readonly List<byte[]> _written = new();
    private readonly VoiceClipManagerService _sut;
    private readonly string _audioDir = Path.Combine(Path.GetTempPath(), $"ek-vcm-rows-{Guid.NewGuid():N}");

    public VoiceClipManagerServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var log = SelfTestFixtures.Log();
        _db = new DatabaseService(log.Object,
            new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options));
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;

        var jsonData = new Mock<IJsonDataService>();
        jsonData.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());
        _npcData = new NpcDataService(log.Object, _db, jsonData.Object);
        Directory.CreateDirectory(_audioDir);
        _gameObjects.Setup(g => g.LocalPlayerName).Returns("Test Player");
        _backend.Setup(b => b.IsBackendReachableAsync()).ReturnsAsync(true);
        _audioFiles.Setup(a => a.GetLocalAudioPath(It.IsAny<string>(), It.IsAny<VoiceMessage>())).Returns("C:/audio/clip.wav");
        _audioFiles.Setup(a => a.WriteStreamToFile(It.IsAny<EKEventId>(), It.IsAny<VoiceMessage>(), It.IsAny<Stream>(), It.IsAny<string>(), false))
            .Returns<EKEventId, VoiceMessage, Stream, string, bool>((_, _, stream, _, _) =>
            {
                var copy = new MemoryStream();
                stream.Position = 0;
                stream.CopyTo(copy);
                _written.Add(copy.ToArray());
                return Task.FromResult(true);
            });

        _sut = new VoiceClipManagerService(_db, _backend.Object, _audioFiles.Object,
            _playback.Object, _npcData, _gameObjects.Object, log.Object, _config);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
        Directory.Delete(_audioDir, recursive: true);
    }

    private VoiceClipEntity Clip(string speaker, string voiceKey, string text = "Hello there.")
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = speaker, Race = (int)NpcRaces.Hyur, Gender = (int)Genders.Male, Language = 1,
        });
        var clip = _db.LogOrUpdateVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id, NpcBaseId = 1, TextSource = 2, Language = 1,
            OriginalText = text, CleanedText = text, VoiceKey = voiceKey,
        });
        clip.Character = character;
        return clip;
    }

    private void BackendAnswers(params (VoiceClipGenerationResult Result, byte[]? Audio)[] answers)
    {
        var queue = new Queue<(VoiceClipGenerationResult, byte[]?)>(answers);
        _backend.Setup(b => b.GenerateBatchVoiceAsync(It.IsAny<VoiceMessage>(), It.IsAny<CancellationToken>()))
            .Returns<VoiceMessage, CancellationToken>((m, _) =>
            {
                _sentToBackend.Add(m);
                var (result, audio) = queue.Dequeue();
                if (audio != null) m.Stream = new MemoryStream(audio);
                return Task.FromResult(result);
            });
    }

    [Fact]
    public void PlayVoiceClip_QueuesAMessageMarkedFromClipManager()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ek-vcm-test-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        try
        {
            var clip = Clip("Thancred", "Male_Hyur.wav");
            clip.SavePath = path;
            VoiceMessage? queued = null;
            _playback.Setup(p => p.AddToQueue(It.IsAny<VoiceMessage>())).Callback<VoiceMessage>(m => queued = m);

            _sut.PlayVoiceClip(clip);

            Assert.NotNull(queued);
            using (queued!.Stream)
            {
                Assert.True(queued.FromClipManager);
                Assert.Equal("Hello there.", queued.Text);
                Assert.Equal(TextSource.VoiceTest, queued.Source);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task GenerateForVoiceClip_EveryMessageSentToTheBackend_IsMarkedFromClipManager()
    {
        _config.AutoGenerateShareableAliases = true;
        var clip = Clip("Tataru", "Female_Lalafell.wav", $"Welcome back, {TalkTextHelper.PlaceholderFirstName}!");
        clip.HasPlayerPlaceholder = true;
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }),
            (VoiceClipGenerationResult.Generated, new byte[] { 2 }),
            (VoiceClipGenerationResult.Generated, new byte[] { 3 }));

        await _sut.GenerateForVoiceClip(clip);

        Assert.Equal(new[] { true, true, true }, _sentToBackend.Select(m => m.FromClipManager));
    }

    private NpcMapData CachedThancred(string voiceKey)
    {
        _npcData.SaveCharacter(new NpcMapData(ObjectKind.None)
        {
            Name = "Thancred", Race = NpcRaces.Hyur, RaceStr = "Hyur", Gender = Genders.Male,
            BodyType = BodyType.Adult, Language = ClientLanguage.English, voice = voiceKey,
        });
        return _npcData.MappedNpcs.Single(n => n.Name == "Thancred");
    }

    [Fact]
    public async Task GenerateForVoiceClip_ChildClipOfCachedAdult_MessageIsChild_CacheKeepsBodyTypeAndVoice()
    {
        var clip = Clip("Thancred", "Male_Hyur.wav");
        clip.BodyType = (int)BodyType.Child;
        var cached = CachedThancred("Male_Hyur.wav");
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }));

        await _sut.GenerateForVoiceClip(clip);

        var sent = Assert.Single(_sentToBackend);
        Assert.Equal(BodyType.Child, sent.Speaker.BodyType);
        Assert.Equal("Male_Hyur.wav", sent.Speaker.voice);
        Assert.Equal(BodyType.Adult, cached.BodyType);
        Assert.Equal("Male_Hyur.wav", cached.voice);
        Assert.Same(cached, _npcData.MappedNpcs.Single(n => n.Name == "Thancred"));
    }

    [Fact]
    public async Task GenerateForVoiceClip_CachedEntryWithoutVoice_GetsThePick_MessageAndClipUseIt()
    {
        var clip = Clip("Thancred", "");
        var cached = CachedThancred("");
        _backend.Setup(b => b.EnsureFittingVoice(It.IsAny<NpcMapData>(), It.IsAny<EKEventId>()))
            .Returns<NpcMapData, EKEventId>((n, _) =>
            {
                n.voice = "Picked.wav";
                return true;
            });
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }));

        await _sut.GenerateForVoiceClip(clip);

        Assert.Equal("Picked.wav", cached.voice);
        Assert.Equal(BodyType.Adult, cached.BodyType);
        Assert.Equal("Picked.wav", Assert.Single(_sentToBackend).Speaker.voice);
        Assert.Equal("Picked.wav", _db.GetVoiceClips().Single(c => c.Id == clip.Id).VoiceKey);
    }

    [Fact]
    public async Task GenerateForVoiceClip_ChildClipWithoutCacheEntry_PickIsSaved_CharacterRowStaysAdult()
    {
        var clip = Clip("Thancred", "");
        clip.BodyType = (int)BodyType.Child;
        BodyType? pickedFor = null;
        _backend.Setup(b => b.EnsureFittingVoice(It.IsAny<NpcMapData>(), It.IsAny<EKEventId>()))
            .Returns<NpcMapData, EKEventId>((n, _) =>
            {
                pickedFor = n.BodyType;
                n.voice = "Picked.wav";
                _npcData.SaveCharacter(n);
                return true;
            });
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }));

        await _sut.GenerateForVoiceClip(clip);

        Assert.Equal(BodyType.Adult, pickedFor);
        var row = _db.FindCharacter("Thancred", Genders.Male, NpcRaces.Hyur, 1)!;
        Assert.Equal((int)BodyType.Adult, row.BodyType);
        Assert.Equal("Picked.wav", row.VoiceKey);
        var sent = Assert.Single(_sentToBackend);
        Assert.Equal(BodyType.Child, sent.Speaker.BodyType);
        Assert.Equal("Picked.wav", sent.Speaker.voice);
    }

    [Fact]
    public async Task GenerateForVoiceClip_CachedEntryWithoutVoice_ClipPinsVoice_CacheAndMessageUseTheClipVoice()
    {
        var clip = Clip("Thancred", "Pinned.wav");
        var cached = CachedThancred("");
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }));

        await _sut.GenerateForVoiceClip(clip);

        Assert.Equal("Pinned.wav", cached.voice);
        Assert.Equal("Pinned.wav", Assert.Single(_sentToBackend).Speaker.voice);
    }

    [Fact]
    public async Task GenerateForVoiceClip_VoiceDisabled_IsNoVoice_NothingSent_AssignmentStays()
    {
        var clip = Clip("Thancred", "Male_Hyur.wav");
        var cached = CachedThancred("Male_Hyur.wav");
        _backend.Setup(b => b.ResolveVoice(It.Is<NpcMapData>(n => n.voice == "Male_Hyur.wav")))
            .Returns(new EchokrautVoice { BackendVoice = "Male_Hyur.wav", IsEnabled = false });
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }));

        Assert.Equal(VoiceClipGenerationResult.NoVoice, await _sut.GenerateForVoiceClip(clip));

        Assert.Empty(_sentToBackend);
        Assert.Equal("Male_Hyur.wav", cached.voice);
    }

    [Fact]
    public async Task GenerateAllUnsaved_NoFittingVoice_CountedPerSpeaker_NothingSentToTheBackend()
    {
        var clips = new[] { Clip("Thancred", ""), Clip("Thancred", ""), Clip("", "") };

        var summary = await _sut.GenerateAllUnsaved(clips);

        Assert.Equal((3, 0, 0), (summary.NoVoice, summary.Generated, summary.Failed));
        Assert.Equal(new[] { "Thancred", "" }, summary.SpeakersWithoutVoice);
        Assert.Equal("0 generated · 3 without a voice (Thancred, Narrator)", VoiceClipGenerationText.Summary(summary));
        _backend.Verify(b => b.GenerateBatchVoiceAsync(It.IsAny<VoiceMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GenerateForVoiceClip_UnresolvedPlayerName_IsTheReason()
    {
        _gameObjects.Setup(g => g.LocalPlayerName).Returns("");
        var clip = Clip("Tataru", "Female_Lalafell.wav", $"Welcome back, {TalkTextHelper.PlaceholderFirstName}!");

        Assert.Equal(VoiceClipGenerationResult.UnresolvedPlayerName, await _sut.GenerateForVoiceClip(clip));
        Assert.Empty(_written);
    }

    // The alias checkbox is hidden without developer mode, but a stored "on" keeps generating the variants.
    [Fact]
    public async Task GenerateForVoiceClip_AliasesOnWithDeveloperModeOff_StillSavesBothAliasVariants()
    {
        _config.DeveloperMode = false;
        _config.AutoGenerateShareableAliases = true;
        var clip = Clip("Tataru", "Female_Lalafell.wav", $"Welcome back, {TalkTextHelper.PlaceholderFirstName}!");
        clip.HasPlayerPlaceholder = true;
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }),
            (VoiceClipGenerationResult.Generated, new byte[] { 2 }),
            (VoiceClipGenerationResult.Generated, new byte[] { 3 }));

        var result = await _sut.GenerateForVoiceClip(clip);

        Assert.Equal(VoiceClipGenerationResult.Generated, result);
        Assert.Equal(new[] { new byte[] { 1 }, new byte[] { 2 }, new byte[] { 3 } }, _written);
        Assert.Equal(TalkTextHelper.GetPlayerAlias(Dalamud.Game.ClientLanguage.English, true),
            _db.GetVoiceClipGeneration(clip.Id, 0, 1)?.PlayerName);
        Assert.Equal(TalkTextHelper.GetPlayerAlias(Dalamud.Game.ClientLanguage.English, false),
            _db.GetVoiceClipGeneration(clip.Id, 0, 2)?.PlayerName);
    }

    [Fact]
    public async Task GenerateForVoiceClip_VoiceDisabledAfterTheMainClip_NoAliasIsGenerated()
    {
        _config.AutoGenerateShareableAliases = true;
        var clip = Clip("Tataru", "Female_Lalafell.wav", $"Welcome back, {TalkTextHelper.PlaceholderFirstName}!");
        clip.HasPlayerPlaceholder = true;
        _backend.Setup(b => b.ResolveVoice(It.IsAny<NpcMapData>()))
            .Returns(() => new EchokrautVoice { BackendVoice = "Female_Lalafell.wav", IsEnabled = _written.Count == 0 });
        BackendAnswers((VoiceClipGenerationResult.Generated, new byte[] { 1 }),
            (VoiceClipGenerationResult.Generated, new byte[] { 2 }),
            (VoiceClipGenerationResult.Generated, new byte[] { 3 }));

        Assert.Equal(VoiceClipGenerationResult.Generated, await _sut.GenerateForVoiceClip(clip));

        Assert.Equal(new[] { new byte[] { 1 } }, _written);
        Assert.Single(_sentToBackend);
    }

    [Fact]
    public async Task GenerateForVoiceClip_PreemptedByLiveLine_IsRetried_OnlyTheFullClipIsSaved()
    {
        var clip = Clip("Thancred", "Male_Hyur.wav");
        BackendAnswers((VoiceClipGenerationResult.Preempted, null), (VoiceClipGenerationResult.Generated, new byte[] { 1, 2, 3 }));

        var result = await _sut.GenerateForVoiceClip(clip);

        Assert.Equal(VoiceClipGenerationResult.Generated, result);
        Assert.Equal(new[] { new byte[] { 1, 2, 3 } }, _written);
        Assert.Equal("C:/audio/clip.wav", _db.GetVoiceClipGeneration(clip.Id, 0)?.SavePath);
    }

    [Fact]
    public async Task GenerateForVoiceClip_PreemptedEveryTime_GivesUpAsFailed_NothingSaved()
    {
        var clip = Clip("Thancred", "Male_Hyur.wav");
        BackendAnswers(Enumerable.Repeat((VoiceClipGenerationResult.Preempted, (byte[]?)null),
            VoiceClipManagerService.MaxPreemptRetries + 1).ToArray());

        Assert.Equal(VoiceClipGenerationResult.BackendFailed, await _sut.GenerateForVoiceClip(clip));
        Assert.Empty(_written);
        Assert.Null(_db.GetVoiceClipGeneration(clip.Id, 0));
    }

    [Fact]
    public async Task GenerateAllUnsaved_BackendUnreachable_SaysSo()
    {
        _backend.Setup(b => b.IsBackendReachableAsync()).ReturnsAsync(false);

        var summary = await _sut.GenerateAllUnsaved(new[] { Clip("Thancred", "Male_Hyur.wav") });

        Assert.True(summary.BackendUnreachable);
        Assert.Equal(0, summary.Generated);
    }

    [Fact]
    public async Task GenerateAllUnsaved_StopWhileWaitingForLive_EndsStopped_WithoutThrowing()
    {
        using var cts = new CancellationTokenSource();
        var waiting = new TaskCompletionSource();
        _backend.Setup(b => b.GenerateBatchVoiceAsync(It.IsAny<VoiceMessage>(), It.IsAny<CancellationToken>()))
            .Returns<VoiceMessage, CancellationToken>(async (_, ct) =>
            {
                waiting.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return VoiceClipGenerationResult.Generated;
            });

        var run = _sut.GenerateAllUnsaved(new[] { Clip("Thancred", "Male_Hyur.wav"), Clip("Minfilia", "Female_Hyur.wav") }, ct: cts.Token);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        var summary = await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(summary.Stopped);
        Assert.Equal((0, 0), (summary.Generated, summary.Failed));
        Assert.False(_sut.IsGenerating);
    }

    // ── Characters page collection ─────────────────────────────────────────────

    private static readonly DateTime Noon = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private NpcMapData Map(string name, bool player = false, string voiceKey = "",
        ClientLanguage language = ClientLanguage.English)
    {
        var npc = new NpcMapData(player ? ObjectKind.Pc : ObjectKind.EventNpc)
        {
            Name = name, Race = NpcRaces.Hyur, RaceStr = "Hyur", Gender = Genders.Male,
            Language = language, voice = voiceKey,
        };
        _npcData.SaveCharacter(npc);
        return npc;
    }

    private int IdOf(NpcMapData npc) => _db.FindCharacter(npc.Name, npc.Gender, npc.Race, (int)npc.Language)!.Id;

    private CharacterRow Row(NpcMapData npc) => new(IdOf(npc), npc.Name, npc.Gender, npc.Race, npc.Language, "", 0, 0,
        npc.ObjectKind == ObjectKind.Pc);

    private VoiceClipEntity Line(NpcMapData npc, string text, QuestType questType = QuestType.None,
        int minute = 0, TextSource source = TextSource.AddonTalk, bool saved = false, bool gameVoice = false)
    {
        var clip = _db.LogOrUpdateVoiceClip(new VoiceClipEntity
        {
            CharacterId = IdOf(npc), NpcBaseId = 1, TextSource = (int)source, Language = (int)npc.Language,
            OriginalText = text, CleanedText = text, QuestType = (int)questType, Timestamp = Noon.AddMinutes(minute),
        });
        if (saved)
        {
            var path = Path.Combine(_audioDir, $"{clip.Id}.wav");
            File.WriteAllBytes(path, new byte[] { 1 });
            _db.LogVoiceClipGeneration(clip.Id, 0, "Test Player", path, "",
                referenceSource: gameVoice ? ReferenceSource.GameVoice : ReferenceSource.VoicePack);
        }
        return clip;
    }

    private static (string Name, int Saved, int Total, string Voice, bool IsPlayer) Brief(CharacterRow row)
        => (row.Name, row.Saved, row.Total, row.Voice, row.IsPlayer);

    [Fact]
    public async Task LoadCharacterRows_Npcs_OneRowPerMappedNpcOfTheLanguage_SortedByName_EmptyOnesIncluded()
    {
        _npcData.SaveVoice(new EchokrautVoice { BackendVoice = "Female_Miqote_Yshtola.wav", voiceName = "Yshtola" });
        var yshtola = Map("Y'shtola", voiceKey: "Female_Miqote_Yshtola.wav");
        var alphinaud = Map("alphinaud");
        Map("Thancred");
        Map("Alisaie", language: ClientLanguage.German);
        Map("Test Player", player: true);
        Line(alphinaud, "One.", saved: true);
        Line(alphinaud, "Two.");
        Line(alphinaud, "Three.", QuestType.MSQ);
        var gone = Line(alphinaud, "File gone.");
        _db.LogVoiceClipGeneration(gone.Id, 0, "Test Player", Path.Combine(_audioDir, "missing.wav"), "");

        var rows = await _sut.LoadCharacterRows(new CharacterRowQuery(false, null, ClientLanguage.English));

        Assert.Equal(new[]
        {
            ("alphinaud", 1, 4, "", false),
            ("Thancred", 0, 0, "", false),
            ("Y'shtola", 0, 0, "Yshtola", false),
        }, rows.Select(Brief));
        Assert.Equal(IdOf(yshtola), rows[2].CharacterId);
        Assert.Equal((Genders.Male, NpcRaces.Hyur, ClientLanguage.English),
            (rows[2].Gender, rows[2].Race, rows[2].Language));
    }

    [Fact]
    public async Task LoadCharacterRows_Players_OnlyPlayers()
    {
        Map("Thancred");
        var player = Map("Test Player", player: true);
        Line(player, "Hi.", saved: true);

        var rows = await _sut.LoadCharacterRows(new CharacterRowQuery(true, null, ClientLanguage.English));

        Assert.Equal(new[] { ("Test Player", 1, 1, "", true) }, rows.Select(Brief));
    }

    [Fact]
    public async Task LoadCharacterRows_QuestFilter_DropsCharactersWithoutThatType_AndCountsOnlyThatType()
    {
        var alphinaud = Map("Alphinaud");
        var thancred = Map("Thancred");
        Line(alphinaud, "Msq one.", QuestType.MSQ, saved: true);
        Line(alphinaud, "Msq two.", QuestType.MSQ);
        Line(alphinaud, "Chat.", saved: true);
        Line(thancred, "Chat.");

        var msq = await _sut.LoadCharacterRows(new CharacterRowQuery(false, (int)QuestType.MSQ, ClientLanguage.English));
        var all = await _sut.LoadCharacterRows(new CharacterRowQuery(false, null, ClientLanguage.English));

        Assert.Equal(new[] { ("Alphinaud", 1, 2, "", false) }, msq.Select(Brief));
        Assert.Equal(new[] { ("Alphinaud", 2, 3, "", false), ("Thancred", 0, 1, "", false) }, all.Select(Brief));
    }

    [Fact]
    public async Task LoadCharacterRows_Cancelled_StopsBeforeTheNextCharacter()
    {
        var alphinaud = Map("Alphinaud");
        var thancred = Map("Thancred");
        Line(alphinaud, "One.");
        Line(thancred, "Two.");
        using var cts = new CancellationTokenSource();
        var probes = 0;
        _gameObjects.Setup(g => g.GetEffectivePlayerContentId(It.IsAny<bool>()))
            .Returns(() => { probes++; cts.Cancel(); return 0L; });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _sut.LoadCharacterRows(new CharacterRowQuery(false, null, ClientLanguage.English), cts.Token));

        Assert.Equal(1, probes);
    }

    [Fact]
    public async Task LoadClipGroups_MainScenarioFirst_NonQuestLast_ClipsBySourceTimeText_WithFacts()
    {
        var npc = Map("Alphinaud");
        var chat = Line(npc, "Chat.");
        var side = Line(npc, "Side.", QuestType.SideQuest);
        var tribe = Line(npc, "Tribe.", QuestType.BeastTribe);
        var battle = Line(npc, "Battle.", QuestType.MSQ, minute: 0, source: TextSource.AddonBattleTalk);
        var late = Line(npc, "Late.", QuestType.MSQ, minute: 9);
        var b = Line(npc, "B.", QuestType.MSQ, minute: 1, saved: true, gameVoice: true);
        var a = Line(npc, "A.", QuestType.MSQ, minute: 1, saved: true);

        var groups = await _sut.LoadClipGroups(Row(npc));

        Assert.Equal(new[] { (int)QuestType.MSQ, (int)QuestType.SideQuest, (int)QuestType.BeastTribe, (int)QuestType.None },
            groups.Select(g => g.QuestType));
        Assert.Equal(new[] { a.Id, b.Id, late.Id, battle.Id }, groups[0].Clips.Select(c => c.Id));
        Assert.Equal(new[] { 2, 0, 0, 0 }, groups.Select(g => g.Saved));
        Assert.Equal(new ClipFacts(true, false), groups[0].Facts[a.Id]);
        Assert.Equal(new ClipFacts(true, true), groups[0].Facts[b.Id]);
        Assert.Equal(new ClipFacts(false, false), groups[0].Facts[late.Id]);
        Assert.Equal(new[] { side.Id, tribe.Id, chat.Id },
            groups.Skip(1).Select(g => g.Clips.Single().Id));
    }

    [Fact]
    public async Task LoadClipGroups_Player_OneGroupWithAllClips()
    {
        var player = Map("Test Player", player: true);
        var first = Line(player, "Quest line.", QuestType.MSQ, minute: 0);
        var second = Line(player, "Chat line.", minute: 1, saved: true);

        var groups = await _sut.LoadClipGroups(Row(player));

        var group = Assert.Single(groups);
        Assert.Equal((int)QuestType.None, group.QuestType);
        Assert.Equal(new[] { first.Id, second.Id }, group.Clips.Select(c => c.Id));
        Assert.Equal(1, group.Saved);
    }

    [Fact]
    public async Task LoadClipGroups_NoClips_NoGroups()
    {
        var npc = Map("Thancred");

        Assert.Empty(await _sut.LoadClipGroups(Row(npc)));
    }

    [Fact]
    public async Task MissingClips_UnsavedOfEveryRow_InRowAndGroupOrder_QuestFilterApplied()
    {
        var alphinaud = Map("Alphinaud");
        var thancred = Map("Thancred");
        var aChat = Line(alphinaud, "Chat.");
        var aMsq = Line(alphinaud, "Msq.", QuestType.MSQ);
        Line(alphinaud, "Saved msq.", QuestType.MSQ, saved: true);
        var tMsq = Line(thancred, "Msq.", QuestType.MSQ);
        var rows = new[] { Row(thancred), Row(alphinaud) };

        var all = await _sut.MissingClips(rows, null);
        var msq = await _sut.MissingClips(rows, (int)QuestType.MSQ);

        Assert.Equal(new[] { tMsq.Id, aMsq.Id, aChat.Id }, all.Select(c => c.Id));
        Assert.Equal(new[] { tMsq.Id, aMsq.Id }, msq.Select(c => c.Id));
    }

    [Fact]
    public async Task SavedClips_SavedOfAllGroups_InGroupOrder()
    {
        var npc = Map("Alphinaud");
        var chat = Line(npc, "Chat.", saved: true);
        Line(npc, "Unsaved.", QuestType.MSQ);
        var msq = Line(npc, "Msq.", QuestType.MSQ, saved: true, gameVoice: true);
        Line(Map("Thancred"), "Other.", saved: true);

        var saved = await _sut.SavedClips(Row(npc));

        Assert.Equal(new[] { msq.Id, chat.Id }, saved.Select(c => c.Id));
    }

    // ── Discard cached long lines (legacy truncated stems) ──────────

    private static string Letters(string seed, int length) =>
        string.Concat(Enumerable.Repeat(seed, length / seed.Length + 1))[..length];

    private static string LegacyStem(string text) => AudioFileName.Normalize(text)[..AudioFileName.MaxStemLength];

    private string Wav(string stem)
    {
        var path = Path.Combine(_audioDir, stem + ".wav");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        return path;
    }

    private EchokrautDbContext FreshContext() =>
        new(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options);

    private sealed record LegacyCache(VoiceClipEntity LongLine, string[] Discarded, string ShortFile, string HashedFile,
        VoiceClipEntity ShortLine);

    /// <summary>
    /// Three clips with legacy stems (one long line with a player row and both alias rows, an import name with
    /// <c>_2</c>, a text of exactly 120 normalized chars) and two that stay (119 chars, hashed stem).
    /// </summary>
    private LegacyCache SeedLegacyCache()
    {
        var gerolt = Letters("gerolt", 132);
        var longLine = Clip("Gerolt", "Male_Hyur.wav", gerolt);
        var player = Wav(LegacyStem(gerolt));
        var male = Wav(LegacyStem(Letters("adventurer", 140)));
        var female = Wav(LegacyStem(Letters("adventuress", 140)));
        _db.LogVoiceClipGeneration(longLine.Id, 42, "Test Player", player, "Male_Hyur.wav");
        _db.LogVoiceClipGeneration(longLine.Id, 0, "", male, "Male_Hyur.wav", aliasGender: 1);
        _db.LogVoiceClipGeneration(longLine.Id, 0, "", female, "Male_Hyur.wav", aliasGender: 2);
        _db.UpdateVoiceClipSaved(longLine.Id, true, player);

        var tataru = Letters("tataru", 150);
        var imported = Wav(LegacyStem(tataru) + "_2");
        _db.LogVoiceClipGeneration(Clip("Tataru", "Female_Lalafell.wav", tataru).Id, 0, "", imported, "Female_Lalafell.wav");

        var exactText = Letters("alphinaud", 120);
        var exact = Wav(AudioFileName.Stem(exactText));
        _db.LogVoiceClipGeneration(Clip("Alphinaud", "Male_Elezen.wav", exactText).Id, 0, "", exact, "Male_Elezen.wav");

        var shortText = Letters("alisaie", 119);
        var shortLine = Clip("Alisaie", "Female_Elezen.wav", shortText);
        var shortFile = Wav(AudioFileName.Stem(shortText));
        _db.LogVoiceClipGeneration(shortLine.Id, 0, "", shortFile, "Female_Elezen.wav");
        _db.UpdateVoiceClipSaved(shortLine.Id, true, shortFile);

        var hashedText = Letters("urianger", 140);
        var hashedFile = Wav(AudioFileName.Stem(hashedText));
        _db.LogVoiceClipGeneration(Clip("Urianger", "Male_Elezen.wav", hashedText).Id, 0, "", hashedFile, "Male_Elezen.wav");

        return new LegacyCache(longLine, [player, male, female, imported, exact], shortFile, hashedFile, shortLine);
    }

    [Fact]
    public void CountLegacyTruncatedClips_CountsDistinctClips_TouchesNothing()
    {
        var seeded = SeedLegacyCache();

        Assert.Equal(3, _sut.CountLegacyTruncatedClips());

        Assert.All(seeded.Discarded, path => Assert.True(File.Exists(path), path));
        Assert.Equal(7, _db.GetGenerationSavePaths().Count);
    }

    [Fact]
    public void DiscardLegacyTruncatedClips_RemovesLegacyGenerationsAndFiles_KeepsShortAndHashedLines()
    {
        var seeded = SeedLegacyCache();
        var updates = 0;
        _sut.VoiceClipUpdated += () => updates++;

        var discarded = _sut.DiscardLegacyTruncatedClips();

        Assert.Equal(3, discarded);
        Assert.Equal(1, updates);
        Assert.All(seeded.Discarded, path => Assert.False(File.Exists(path), path));
        Assert.True(File.Exists(seeded.ShortFile));
        Assert.True(File.Exists(seeded.HashedFile));
        Assert.Equal(new[] { seeded.HashedFile, seeded.ShortFile }.Order(),
            _db.GetGenerationSavePaths().Order());
        using var ctx = FreshContext();
        var longRow = ctx.VoiceClips.AsNoTracking().Single(c => c.Id == seeded.LongLine.Id);
        Assert.Equal("", longRow.SavePath);
        Assert.False(longRow.SavedToDisk);
        var shortRow = ctx.VoiceClips.AsNoTracking().Single(c => c.Id == seeded.ShortLine.Id);
        Assert.Equal(seeded.ShortFile, shortRow.SavePath);
        Assert.True(shortRow.SavedToDisk);
        Assert.Equal(0, _sut.CountLegacyTruncatedClips());
    }

    [Fact]
    public void DiscardLegacyTruncatedClips_FileNamedByARowWrittenMeanwhile_StaysWithThatRow()
    {
        var text = Letters("estinien", 130);
        var legacyClip = Clip("Estinien", "Male_Elezen.wav", text);
        var path = Wav(LegacyStem(text));
        _db.LogVoiceClipGeneration(legacyClip.Id, 0, "", path, "Male_Elezen.wav");
        var importedClip = Clip("Aymeric", "Male_Elezen.wav", "Imported line.");
        // An import lands while the discard stops playback: its row is not part of the discard.
        _playback.Setup(p => p.ClearQueue(TextSource.VoiceTest))
            .Callback(() => _db.LogVoiceClipGeneration(importedClip.Id, 0, "", path, "Male_Elezen.wav"));

        var discarded = _sut.DiscardLegacyTruncatedClips();

        Assert.Equal(1, discarded);
        Assert.True(File.Exists(path));
        Assert.Null(_db.GetVoiceClipGeneration(legacyClip.Id, 0));
        Assert.Equal(path, _db.GetVoiceClipGeneration(importedClip.Id, 0)!.SavePath);
    }

    [Fact]
    public void DiscardLegacyTruncatedClips_NothingLegacy_ReturnsZeroWithoutUpdate()
    {
        var text = Letters("alisaie", 60);
        var path = Wav(AudioFileName.Stem(text));
        _db.LogVoiceClipGeneration(Clip("Alisaie", "Female_Elezen.wav", text).Id, 0, "", path, "Female_Elezen.wav");
        var updates = 0;
        _sut.VoiceClipUpdated += () => updates++;

        Assert.Equal(0, _sut.DiscardLegacyTruncatedClips());

        Assert.Equal(0, updates);
        Assert.True(File.Exists(path));
    }
}
