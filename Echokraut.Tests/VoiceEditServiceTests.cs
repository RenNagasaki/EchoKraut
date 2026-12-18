using System;
using System.Collections.Generic;
using System.Linq;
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

/// <summary>Real voice storage for tests: <see cref="NpcDataService"/> on an in-memory SQLite <see cref="DatabaseService"/>.</summary>
internal sealed class InMemoryVoiceStore : IDisposable
{
    private readonly SqliteConnection _connection;
    public Mock<ILogService> Log { get; } = new();
    public DatabaseService Db { get; }
    public NpcDataService NpcData { get; }

    public InMemoryVoiceStore()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        Db = new DatabaseService(Log.Object,
            new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options));
        var jsonData = new Mock<IJsonDataService>();
        jsonData.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());
        NpcData = new NpcDataService(Log.Object, Db, jsonData.Object);
    }

    public EchokrautVoice Add(string key, Action<EchokrautVoice>? init = null)
    {
        var voice = new EchokrautVoice { BackendVoice = key, voiceName = key };
        init?.Invoke(voice);
        NpcData.SaveVoice(voice);
        return voice;
    }

    public EchokrautVoice Fresh(string key) => NpcData.GetEchokrautVoices().Single(v => v.BackendVoice == key);

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
    }
}

public sealed class VoiceEditServiceTests : IDisposable
{
    private const string Key = "Male_Hyur_Alphinaud";

    private readonly InMemoryVoiceStore _store = new();
    private readonly Configuration _config = new();
    private readonly VoiceEditService _sut;
    private readonly List<string> _changed = new();

    public VoiceEditServiceTests()
    {
        _store.Add(Key, v =>
        {
            v.UseAsRandom = true;
            v.AllowedGenders = [Genders.Male];
            v.AllowedRaces = [NpcRaces.Hyur];
            v.Note = "old";
        });
        _sut = new VoiceEditService(_store.Log.Object, _store.NpcData, _config);
        _sut.VoiceChanged += _changed.Add;
    }

    public void Dispose() => _store.Dispose();

    private EchokrautVoice Fresh() => _store.Fresh(Key);

    private VoiceEntity Stored() => _store.Db.GetVoiceByKey(Key)!;

    [Fact]
    public void LostWrite_EditOnAGetEchokrautVoicesCopyPlusConfigSave_IsNotStored()
    {
        var copy = _store.NpcData.GetEchokrautVoices().Single(v => v.BackendVoice == Key);
        copy.IsEnabled = false;
        _config.Save();

        Assert.True(Fresh().IsEnabled);
    }

    [Fact]
    public void LostWrite_SameEditThroughTheService_IsReadBack()
    {
        Assert.True(_sut.SetEnabled(Key, false));

        Assert.False(Fresh().IsEnabled);
        Assert.False(Stored().IsEnabled);
    }

    [Fact]
    public void SetUseAsRandom_StoredAndReadBack()
    {
        Assert.True(_sut.SetUseAsRandom(Key, false));

        Assert.False(Fresh().UseAsRandom);
        Assert.False(Stored().UseAsRandom);
    }

    [Theory]
    [InlineData(BodyType.Adult, false)]
    [InlineData(BodyType.Child, true)]
    [InlineData(BodyType.Elder, true)]
    public void SetBodyType_StoresOnlyThatFlag(BodyType bodyType, bool value)
    {
        Assert.True(_sut.SetBodyType(Key, bodyType, value));

        var fresh = Fresh();
        var stored = Stored();
        Assert.Equal(
            (bodyType == BodyType.Adult ? value : true, bodyType == BodyType.Child && value, bodyType == BodyType.Elder && value),
            (fresh.IsAdultVoice, fresh.IsChildVoice, fresh.IsElderVoice));
        Assert.Equal((fresh.IsAdultVoice, fresh.IsChildVoice, fresh.IsElderVoice),
            (stored.IsAdultVoice, stored.IsChildVoice, stored.IsElderVoice));
    }

    [Fact]
    public void SetBodyType_Unknown_ChangesNothing()
    {
        var revision = _store.NpcData.VoicesRevision;

        Assert.False(_sut.SetBodyType(Key, BodyType.Unknown, false));

        Assert.Equal(revision, _store.NpcData.VoicesRevision);
    }

    [Theory]
    [InlineData(1.5f, 1.5f)]
    [InlineData(2.5f, 2.0f)]
    [InlineData(-1f, 0f)]
    public void SetVolume_ClampedToZeroToTwo(float volume, float expected)
    {
        Assert.True(_sut.SetVolume(Key, volume));

        Assert.Equal(expected, Fresh().Volume);
        Assert.Equal(expected, Stored().Volume);
    }

    [Fact]
    public void SetNote_CutAt80Characters()
    {
        var note = new string('x', 79) + "yz";

        Assert.True(_sut.SetNote(Key, note));

        Assert.Equal(new string('x', 79) + "y", Fresh().Note);
        Assert.Equal(80, Stored().Note.Length);
    }

    [Fact]
    public void SetNote_Null_StoresEmpty()
    {
        Assert.True(_sut.SetNote(Key, null!));

        Assert.Equal("", Fresh().Note);
    }

    [Fact]
    public void RealChange_BumpsVoicesRevisionOnce_AndRaisesVoiceChangedOnceWithTheKey()
    {
        var revision = _store.NpcData.VoicesRevision;

        _sut.SetNote(Key, "new");

        Assert.Equal(revision + 1, _store.NpcData.VoicesRevision);
        Assert.Equal([Key], _changed);
    }

    [Fact]
    public void NoOp_WritesNothing_NoEvent()
    {
        var revision = _store.NpcData.VoicesRevision;

        Assert.False(_sut.SetNote(Key, "old"));
        Assert.False(_sut.SetEnabled(Key, true));
        Assert.False(_sut.SetVolume(Key, 1.0004f));
        Assert.False(_sut.SetGenderAllowed(Key, Genders.Male, true));
        Assert.False(_sut.SetRaceAllowed(Key, NpcRaces.Elezen, false));

        Assert.Equal(revision, _store.NpcData.VoicesRevision);
        Assert.Empty(_changed);
    }

    [Fact]
    public void UnknownKey_ReturnsFalse_NoEvent()
    {
        Assert.False(_sut.SetEnabled("Female_Elezen_Gone", false));
        Assert.False(_sut.SetNarrator("Female_Elezen_Gone", true));
        Assert.False(_sut.ResetRaces("Female_Elezen_Gone"));

        Assert.Equal("", _config.NarratorVoice);
        Assert.Empty(_changed);
    }

    [Fact]
    public void Key_IsMatchedIgnoringCase()
    {
        Assert.True(_sut.SetEnabled("male_hyur_alphinaud", false));

        Assert.False(Fresh().IsEnabled);
        Assert.Equal([Key], _changed);
    }

    [Fact]
    public void SetNarrator_TickSetsTheKey_UntickClearsIt_NoDatabaseWrite()
    {
        var revision = _store.NpcData.VoicesRevision;

        Assert.True(_sut.SetNarrator(Key, true));
        Assert.Equal(Key, _config.NarratorVoice);

        Assert.True(_sut.SetNarrator(Key, false));
        Assert.Equal("", _config.NarratorVoice);

        Assert.Equal(revision, _store.NpcData.VoicesRevision);
        Assert.Equal([Key, Key], _changed);
    }

    [Fact]
    public void SetNarrator_UntickOfANonNarratorVoice_LeavesTheNarrator()
    {
        _store.Add("Female_Elezen_Ysayle");
        _config.NarratorVoice = "Female_Elezen_Ysayle";

        Assert.False(_sut.SetNarrator(Key, false));

        Assert.Equal("Female_Elezen_Ysayle", _config.NarratorVoice);
        Assert.Empty(_changed);
    }

    [Fact]
    public void SetGenderAllowed_AddsAndRemovesWithoutDuplicates()
    {
        Assert.True(_sut.SetGenderAllowed(Key, Genders.Female, true));
        Assert.False(_sut.SetGenderAllowed(Key, Genders.Female, true));
        Assert.Equal([Genders.Male, Genders.Female], Fresh().AllowedGenders.Order());

        Assert.True(_sut.SetGenderAllowed(Key, Genders.Male, false));
        Assert.Equal([Genders.Female], Fresh().AllowedGenders);
        Assert.Equal([(int)Genders.Female], Stored().AllowedGenders.Select(g => g.Gender));
    }

    [Fact]
    public void SetRaceAllowed_AddsAndRemovesWithoutDuplicates()
    {
        Assert.True(_sut.SetRaceAllowed(Key, NpcRaces.Elezen, true));
        Assert.False(_sut.SetRaceAllowed(Key, NpcRaces.Elezen, true));
        Assert.Equal([NpcRaces.Hyur, NpcRaces.Elezen], Fresh().AllowedRaces.Order());

        Assert.True(_sut.SetRaceAllowed(Key, NpcRaces.Hyur, false));
        Assert.Equal([NpcRaces.Elezen], Fresh().AllowedRaces);
    }

    [Fact]
    public void SetAllRaces_TrueIsExactlyTheRaceList_FalseIsNone()
    {
        var outside = (NpcRaces)999;
        _sut.SetRaceAllowed(Key, outside, true);

        Assert.True(_sut.SetAllRaces(Key, true));
        Assert.Equal(Constants.RACELIST.Order(), Fresh().AllowedRaces.Order());

        Assert.True(_sut.SetAllRaces(Key, false));
        Assert.Empty(Fresh().AllowedRaces);
        Assert.Empty(Stored().AllowedRaces);
    }

    [Fact]
    public void ResetRaces_StoresWhatReSetVoiceRacesComputes()
    {
        const string childKey = "Female_Hyur-Child_Name";
        _store.Add(childKey, v => v.AllowedRaces = [NpcRaces.Elezen, NpcRaces.Viera]);

        Assert.True(_sut.ResetRaces(childKey));

        var fresh = _store.Fresh(childKey);
        Assert.Equal([NpcRaces.Hyur], fresh.AllowedRaces);
        Assert.Equal((false, true, false), (fresh.IsAdultVoice, fresh.IsChildVoice, fresh.IsElderVoice));
        Assert.Equal([childKey], _changed);
    }

    [Fact]
    public void ResetRaces_AlreadyMatchingTheFileName_ChangesNothing()
    {
        Assert.False(_sut.ResetRaces(Key));
        Assert.Empty(_changed);
    }

    [Fact]
    public void ResetGenders_StoresWhatReSetVoiceGendersComputes()
    {
        const string femaleKey = "Female_Elezen_Ysayle";
        _store.Add(femaleKey, v => v.AllowedGenders = [Genders.Male, Genders.None]);

        Assert.True(_sut.ResetGenders(femaleKey));

        Assert.Equal([Genders.Female], _store.Fresh(femaleKey).AllowedGenders);
        Assert.False(_sut.ResetGenders(femaleKey));
    }

    [Fact]
    public void Setter_RefreshesTheVoiceListOfMappedCharacters()
    {
        var npc = new NpcMapData(Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc)
        {
            Name = "Alphinaud", Race = NpcRaces.Elezen, RaceStr = "Elezen", Gender = Genders.Male,
            Language = Dalamud.Game.ClientLanguage.English, voice = Key,
        };
        _store.NpcData.SaveCharacter(npc);
        _store.NpcData.RefreshSelectables(_store.NpcData.GetEchokrautVoices());

        _sut.SetEnabled(Key, false);

        Assert.False(_store.NpcData.MappedNpcs.Single(n => n.Name == "Alphinaud").Voice!.IsEnabled);
    }
}
