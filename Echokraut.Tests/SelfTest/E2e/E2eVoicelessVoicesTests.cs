using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Voice rows in a real in-memory database, compared as one line of all columns per voice.</summary>
internal sealed class VoiceRows : IDisposable
{
    public const string First = "Male_Hyur_NPC1.wav";
    public const string Second = "Female_Elezen_NPC2.wav";
    public const string Narrator = "Narrator.wav";
    public const string Off = "Male_Lalafell_NPC3.wav";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    public readonly DatabaseService Db;
    public readonly NpcDataService NpcData;
    public readonly E2eVoicelessVoices Voices;

    public VoiceRows()
    {
        _connection.Open();
        var log = new Mock<ILogService>().Object;
        Db = new DatabaseService(log, new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options));
        var json = new Mock<IJsonDataService>();
        json.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());
        NpcData = new NpcDataService(log, Db, json.Object);
        Voices = new E2eVoicelessVoices(Db, NpcData);
    }

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
    }

    public void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public static void Add(IDatabaseService db, string key, bool enabled = true) =>
        db.UpsertVoice(new VoiceEntity { BackendVoice = key, VoiceName = key, IsEnabled = enabled });

    /// <summary>Three enabled voices (one flagged as default) and a disabled one, each with other values.</summary>
    public static List<string> Seed(IDatabaseService db)
    {
        db.UpsertVoice(new VoiceEntity
        {
            BackendVoice = First, VoiceName = "Hyur", UseAsRandom = true, IsElderVoice = true, Volume = 0.7f, Note = "deep",
            AllowedGenders = [new() { Gender = (int)Genders.Male }],
            AllowedRaces = [new() { Race = (int)NpcRaces.Hyur }, new() { Race = (int)NpcRaces.Roegadyn }],
        });
        db.UpsertVoice(new VoiceEntity
        {
            BackendVoice = Second, VoiceName = "Elezen", IsAdultVoice = false, IsChildVoice = true, Volume = 1.3f,
            AllowedGenders = [new() { Gender = (int)Genders.Female }, new() { Gender = (int)Genders.Male }],
            AllowedRaces = [new() { Race = (int)NpcRaces.Elezen }],
        });
        db.UpsertVoice(new VoiceEntity { BackendVoice = Narrator, VoiceName = "Narrator", IsDefault = true });
        db.UpsertVoice(new VoiceEntity { BackendVoice = Off, VoiceName = "Lalafell", IsEnabled = false, UseAsRandom = true, Note = "off" });
        return Of(db);
    }

    public static List<string> Of(IDatabaseService db) => db.GetVoices().OrderBy(v => v.BackendVoice, StringComparer.Ordinal).Select(v =>
        string.Create(CultureInfo.InvariantCulture, $"{v.Id}|{v.BackendVoice}|{v.VoiceName}|{v.IsDefault}|{v.IsEnabled}|{v.UseAsRandom}|{v.IsAdultVoice}|{v.IsChildVoice}|{v.IsElderVoice}|{v.Volume}|{v.Note}|") +
        string.Join(",", v.AllowedGenders.Select(g => g.Gender).Order()) + "|" + string.Join(",", v.AllowedRaces.Select(r => r.Race).Order())).ToList();
}

public sealed class E2eVoicelessVoicesTests : IDisposable
{
    private readonly VoiceRows _rows = new();
    private readonly E2eState _state = E2eStateStoreTests.State();
    private readonly E2eContext _ctx;
    private Action _onSave = () => { };

    public E2eVoicelessVoicesTests()
    {
        _state.ConfigIsE2e = true;
        _ctx = new E2eContext(_state, () => _onSave(), _ => { });
    }

    public void Dispose() => _rows.Dispose();

    private List<string> Enabled() => _rows.Db.GetVoices().Where(v => v.IsEnabled).Select(v => v.BackendVoice).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void MuteAndRestore_ChangeOnlyIsEnabled_AndOnlyOfTheVoicesThatWereEnabled()
    {
        var before = VoiceRows.Seed(_rows.Db);

        Assert.Equal(3, _rows.Voices.Mute(_ctx));

        // Column 5 is IsEnabled; everything else must be as before.
        Assert.Equal(before.Select(r => string.Join('|', r.Split('|').Select((c, i) => i == 4 ? "False" : c))), VoiceRows.Of(_rows.Db));

        var restored = _rows.Voices.Restore(_ctx)!;

        Assert.Equal(3, restored.Enabled);
        Assert.Empty(restored.Problems);
        Assert.Equal(before, VoiceRows.Of(_rows.Db));
        Assert.Empty(_state.Marks);
    }

    [Fact]
    public void Mute_SavesTheMarkBeforeTheFirstVoiceChanges()
    {
        var before = VoiceRows.Seed(_rows.Db);
        var atSave = new List<(bool Marked, bool Unchanged)>();
        _onSave = () => atSave.Add((_state.Marks.ContainsKey(E2eVoicelessVoices.Mark), before.SequenceEqual(VoiceRows.Of(_rows.Db))));

        _rows.Voices.Mute(_ctx);

        Assert.Equal([(true, true)], atSave);
    }

    [Fact]
    public void MuteAndRestore_ReachTheVoiceListsOfMappedCharacters()
    {
        VoiceRows.Seed(_rows.Db);
        _rows.NpcData.GetAddCharacterMapData(new NpcMapData(ObjectKind.EventNpc)
        {
            Name = "Alphinaud", Race = NpcRaces.Elezen, Gender = Genders.Male, Language = ClientLanguage.English,
        }, new EKEventId(0, TextSource.AddonTalk), new Mock<IBackendService>().Object);
        int EnabledForNpc() => _rows.NpcData.MappedNpcs.Single().Voices.Count(v => v.IsEnabled);

        _rows.Voices.Mute(_ctx);
        Assert.Equal(0, EnabledForNpc());

        _rows.Voices.Restore(_ctx);
        Assert.Equal(3, EnabledForNpc());
    }

    [Fact]
    public void Restore_WithoutAMark_WritesNothing()
    {
        VoiceRows.Seed(_rows.Db);
        var revision = _rows.Db.VoicesRevision;
        var saves = 0;
        _onSave = () => saves++;

        Assert.Null(_rows.Voices.Restore(_ctx));

        Assert.Equal((revision, 0), (_rows.Db.VoicesRevision, saves));
    }

    [Fact]
    public void Mute_BreaksHalfway_RestoreStillBringsEveryVoiceBack()
    {
        var before = VoiceRows.Seed(_rows.Db);
        _rows.Execute($"CREATE TRIGGER no_mute BEFORE UPDATE ON voices WHEN NEW.backend_voice = '{VoiceRows.Second}' AND NEW.is_enabled = 0 BEGIN SELECT RAISE(ABORT, 'refused'); END");

        Assert.ThrowsAny<Exception>(() => _rows.Voices.Mute(_ctx));
        Assert.NotEqual(before, VoiceRows.Of(_rows.Db));

        Assert.Empty(_rows.Voices.Restore(_ctx)!.Problems);
        Assert.Equal(before, VoiceRows.Of(_rows.Db));
        Assert.Empty(_state.Marks);
    }

    [Fact]
    public void Restore_OneVoiceRefuses_TheOthersComeBack_AndTheMarkKeepsItForTheNextTry()
    {
        var before = VoiceRows.Seed(_rows.Db);
        _rows.Voices.Mute(_ctx);
        _rows.Execute($"CREATE TRIGGER no_enable BEFORE UPDATE ON voices WHEN NEW.backend_voice = '{VoiceRows.First}' AND NEW.is_enabled = 1 BEGIN SELECT RAISE(ABORT, 'refused'); END");

        var first = _rows.Voices.Restore(_ctx)!;

        Assert.Equal(2, first.Enabled);
        Assert.StartsWith($"{VoiceRows.First} is still disabled", Assert.Single(first.Problems));
        Assert.Equal([VoiceRows.Second, VoiceRows.Narrator], Enabled());

        _rows.Execute("DROP TRIGGER no_enable");
        var second = _rows.Voices.Restore(_ctx)!;

        Assert.Equal(1, second.Enabled);
        Assert.Empty(second.Problems);
        Assert.Equal(before, VoiceRows.Of(_rows.Db));
        Assert.Empty(_state.Marks);
    }

    [Fact]
    public void Restore_NamesAVoiceThatIsGone_AndLeavesANewOneAlone()
    {
        VoiceRows.Seed(_rows.Db);
        _rows.Voices.Mute(_ctx);
        _rows.Db.DeleteVoice(VoiceRows.Second);
        VoiceRows.Add(_rows.Db, "New.wav", enabled: false);

        var restored = _rows.Voices.Restore(_ctx)!;

        Assert.Equal([$"{VoiceRows.Second} is gone"], restored.Problems);
        Assert.Equal(2, restored.Enabled);
        Assert.Equal([VoiceRows.First, VoiceRows.Narrator], Enabled());
        Assert.Empty(_state.Marks);
    }

    [Fact]
    public void MuteAgain_BeforeARestore_KeepsTheFirstRecord()
    {
        var before = VoiceRows.Seed(_rows.Db);
        _rows.Voices.Mute(_ctx);

        _rows.Voices.Mute(_ctx);

        Assert.Equal(3, _rows.Voices.Restore(_ctx)!.Enabled);
        Assert.Equal(before, VoiceRows.Of(_rows.Db));
    }

    [Fact]
    public void Mute_OnARealConfig_IsRefused_AndTouchesNothing()
    {
        var before = VoiceRows.Seed(_rows.Db);
        _state.ConfigIsE2e = false;

        Assert.Throws<InvalidOperationException>(() => _rows.Voices.Mute(_ctx));

        Assert.Equal(before, VoiceRows.Of(_rows.Db));
        Assert.Empty(_state.Marks);
    }
}
