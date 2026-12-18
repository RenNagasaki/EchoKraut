using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Services;
using Echotools.Logging.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// Immediate edits of the Characters page: each setter stores on the canonical mapped entry and in the
/// real in-memory DB, keeps NPC Edit's override rule and writes nothing when nothing changes.
/// </summary>
public sealed class CharacterEditServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DatabaseService _db;
    private readonly NpcDataService _npcData;
    private readonly CharacterEditService _sut;

    public CharacterEditServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var log = new Mock<ILogService>();
        _db = new DatabaseService(log.Object,
            new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options));
        var jsonData = new Mock<IJsonDataService>();
        jsonData.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());
        _npcData = new NpcDataService(log.Object, _db, jsonData.Object);
        _sut = new CharacterEditService(_npcData, log.Object);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private NpcMapData Map(string name, bool player = false)
    {
        var npc = new NpcMapData(player ? ObjectKind.Pc : ObjectKind.EventNpc)
        {
            Name = name, Race = NpcRaces.Elezen, RaceStr = "Elezen", Gender = Genders.Male,
            Language = ClientLanguage.English, voice = "Male_Elezen_Old.wav",
        };
        _npcData.SaveCharacter(npc);
        return npc;
    }

    private CharacterEntity Stored(NpcMapData npc)
        => _db.FindCharacter(npc.Name, npc.Gender, npc.Race, (int)npc.Language)!;

    private CharacterRow Row(NpcMapData npc) => new(Stored(npc).Id, npc.Name, npc.Gender, npc.Race, npc.Language,
        "", 0, 0, npc.ObjectKind == ObjectKind.Pc);

    private NpcMapData Canonical(string name) => _npcData.MappedNpcs.Single(n => n.Name == name);

    [Fact]
    public void SetVoice_StoresTheKeyOnTheEntryAndInTheDatabase()
    {
        var npc = Map("Alphinaud");

        var result = _sut.SetVoice(Row(npc), "Male_Elezen_Young.wav");

        Assert.Same(Canonical("Alphinaud"), result);
        Assert.Equal("Male_Elezen_Young.wav", result!.voice);
        Assert.Equal("Male_Elezen_Young.wav", Stored(npc).VoiceKey);
    }

    [Fact]
    public void SetEnabled_StoresTheNpcContext()
    {
        var npc = Map("Alphinaud");

        var result = _sut.SetEnabled(Row(npc), false);

        Assert.False(result!.IsEnabled);
        Assert.False(_db.GetContext(Stored(npc).Id, "npc")!.IsEnabled);
    }

    [Fact]
    public void SetVolume_ForAPlayer_StoresThePlayerContext()
    {
        var player = Map("Test Player", player: true);

        var result = _sut.SetVolume(Row(player), 1.5f);

        Assert.Same(_npcData.MappedPlayers.Single(), result);
        Assert.Equal(1.5f, result!.Volume);
        Assert.Equal(1.5f, _db.GetContext(Stored(player).Id, "player")!.Volume);
    }

    [Fact]
    public void SetIdentity_DifferentFromTheGame_StoresOverridesAndKeepsTheGameKey()
    {
        var npc = Map("Alphinaud");

        var result = _sut.SetIdentity(Row(npc), NpcRaces.Hyur, Genders.Female);

        Assert.Equal((Genders.Female, NpcRaces.Hyur), (result!.GenderOverride, result.RaceOverride));
        Assert.Equal((Genders.Male, NpcRaces.Elezen), (result.Gender, result.Race));
        var stored = Stored(npc);
        Assert.Equal(((int?)Genders.Female, (int?)NpcRaces.Hyur), (stored.GenderOverride, stored.RaceOverride));
    }

    [Fact]
    public void SetIdentity_GameValue_ClearsThatOverrideOnly()
    {
        var npc = Map("Alphinaud");
        _sut.SetIdentity(Row(npc), NpcRaces.Hyur, Genders.Female);

        var result = _sut.SetIdentity(Row(npc), NpcRaces.Elezen, Genders.Female);

        Assert.Equal((Genders.Female, (NpcRaces?)null), (result!.GenderOverride, result.RaceOverride));
        var stored = Stored(npc);
        Assert.Equal(((int?)Genders.Female, (int?)null), (stored.GenderOverride, stored.RaceOverride));
    }

    [Fact]
    public void UnchangedValues_WriteNothing()
    {
        var npc = Map("Alphinaud");
        var id = Stored(npc).Id;
        _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alphinaud", Race = (int)NpcRaces.Elezen, RaceStr = "Elezen", Gender = (int)Genders.Male,
            Language = (int)ClientLanguage.English, VoiceKey = "Written.By.Someone.Else.wav",
            ObjectKind = (int)ObjectKind.EventNpc,
        });
        _db.SetIdentityOverride(id, (int)Genders.Female, null);
        _db.UpsertContext(id, "npc", false, 0.25f);

        var row = Row(npc);
        var results = new[]
        {
            _sut.SetVoice(row, "Male_Elezen_Old.wav"),
            _sut.SetEnabled(row, true),
            _sut.SetVolume(row, 1.0004f),
            _sut.SetIdentity(row, NpcRaces.Elezen, Genders.Male),
        };

        Assert.All(results, r => Assert.Same(Canonical("Alphinaud"), r));
        var stored = Stored(npc);
        Assert.Equal(("Written.By.Someone.Else.wav", (int?)Genders.Female), (stored.VoiceKey, stored.GenderOverride));
        var context = _db.GetContext(id, "npc")!;
        Assert.Equal((false, 0.25f), (context.IsEnabled, context.Volume));
    }

    [Fact]
    public void AfterTheMappedListsWereReloaded_TheNewCanonicalEntryIsUpdated()
    {
        var npc = Map("Alphinaud");
        var row = Row(npc);
        var harvested = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Thancred", Race = (int)NpcRaces.Hyur, RaceStr = "Hyur", Gender = (int)Genders.Male,
            Language = (int)ClientLanguage.English, ObjectKind = (int)ObjectKind.EventNpc,
        });
        _db.UpsertContext(harvested.Id, "npc", true, 1f);
        _db.NotifyVoiceClipLogged();
        Assert.NotSame(npc, Canonical("Alphinaud"));

        var result = _sut.SetVoice(row, "Male_Elezen_Young.wav");

        Assert.Same(Canonical("Alphinaud"), result);
        Assert.Equal("Male_Elezen_Young.wav", result!.voice);
        Assert.Equal("Male_Elezen_Old.wav", npc.voice);
        Assert.Equal("Male_Elezen_Young.wav", Stored(npc).VoiceKey);
    }

    [Fact]
    public void RemovedCharacter_ReturnsNull_AndWritesNothing()
    {
        var npc = Map("Alphinaud");
        var row = Row(npc);
        _npcData.RemoveCharacter(npc);

        Assert.Null(_sut.SetVoice(row, "Male_Elezen_Young.wav"));
        Assert.Null(_sut.SetEnabled(row, false));
        Assert.Null(_sut.SetVolume(row, 0.5f));
        Assert.Null(_sut.SetIdentity(row, NpcRaces.Hyur, Genders.Female));
        Assert.Null(_db.FindCharacter("Alphinaud", Genders.Male, NpcRaces.Elezen, (int)ClientLanguage.English));
        Assert.Empty(_npcData.MappedNpcs);
    }

    [Fact]
    public void RowOfTheOtherKind_DoesNotTouchTheEntry()
    {
        var npc = Map("Alphinaud");

        var result = _sut.SetVoice(Row(npc) with { IsPlayer = true }, "Male_Elezen_Young.wav");

        Assert.Null(result);
        Assert.Equal("Male_Elezen_Old.wav", Stored(npc).VoiceKey);
    }
}
