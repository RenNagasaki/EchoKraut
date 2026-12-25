using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echotools.Logging.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public class DatabaseServiceTests : IDisposable
{
    private readonly DatabaseService _db;
    private readonly EchokrautDbContext _context;
    private readonly SqliteConnection _connection;

    public DatabaseServiceTests()
    {
        // In-memory SQLite (not the EF InMemory provider) so SQLite-only constructs we use
        // in production — EF.Functions.Collate, COLLATE NOCASE indexes, schema migrations
        // via raw SQL — actually exercise.
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<EchokrautDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new EchokrautDbContext(options);
        var mockLog = new Mock<ILogService>();
        _db = new DatabaseService(mockLog.Object, _context);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    // ── Character CRUD ──────────────────────────────────────

    [Fact]
    public void UpsertCharacter_InsertsNew()
    {
        var character = new CharacterEntity
        {
            Name = "Thancred",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male,
            BodyType = (int)BodyType.Adult,
            VoiceKey = "voice_male_01"
        };

        var result = _db.UpsertCharacter(character);
        Assert.True(result.Id > 0);
        Assert.Equal("Thancred", result.Name);
    }

    [Fact]
    public void UpsertCharacter_UpdatesExisting()
    {
        var character = new CharacterEntity
        {
            Name = "Thancred",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male,
            VoiceKey = "voice_01"
        };
        _db.UpsertCharacter(character);

        var updated = new CharacterEntity
        {
            Name = "Thancred",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male,
            VoiceKey = "voice_02"
        };
        _db.UpsertCharacter(updated);

        var found = _db.FindCharacter("Thancred", Genders.Male, NpcRaces.Hyur, language: 1);
        Assert.NotNull(found);
        Assert.Equal("voice_02", found!.VoiceKey);
    }

    [Fact]
    public void FindCharacter_ReturnsNullWhenNotFound()
    {
        Assert.Null(_db.FindCharacter("Nobody", Genders.Male, NpcRaces.Hyur, language: 1));
    }

    [Fact]
    public void FindCharacter_IsCaseInsensitive()
    {
        // Production scenario: harvest writes "stille Druidin" (lowercase from German [a]→"e"
        // adjective resolution), runtime later looks up by ObjectTable's "Stille Druidin".
        // Both must resolve to the same row — that's the COLLATE NOCASE contract.
        _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Stille Druidin",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Female,
            Language = 2,
        });

        var lower = _db.FindCharacter("stille Druidin", Genders.Female, NpcRaces.Elezen, language: 2);
        var upper = _db.FindCharacter("Stille Druidin", Genders.Female, NpcRaces.Elezen, language: 2);
        var mixed = _db.FindCharacter("STILLE druidin", Genders.Female, NpcRaces.Elezen, language: 2);

        Assert.NotNull(lower);
        Assert.NotNull(upper);
        Assert.NotNull(mixed);
        Assert.Equal(lower!.Id, upper!.Id);
        Assert.Equal(lower.Id, mixed!.Id);
    }

    [Fact]
    public void UpsertCharacter_MergesCaseDifferentNames()
    {
        // Two writers with different casings hit the same row; the second write must
        // update the existing row, not insert a new one.
        var first = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Stille Druidin",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Female,
            Language = 2,
            VoiceKey = "voice_a",
        });
        var second = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "stille Druidin",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Female,
            Language = 2,
            VoiceKey = "voice_b",
        });

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("voice_b", second.VoiceKey);
    }

    [Fact]
    public void DeleteCharacter_RemovesCharacter()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Temp",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Female,
            VoiceKey = ""
        });

        _db.DeleteCharacter(character.Id);
        Assert.Null(_db.FindCharacter("Temp", Genders.Female, NpcRaces.Elezen, language: 1));
    }

    // ── Character Contexts ──────────────────────────────────

    [Fact]
    public void UpsertContext_CreatesAndUpdates()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Test",
            Race = (int)NpcRaces.Miqote,
            Gender = (int)Genders.Female
        });

        var ctx = _db.UpsertContext(character.Id, "npc", true, 0.8f);
        Assert.True(ctx.IsEnabled);
        Assert.Equal(0.8f, ctx.Volume);

        _db.UpsertContext(character.Id, "npc", false, 0.5f);
        var updated = _db.GetContext(character.Id, "npc");
        Assert.NotNull(updated);
        Assert.False(updated!.IsEnabled);
        Assert.Equal(0.5f, updated.Volume);
    }

    [Fact]
    public void EnsureContext_CreatesWithDefaultsAndPreservesExisting()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "PreserveTest",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Female,
        });

        // First call creates the row with defaults.
        var created = _db.EnsureContext(character.Id, "npc");
        Assert.True(created.IsEnabled);
        Assert.Equal(1.0f, created.Volume);

        // User mutates settings via the UI path.
        _db.UpsertContext(character.Id, "npc", false, 0.25f);

        // Subsequent EnsureContext (e.g. a re-harvest) must NOT stomp the user's values.
        var preserved = _db.EnsureContext(character.Id, "npc");
        Assert.False(preserved.IsEnabled);
        Assert.Equal(0.25f, preserved.Volume);

        var fromDb = _db.GetContext(character.Id, "npc");
        Assert.NotNull(fromDb);
        Assert.False(fromDb!.IsEnabled);
        Assert.Equal(0.25f, fromDb.Volume);
    }

    // ── Character Instances ─────────────────────────────────

    [Fact]
    public void GetOrCreateInstance_CreatesNew()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Guard",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male
        });

        var instance = _db.GetOrCreateInstance(character.Id, 1006004);
        Assert.Equal(1006004L, instance.NpcBaseId);
        Assert.False(instance.IsMuted);
    }

    [Fact]
    public void MuteUnmuteInstance_Works()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Guard",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male
        });
        _db.GetOrCreateInstance(character.Id, 1006004);

        _db.MuteInstance(1006004);
        Assert.Contains((uint)1006004, _db.GetMutedBaseIds());

        _db.UnmuteInstance(1006004);
        Assert.DoesNotContain((uint)1006004, _db.GetMutedBaseIds());
    }

    [Fact]
    public void ClearInstanceMutes_ClearsAll()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Guard",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male
        });
        _db.GetOrCreateInstance(character.Id, 100);
        _db.GetOrCreateInstance(character.Id, 200);
        _db.MuteInstance(100);
        _db.MuteInstance(200);

        _db.ClearInstanceMutes();
        Assert.Empty(_db.GetMutedBaseIds());
    }

    // ── Voices ──────────────────────────────────────────────

    [Fact]
    public void UpsertVoice_InsertsWithJunctionTables()
    {
        var voice = new VoiceEntity
        {
            BackendVoice = "xtts_female_001",
            VoiceName = "Female_Hyur",
            IsEnabled = true,
            AllowedGenders = new List<VoiceAllowedGenderEntity>
            {
                new() { Gender = (int)Genders.Female }
            },
            AllowedRaces = new List<VoiceAllowedRaceEntity>
            {
                new() { Race = (int)NpcRaces.Hyur },
                new() { Race = (int)NpcRaces.Miqote }
            }
        };

        var result = _db.UpsertVoice(voice);
        Assert.True(result.Id > 0);

        var fetched = _db.GetVoiceByKey("xtts_female_001");
        Assert.NotNull(fetched);
        Assert.Single(fetched!.AllowedGenders);
        Assert.Equal(2, fetched.AllowedRaces.Count);
    }

    [Fact]
    public void DeleteVoice_RemovesVoice()
    {
        _db.UpsertVoice(new VoiceEntity { BackendVoice = "temp_voice", VoiceName = "Temp" });
        _db.DeleteVoice("temp_voice");
        Assert.Null(_db.GetVoiceByKey("temp_voice"));
    }

    // ── Phonetic Corrections ────────────────────────────────

    [Fact]
    public void PhoneticCorrection_CRUD()
    {
        _db.UpsertPhoneticCorrection("Miqo'te", "Mee-koh-teh");
        Assert.Single(_db.GetPhoneticCorrections());

        _db.UpsertPhoneticCorrection("Miqo'te", "Mee-ko-tay");
        Assert.Single(_db.GetPhoneticCorrections());
        Assert.Equal("Mee-ko-tay", _db.GetPhoneticCorrections()[0].CorrectedText);

        _db.DeletePhoneticCorrection("Miqo'te");
        Assert.Empty(_db.GetPhoneticCorrections());
    }

    [Fact]
    public void GetPhoneticCorrectionModels_StaysInSyncWithTheEntities()
    {
        // The live speech path reads the projected models for every spoken line, so the cache
        // behind them has to track every write — a stale projection would silently apply the
        // wrong pronunciation until the next plugin start.
        _db.UpsertPhoneticCorrection("Miqo'te", "Mee-koh-teh");

        var models = _db.GetPhoneticCorrectionModels();
        Assert.Single(models);
        Assert.Equal("Miqo'te", models[0].OriginalText);
        Assert.Equal("Mee-koh-teh", models[0].CorrectedText);

        _db.UpsertPhoneticCorrection("Miqo'te", "Mee-ko-tay");
        Assert.Equal("Mee-ko-tay", _db.GetPhoneticCorrectionModels()[0].CorrectedText);

        _db.DeletePhoneticCorrection("Miqo'te");
        Assert.Empty(_db.GetPhoneticCorrectionModels());
    }

    // ── Voice Clips ──────────────────────────────────────────

    [Fact]
    public void LogVoiceClip_InsertsAndQueries()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alphinaud",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Male
        });

        _db.LogVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id,
            NpcBaseId = 1001000,
            Timestamp = DateTime.UtcNow,
            TextSource = 2, // AddonTalk
            Language = 1,
            VoiceKey = "voice_01",
            OriginalText = "Hello, adventurer!",
            CleanedText = "Hello adventurer",
            BodyType = (int)BodyType.Adult
        });

        Assert.Equal(1, _db.GetVoiceClipCount());
        var voiceClips = _db.GetVoiceClips();
        Assert.Single(voiceClips);
        Assert.Equal("Hello, adventurer!", voiceClips[0].OriginalText);
        Assert.Equal("Alphinaud", voiceClips[0].Character?.Name);
    }

    [Fact]
    public void LogOrUpdateVoiceClip_ReturnsPersistedEntityWithId_OnInsert()
    {
        // Live path needs the Id back so AudioPlaybackService can later log a generation row.
        // Without this, live generations are invisible to the Voice Clip Manager.
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Y'shtola",
            Race = (int)NpcRaces.Miqote,
            Gender = (int)Genders.Female
        });

        var result = _db.LogOrUpdateVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id,
            NpcBaseId = 2002000,
            Timestamp = DateTime.UtcNow,
            TextSource = 2,
            Language = 1,
            OriginalText = "Stay your hand!",
            CleanedText = "Stay your hand"
        });

        Assert.NotNull(result);
        Assert.True(result.Id > 0);
        Assert.Equal("Stay your hand!", result.OriginalText);
    }

    [Fact]
    public void LogOrUpdateVoiceClip_ReturnsSameEntityWithId_OnUpdate()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Urianger",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Male
        });

        var first = _db.LogOrUpdateVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id,
            NpcBaseId = 3003000,
            Timestamp = DateTime.UtcNow,
            TextSource = 2,
            Language = 1,
            OriginalText = "By thy leave."
        });

        var second = _db.LogOrUpdateVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id,
            NpcBaseId = 3003000,
            Timestamp = DateTime.UtcNow,
            TextSource = 2,
            Language = 1,
            OriginalText = "By thy leave.",
            CleanedText = "By thy leave"
        });

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, _db.GetVoiceClipCount());
    }

    [Fact]
    public void LogOrUpdateVoiceClip_FollowedByLogGeneration_RoundTrips()
    {
        // Mirrors the live path: VoiceMessageProcessor logs the clip, AudioPlaybackService
        // later writes the audio file and logs the generation row using the returned Id.
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Estinien",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Male
        });

        var clip = _db.LogOrUpdateVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id,
            NpcBaseId = 4004000,
            Timestamp = DateTime.UtcNow,
            TextSource = 2,
            Language = 1,
            OriginalText = "The Azure Dragoon stands ready."
        });

        const long playerContentId = 0x1122334455667788L;
        const string playerName = "Test Player";
        const string savePath = "C:/audio/test.wav";

        _db.LogVoiceClipGeneration(clip.Id, playerContentId, playerName, savePath, voiceKey: "");

        var gen = _db.GetVoiceClipGeneration(clip.Id, playerContentId);
        Assert.NotNull(gen);
        Assert.Equal(savePath, gen!.SavePath);
        Assert.Equal(playerName, gen.PlayerName);
        Assert.Equal(0, gen.AliasGender);
    }

    [Fact]
    public void WipeAll_FiresDatabaseWipedEvent()
    {
        // BackendService subscribes to this event to re-discover voices from the running TTS
        // backend after a wipe. Without it, the voices table stays empty until the user
        // restarts the plugin.
        var wipedFired = false;
        _db.DatabaseWiped += () => wipedFired = true;

        _db.WipeAll();

        Assert.True(wipedFired);
    }

    // ── Speaker aliases ─────────────────────────────────────

    [Fact]
    public void UpsertSpeakerAlias_InsertsAndIsCaseInsensitive()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Y'shtola Rhul",
            Race = (int)NpcRaces.Miqote,
            Gender = (int)Genders.Female,
            Language = 2, // German
        });
        _db.UpsertSpeakerAlias(character.Id, 2, "Geheimnisvolle Dame");

        // Lookup uses case-insensitive normalized key.
        Assert.Equal(character.Id, _db.FindCharacterIdByAlias("geheimnisvolle dame", 2));
        Assert.Equal(character.Id, _db.FindCharacterIdByAlias("GEHEIMNISVOLLE DAME", 2));
        Assert.Equal(character.Id, _db.FindCharacterIdByAlias("  Geheimnisvolle Dame  ", 2));
    }

    [Fact]
    public void UpsertSpeakerAlias_DeduplicatesOnRepeatedCall()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Tataru Taru",
            Race = (int)NpcRaces.Lalafell,
            Gender = (int)Genders.Female,
            Language = 1,
        });
        _db.UpsertSpeakerAlias(character.Id, 1, "Energetic Lalafell");
        _db.UpsertSpeakerAlias(character.Id, 1, "Energetic Lalafell"); // dup
        _db.UpsertSpeakerAlias(character.Id, 1, "energetic lalafell"); // case-only dup

        var aliases = _db.GetSpeakerAliases(character.Id);
        Assert.Single(aliases);
    }

    [Fact]
    public void FindCharacterIdByAlias_ReturnsNullForUnknown()
    {
        Assert.Null(_db.FindCharacterIdByAlias("Nobody", 1));
        Assert.Null(_db.FindCharacterIdByAlias("", 1));
    }

    [Fact]
    public void FindCharacterIdByAlias_ReturnsNullWhenAmbiguous()
    {
        // Two characters share the alias "???" — the convenience getter must return null
        // so callers know they need disambiguation. The full multi-match list is exposed
        // via FindCharacterIdsByAlias for runtime resolution.
        var charA = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "MaskedA", Race = (int)NpcRaces.Hyur, Gender = (int)Genders.Male, Language = 1,
        });
        var charB = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "MaskedB", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 1,
        });
        _db.UpsertSpeakerAlias(charA.Id, 1, "???");
        _db.UpsertSpeakerAlias(charB.Id, 1, "???");

        Assert.Null(_db.FindCharacterIdByAlias("???", 1));

        var ids = _db.FindCharacterIdsByAlias("???", 1);
        Assert.Equal(2, ids.Count);
        Assert.Contains(charA.Id, ids);
        Assert.Contains(charB.Id, ids);
    }

    [Fact]
    public void FindCharacterIdsByAlias_ReturnsEmptyForUnknown()
    {
        Assert.Empty(_db.FindCharacterIdsByAlias("Nobody", 1));
        Assert.Empty(_db.FindCharacterIdsByAlias("", 1));
    }

    [Fact]
    public void FindCharacterIdsByAlias_ReturnsCopy_NotInternalReference()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Tataru Taru", Race = (int)NpcRaces.Lalafell, Gender = (int)Genders.Female, Language = 1,
        });
        _db.UpsertSpeakerAlias(character.Id, 1, "Energetic Lalafell");

        var first = _db.FindCharacterIdsByAlias("Energetic Lalafell", 1);
        first.Add(99999); // mutate caller's copy

        var second = _db.FindCharacterIdsByAlias("Energetic Lalafell", 1);
        Assert.Single(second);
        Assert.DoesNotContain(99999, second);
    }

    [Fact]
    public void FindCharacterIdByAlias_ScopedByLanguage()
    {
        // Same fakename string in two languages must resolve independently. Live runtime
        // queries by the client-language locale so cross-language collisions would be a bug.
        var charDe = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Y'shtola Rhul DE", Race = (int)NpcRaces.Miqote, Gender = (int)Genders.Female, Language = 2,
        });
        var charEn = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Y'shtola Rhul EN", Race = (int)NpcRaces.Miqote, Gender = (int)Genders.Female, Language = 1,
        });
        _db.UpsertSpeakerAlias(charDe.Id, 2, "Mysterious Lady");
        _db.UpsertSpeakerAlias(charEn.Id, 1, "Mysterious Lady");

        Assert.Equal(charDe.Id, _db.FindCharacterIdByAlias("Mysterious Lady", 2));
        Assert.Equal(charEn.Id, _db.FindCharacterIdByAlias("Mysterious Lady", 1));
        Assert.Null(_db.FindCharacterIdByAlias("Mysterious Lady", 3)); // FR
    }

    [Fact]
    public void WipeAll_ClearsAliasCache()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Doomed", Race = (int)NpcRaces.Hyur, Gender = (int)Genders.Male, Language = 1,
        });
        _db.UpsertSpeakerAlias(character.Id, 1, "Faceless");
        Assert.Equal(character.Id, _db.FindCharacterIdByAlias("Faceless", 1));

        _db.WipeAll();

        Assert.Null(_db.FindCharacterIdByAlias("Faceless", 1));
        Assert.Empty(_db.GetSpeakerAliases(character.Id));
    }

    // ── UpsertVoice burst-insertion (regression: ChangeTracker collision) ────

    [Fact]
    public void UpsertVoice_BurstInsertWithCompositeKeyChildren_DoesNotCollide()
    {
        // Regression: BackendService.MapVoices upserts every backend voice in a tight loop
        // after AllTalk starts. Each VoiceEntity ships with VoiceAllowedGenderEntity children
        // that have a composite PK (VoiceId, Gender). Earlier the second iteration threw
        // "another instance with the same key value for {'VoiceId', 'Gender'} is already
        // being tracked" because EF's identity map didn't shed iteration-1's children before
        // iteration 2 attached its own (also-with-VoiceId=0) children. Verify the fix holds
        // for a typical voice-list size.
        var voiceCount = 50;
        for (var i = 0; i < voiceCount; i++)
        {
            var voice = new VoiceEntity
            {
                BackendVoice = $"voice_{i:D3}.wav",
                VoiceName = $"Voice {i}",
                AllowedGenders = new List<VoiceAllowedGenderEntity>
                {
                    new() { Gender = (int)Genders.Male },
                    new() { Gender = (int)Genders.Female },
                },
                AllowedRaces = new List<VoiceAllowedRaceEntity>
                {
                    new() { Race = (int)NpcRaces.Hyur },
                    new() { Race = (int)NpcRaces.Elezen },
                },
            };
            _db.UpsertVoice(voice); // Must NOT throw.
        }

        Assert.Equal(voiceCount, _db.GetVoices().Count);
    }

    [Fact]
    public void UpsertVoice_DuplicateChildrenInInput_AreDeduped()
    {
        // Real-world case: voice filenames sometimes carry the same race twice
        // ("Male_Roegadyn-Roegadyn_NPC123.wav") and the parser would push Roegadyn onto
        // AllowedRaces twice. Without dedup at UpsertVoice the tracker fails on the
        // (VoiceId, Race) composite key. Dedup must produce a single row per (Race) for
        // this voice.
        var voice = new VoiceEntity
        {
            BackendVoice = "Male_Roegadyn-Roegadyn_NPC001.wav",
            VoiceName = "RoegadynNpc",
            AllowedGenders = new List<VoiceAllowedGenderEntity>
            {
                new() { Gender = (int)Genders.Male },
                new() { Gender = (int)Genders.Male }, // duplicate
            },
            AllowedRaces = new List<VoiceAllowedRaceEntity>
            {
                new() { Race = (int)NpcRaces.Roegadyn },
                new() { Race = (int)NpcRaces.Roegadyn }, // duplicate
            },
        };

        var result = _db.UpsertVoice(voice); // Must NOT throw on the composite key.

        var saved = _db.GetVoices().Single(v => v.BackendVoice == voice.BackendVoice);
        Assert.Single(saved.AllowedGenders);
        Assert.Single(saved.AllowedRaces);
        Assert.Equal((int)Genders.Male, saved.AllowedGenders[0].Gender);
        Assert.Equal((int)NpcRaces.Roegadyn, saved.AllowedRaces[0].Race);
    }

    [Fact]
    public void UpsertVoice_RepeatedSameBackendKey_UpdatesInPlace()
    {
        // Update branch: same BackendVoice on second call should refresh children, not throw.
        for (var i = 0; i < 5; i++)
        {
            _db.UpsertVoice(new VoiceEntity
            {
                BackendVoice = "shared.wav",
                VoiceName = $"Iteration {i}",
                AllowedGenders = new List<VoiceAllowedGenderEntity>
                {
                    new() { Gender = (int)Genders.Male },
                },
                AllowedRaces = new List<VoiceAllowedRaceEntity>
                {
                    new() { Race = (int)NpcRaces.Hyur },
                },
            });
        }
        var voices = _db.GetVoices();
        Assert.Single(voices);
        Assert.Equal("Iteration 4", voices[0].VoiceName);
    }

    [Fact]
    public void WipeAll_ClearsCharacterCaches()
    {
        // Regression: WipeAll used to clear voices/phonetics/muted caches but forgot the
        // character caches — GetNpcs() / GetPlayers() kept returning the pre-wipe lists,
        // so NpcDataService's count-diff guard short-circuited the reload and the VC
        // Manager kept showing wiped NPCs.
        var npc = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "DoomedNpc",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male,
            Language = 1,
            ObjectKind = (int)ObjectKind.BattleNpc,
        });
        _db.EnsureContext(npc.Id, "npc");
        var player = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "DoomedPlayer",
            Race = (int)NpcRaces.Elezen,
            Gender = (int)Genders.Female,
            Language = 1,
            ObjectKind = (int)ObjectKind.Pc,
        });
        _db.EnsureContext(player.Id, "player");

        Assert.Single(_db.GetNpcs());
        Assert.Single(_db.GetPlayers());

        _db.WipeAll();

        Assert.Empty(_db.GetNpcs());
        Assert.Empty(_db.GetPlayers());
    }

    [Fact]
    public void ClearVoiceClips_RemovesAll()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Test",
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male
        });
        _db.LogVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id,
            Timestamp = DateTime.UtcNow,
            TextSource = 2,
            Language = 1,
            OriginalText = "Test"
        });

        _db.ClearVoiceClips();
        Assert.Equal(0, _db.GetVoiceClipCount());
    }

    // ── Cache ───────────────────────────────────────────────

    [Fact]
    public void GetNpcs_ReturnsCachedList()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "NpcTest",
            Race = (int)NpcRaces.Lalafell,
            Gender = (int)Genders.Female
        });
        _db.EnsureContext(character.Id, "npc");

        var npcs = _db.GetNpcs();
        Assert.Single(npcs);
        Assert.Equal("NpcTest", npcs[0].Name);
    }

    [Fact]
    public void GetPlayers_ReturnsCachedList()
    {
        var character = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "PlayerTest",
            Race = (int)NpcRaces.AuRa,
            Gender = (int)Genders.Male
        });
        _db.EnsureContext(character.Id, "player");

        var players = _db.GetPlayers();
        Assert.Single(players);
        Assert.Equal("PlayerTest", players[0].Name);
    }

    // ── BaseId-first character lookup (live alias-resolver fast path) ──────

    [Fact]
    public void FindCharacterIdByNpcBaseId_ReturnsOwnerOfInstance()
    {
        var alisaie = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alisaie Leveilleur", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 2,
        });
        _db.GetOrCreateInstance(alisaie.Id, 1010057);

        Assert.Equal(alisaie.Id, _db.FindCharacterIdByNpcBaseId(1010057, language: 2));
    }

    [Fact]
    public void FindCharacterIdByNpcBaseId_ScopedByLanguage()
    {
        // Same NpcBaseId across two language-scoped character rows must resolve per locale.
        // The live runtime always queries with the client language; cross-language picks would
        // mis-attribute a German cutscene line to an English character row.
        var de = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alisaie DE", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 2,
        });
        var en = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alisaie EN", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 1,
        });
        _db.GetOrCreateInstance(de.Id, 1010057);
        _db.GetOrCreateInstance(en.Id, 1010057);

        Assert.Equal(de.Id, _db.FindCharacterIdByNpcBaseId(1010057, language: 2));
        Assert.Equal(en.Id, _db.FindCharacterIdByNpcBaseId(1010057, language: 1));
        Assert.Null(_db.FindCharacterIdByNpcBaseId(1010057, language: 3)); // FR
    }

    [Fact]
    public void FindCharacterIdByNpcBaseId_ReturnsNullForUnknownOrZero()
    {
        Assert.Null(_db.FindCharacterIdByNpcBaseId(0, language: 1));
        Assert.Null(_db.FindCharacterIdByNpcBaseId(99999999, language: 1));
    }

    // ── Attribution repair helpers ──────────────────────────────────────────

    [Fact]
    public void GetAllInstancesForRepair_ReturnsJoinedIdentity()
    {
        var charA = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alisaie", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 2,
        });
        var charB = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Estinien", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Male, Language = 2,
        });
        _db.GetOrCreateInstance(charA.Id, 1010057);
        _db.GetOrCreateInstance(charA.Id, 1010058);
        _db.GetOrCreateInstance(charB.Id, 1009945);

        var rows = _db.GetAllInstancesForRepair();
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, r => r.CharacterId == charA.Id && r.NpcBaseId == 1010057 && r.CharacterName == "Alisaie");
        Assert.Contains(rows, r => r.CharacterId == charB.Id && r.CharacterName == "Estinien" && r.NpcBaseId == 1009945);
    }

    [Fact]
    public void ReassignAttribution_MovesInstanceAndClipsToCanonical()
    {
        var wrong = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "???", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 2,
        });
        var alisaie = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alisaie", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 2,
        });
        _db.GetOrCreateInstance(wrong.Id, 1010057);
        _db.LogVoiceClip(new VoiceClipEntity
        {
            CharacterId = wrong.Id, NpcBaseId = 1010057, OriginalText = "Was geht hier vor?",
            CleanedText = "Was geht hier vor", VoiceKey = "v1", Language = 2, TextSource = 2,
        });

        var (moved, merged) = _db.ReassignAttribution(wrong.Id, alisaie.Id, 1010057);
        Assert.Equal(1, moved);
        Assert.Equal(0, merged);

        // Instance now belongs to Alisaie; voice clip too.
        Assert.Equal(alisaie.Id, _db.FindCharacterIdByNpcBaseId(1010057, language: 2));
        var alisaiClips = _db.GetVoiceClipsForCharacter(alisaie.Id);
        Assert.Single(alisaiClips);
        Assert.Equal(1010057L, alisaiClips[0].NpcBaseId);

        // The orphan character row still exists (no other rows clean it up automatically).
        Assert.True(_db.DeleteCharacterIfEmpty(wrong.Id));
        Assert.Null(_db.FindCharacter("???", Genders.Female, NpcRaces.Elezen, language: 2));
    }

    [Fact]
    public void ReassignAttribution_CollidingClipText_MergesIntoCanonicalAndDeletesOrphan()
    {
        var wrong = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Wrong", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 2,
        });
        var canonical = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alisaie", Race = (int)NpcRaces.Elezen, Gender = (int)Genders.Female, Language = 2,
        });
        _db.GetOrCreateInstance(wrong.Id, 1010057);
        _db.GetOrCreateInstance(canonical.Id, 1010057);

        // Same OriginalText on both characters for the same baseId — the canonical row must win.
        var sameText = "Hier ist es kalt.";
        _db.LogVoiceClip(new VoiceClipEntity
        {
            CharacterId = canonical.Id, NpcBaseId = 1010057, OriginalText = sameText,
            CleanedText = sameText, VoiceKey = "voice_canon", Language = 2, TextSource = 2,
        });
        _db.LogVoiceClip(new VoiceClipEntity
        {
            CharacterId = wrong.Id, NpcBaseId = 1010057, OriginalText = sameText,
            CleanedText = sameText, VoiceKey = "voice_orphan", Language = 2, TextSource = 2,
        });

        var (moved, merged) = _db.ReassignAttribution(wrong.Id, canonical.Id, 1010057);
        Assert.Equal(0, moved);
        Assert.Equal(1, merged);

        var canonClips = _db.GetVoiceClipsForCharacter(canonical.Id);
        Assert.Single(canonClips);
        // Canonical row's existing OriginalText/VoiceKey survives — orphan loses.
        Assert.Equal("voice_canon", canonClips[0].VoiceKey);
    }

    [Fact]
    public void ReassignAttribution_IgnoresIdenticalCharacterIds()
    {
        var c = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Solo", Race = (int)NpcRaces.Hyur, Gender = (int)Genders.Male, Language = 1,
        });
        _db.GetOrCreateInstance(c.Id, 12345);

        var (moved, merged) = _db.ReassignAttribution(c.Id, c.Id, 12345);
        Assert.Equal(0, moved);
        Assert.Equal(0, merged);
    }

    [Fact]
    public void DeleteCharacterIfEmpty_KeepsCharacterWithRemainingData()
    {
        var c = _db.UpsertCharacter(new CharacterEntity
        {
            Name = "WithClips", Race = (int)NpcRaces.Hyur, Gender = (int)Genders.Male, Language = 1,
        });
        _db.GetOrCreateInstance(c.Id, 42);

        Assert.False(_db.DeleteCharacterIfEmpty(c.Id));
        Assert.NotNull(_db.FindCharacter("WithClips", Genders.Male, NpcRaces.Hyur, language: 1));
    }

    // ── Game-voice reference index ──────────────────────────

    private int AddCharacterRow(string name)
    {
        var c = new CharacterEntity { Name = name, Language = 1 };
        _context.Characters.Add(c);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
        return c.Id;
    }

    private static GameVoiceIndexEntity Row(string audioBase, int rank, double score = 0.5, string hash = "h") => new()
    {
        AudioBase = audioBase, Rank = rank, Score = score, IndexVersion = 2, LinesHash = hash,
    };

    [Fact]
    public void GameVoiceIndex_ReplaceAndGet_RoundTripsInRankOrderPerEpoch()
    {
        _db.ReplaceGameVoiceIndex(2, "yshtola", "Post06100", new[] { Row("vo_b", 2), Row("vo_a", 1, 0.9) });
        _db.ReplaceGameVoiceIndex(2, "yshtola", "Pre06100", new[] { Row("vo_old", 1) });

        var rows = _db.GetGameVoiceIndex(2, "yshtola");
        Assert.Equal(new[] { "vo_a", "vo_b", "vo_old" }, rows.Select(r => r.AudioBase));
        Assert.Equal(0.9, rows[0].Score, 6);
        Assert.All(rows, r => Assert.Equal("yshtola", r.Token));
        Assert.Empty(_db.GetGameVoiceIndex(1, "yshtola")); // other language untouched
    }

    [Fact]
    public void GameVoiceIndex_ReplaceOnlyTouchesItsEpoch()
    {
        _db.ReplaceGameVoiceIndex(2, "yshtola", "Pre06100", new[] { Row("vo_old", 1) });
        _db.ReplaceGameVoiceIndex(2, "yshtola", "Post06100", new[] { Row("vo_x", 1) });

        _db.ReplaceGameVoiceIndex(2, "yshtola", "Post06100", new[] { Row("vo_new", 1) });

        Assert.Equal(new[] { "vo_new", "vo_old" }, _db.GetGameVoiceIndex(2, "yshtola").Select(r => r.AudioBase).OrderBy(x => x));
    }

    [Fact]
    public void GameVoiceIndex_EmptyReplaceDeletes()
    {
        _db.ReplaceGameVoiceIndex(2, "yshtola", "", new[] { Row("vo_a", 1) });

        _db.ReplaceGameVoiceIndex(2, "yshtola", "", System.Array.Empty<GameVoiceIndexEntity>());

        Assert.Empty(_db.GetGameVoiceIndex(2, "yshtola"));
    }

    [Fact]
    public void GameVoiceIndex_StatesSummarizeEveryEpoch()
    {
        _db.ReplaceGameVoiceIndex(2, "yshtola", "Pre06100", new[] { Row("vo_a", 1, hash: "h1"), Row("vo_b", 2, hash: "h1") });
        _db.ReplaceGameVoiceIndex(2, "thancred", "", new[] { Row("", 0, hash: "h2") }); // "nothing usable" marker

        var states = _db.GetGameVoiceIndexStates(2).OrderBy(s => s.Token).ToList();

        Assert.Equal(new[] { ("thancred", "", "h2"), ("yshtola", "Pre06100", "h1") },
            states.Select(s => (s.Token, s.Epoch, s.LinesHash)));
        Assert.All(states, s => Assert.Equal(2, s.IndexVersion));
    }

    [Fact]
    public void GameVoiceIndex_WipeAllClearsIt()
    {
        _db.ReplaceGameVoiceIndex(2, "yshtola", "", new[] { Row("vo_a", 1) });

        _db.WipeAll();

        Assert.Empty(_db.GetGameVoiceIndex(2, "yshtola"));
    }

    // ── Character cache: per-entity update vs. full reload ──

    private CharacterEntity AddCharacter(string name, string voiceKey = "")
        => _db.UpsertCharacter(new CharacterEntity
        {
            Name = name,
            Race = (int)NpcRaces.Hyur,
            Gender = (int)Genders.Male,
            Language = 1,
            VoiceKey = voiceKey,
        });

    private static List<string> Snapshot(IEnumerable<CharacterEntity> list)
        => list.Select(c => $"{c.Id}|{c.Name}|{c.VoiceKey}|{c.BodyType}|{c.GenderOverride}|{c.RaceOverride}|" +
                            string.Join(",", c.Contexts.OrderBy(x => x.ContextType)
                                .Select(x => $"{x.ContextType}:{x.IsEnabled}:{x.Volume}")))
            .ToList();

    private (List<string> npcs, List<string> players) FullReload()
    {
        // A second service on the same connection builds its caches through the startup path.
        using var context = new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>()
            .UseSqlite(_connection).Options);
        var fresh = new DatabaseService(new Mock<ILogService>().Object, context);
        return (Snapshot(fresh.GetNpcs()), Snapshot(fresh.GetPlayers()));
    }

    private void AssertCacheMatchesFullReload()
    {
        var (npcs, players) = FullReload();
        Assert.Equal(npcs, Snapshot(_db.GetNpcs()));
        Assert.Equal(players, Snapshot(_db.GetPlayers()));
    }

    [Fact]
    public void CharacterCache_UpsertCharacter_ReplacesRowWithNewVoice()
    {
        var a = AddCharacter("Alpha", "old_voice");
        _db.EnsureContext(a.Id, "npc");
        var b = AddCharacter("Beta");
        _db.EnsureContext(b.Id, "npc");

        _db.UpsertCharacter(new CharacterEntity
        {
            Name = "Alpha", Race = (int)NpcRaces.Hyur, Gender = (int)Genders.Male, Language = 1,
            VoiceKey = "new_voice", BodyType = (int)BodyType.Child,
        });

        Assert.Equal(new[] { ("Alpha", "new_voice", (int)BodyType.Child), ("Beta", "", (int)BodyType.Adult) },
            _db.GetNpcs().Select(c => (c.Name, c.VoiceKey, c.BodyType)));
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_UpsertCharacter_NewRowWithoutContextIsInNoList()
    {
        AddCharacter("Loner");

        Assert.Empty(_db.GetNpcs());
        Assert.Empty(_db.GetPlayers());
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_EnsureContext_KeepsIdOrderWhenContextsArriveOutOfOrder()
    {
        var first = AddCharacter("First");
        var second = AddCharacter("Second");
        var third = AddCharacter("Third");

        _db.EnsureContext(third.Id, "npc");
        _db.EnsureContext(first.Id, "npc");
        _db.EnsureContext(second.Id, "npc");

        Assert.Equal(new[] { first.Id, second.Id, third.Id }, _db.GetNpcs().Select(c => c.Id));
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_EnsureContext_RowWithNpcAndPlayerContextIsInBothLists()
    {
        var both = AddCharacter("Both");
        _db.EnsureContext(both.Id, "npc");
        _db.EnsureContext(both.Id, "player");

        Assert.Equal("npc:True:1,player:True:1", Snapshot(_db.GetNpcs()).Single().Split('|').Last());
        Assert.Equal(new[] { both.Id }, _db.GetPlayers().Select(c => c.Id));
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_EnsureContext_BubbleOnlyRowIsInNoList()
    {
        var bubble = AddCharacter("Bubbly");
        _db.EnsureContext(bubble.Id, "bubble");

        Assert.Empty(_db.GetNpcs());
        Assert.Empty(_db.GetPlayers());
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_UpsertContext_UpdatesContextValuesOfCachedRow()
    {
        var c = AddCharacter("Volume");
        _db.UpsertContext(c.Id, "player", isEnabled: true, volume: 1.0f);

        _db.UpsertContext(c.Id, "player", isEnabled: false, volume: 0.25f);

        var ctx = _db.GetPlayers().Single().Contexts.Single();
        Assert.Equal((false, 0.25f), (ctx.IsEnabled, ctx.Volume));
        Assert.Empty(_db.GetNpcs());
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_SetIdentityOverride_ShowsOverrideInCache()
    {
        var c = AddCharacter("Override");
        _db.EnsureContext(c.Id, "npc");

        _db.SetIdentityOverride(c.Id, (int)Genders.Female, (int)NpcRaces.Elezen);

        var cached = _db.GetNpcs().Single();
        Assert.Equal(((int?)Genders.Female, (int?)NpcRaces.Elezen), (cached.GenderOverride, cached.RaceOverride));
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_DeleteCharacter_RemovesRowFromBothLists()
    {
        var keep = AddCharacter("Keep");
        _db.EnsureContext(keep.Id, "npc");
        var gone = AddCharacter("Gone");
        _db.EnsureContext(gone.Id, "npc");
        _db.EnsureContext(gone.Id, "player");

        _db.DeleteCharacter(gone.Id);

        Assert.Equal(new[] { keep.Id }, _db.GetNpcs().Select(c => c.Id));
        Assert.Empty(_db.GetPlayers());
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_DeleteCharacterIfEmpty_RemovesRow()
    {
        var empty = AddCharacter("Empty");
        _db.EnsureContext(empty.Id, "npc");

        Assert.True(_db.DeleteCharacterIfEmpty(empty.Id));

        Assert.Empty(_db.GetNpcs());
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_DeleteCharacterIfEmpty_InBulkModeLeavesCacheToTheBulkReload()
    {
        var empty = AddCharacter("EmptyBulk");
        _db.EnsureContext(empty.Id, "npc");

        _db.BulkMode = true;
        Assert.True(_db.DeleteCharacterIfEmpty(empty.Id));

        Assert.Equal(new[] { empty.Id }, _db.GetNpcs().Select(c => c.Id));

        _db.BulkMode = false;
        _db.RefreshCaches();

        Assert.Empty(_db.GetNpcs());
    }

    [Fact]
    public void CharacterCache_EndOfBulkMode_ReloadsFullDbState()
    {
        var before = AddCharacter("Before", "v1");
        _db.EnsureContext(before.Id, "npc");

        _db.BulkMode = true;
        var added = AddCharacter("Added");
        _db.EnsureContext(added.Id, "player");
        _db.SetIdentityOverride(before.Id, (int)Genders.Female, null);
        Assert.Empty(_db.GetPlayers());

        _db.BulkMode = false;
        _db.RefreshCaches();

        Assert.Equal(new[] { added.Id }, _db.GetPlayers().Select(c => c.Id));
        Assert.Equal((int?)Genders.Female, _db.GetNpcs().Single().GenderOverride);
        AssertCacheMatchesFullReload();
    }

    [Fact]
    public void CharacterCache_WipeAll_EmptiesBothListsAfterPerEntityUpdates()
    {
        var c = AddCharacter("Wiped");
        _db.EnsureContext(c.Id, "npc");
        _db.EnsureContext(c.Id, "player");

        _db.WipeAll();

        Assert.Empty(_db.GetNpcs());
        Assert.Empty(_db.GetPlayers());
    }

    [Fact]
    public void CharacterCache_ConcurrentWriters_KeepEveryUpdate()
    {
        var ids = Enumerable.Range(0, 40).Select(i => AddCharacter($"Parallel{i}").Id).ToList();

        System.Threading.Tasks.Parallel.ForEach(ids,
            new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 },
            id => _db.EnsureContext(id, id % 2 == 0 ? "npc" : "player"));

        Assert.Equal(ids.Where(id => id % 2 == 0), _db.GetNpcs().Select(c => c.Id));
        Assert.Equal(ids.Where(id => id % 2 != 0), _db.GetPlayers().Select(c => c.Id));
        AssertCacheMatchesFullReload();
    }

    // ── Legacy truncated audio stems (discard cached long lines) ──────────

    private static readonly string LegacyDir = Path.Combine(Path.GetTempPath(), "ek-db-legacy");

    private static string Letters(string seed, int length) =>
        string.Concat(Enumerable.Repeat(seed, length / seed.Length + 1))[..length];

    private static string LegacyStem(string text) => AudioFileName.Normalize(text)[..AudioFileName.MaxStemLength];

    private static string WavPath(string stem) => Path.Combine(LegacyDir, stem + ".wav");

    private VoiceClipEntity AddClip(CharacterEntity character, string text, string savePath = "") =>
        _db.LogOrUpdateVoiceClip(new VoiceClipEntity
        {
            CharacterId = character.Id, NpcBaseId = 1, TextSource = 2, Language = 1,
            OriginalText = text, CleanedText = text, SavePath = savePath, SavedToDisk = savePath != "",
        });

    private int AddGeneration(VoiceClipEntity clip, string savePath, long playerContentId = 0, int aliasGender = 0)
    {
        _db.LogVoiceClipGeneration(clip.Id, playerContentId, "Test Player", savePath, "Male_Hyur.wav", aliasGender);
        return _db.GetVoiceClipGeneration(clip.Id, playerContentId, aliasGender)!.Id;
    }

    private EchokrautDbContext FreshContext() =>
        new(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options);

    [Fact]
    public void GetLegacyTruncatedGenerations_ReturnsEveryLegacyStem_AllAliasVariantsAndImportSuffix()
    {
        var character = AddCharacter("Gerolt");
        var longLine = AddClip(character, Letters("gerolt", 132));
        var player = AddGeneration(longLine, WavPath(LegacyStem(Letters("gerolt", 132))), playerContentId: 42);
        var male = AddGeneration(longLine, WavPath(LegacyStem(Letters("adventurer", 140))), aliasGender: 1);
        var female = AddGeneration(longLine, WavPath(LegacyStem(Letters("adventuress", 140))), aliasGender: 2);
        var imported = AddGeneration(AddClip(character, Letters("tataru", 150)), WavPath(LegacyStem(Letters("tataru", 150)) + "_2"));
        var exact = AddGeneration(AddClip(character, Letters("alphinaud", 120)), WavPath(AudioFileName.Stem(Letters("alphinaud", 120))));
        AddGeneration(AddClip(character, Letters("alisaie", 119)), WavPath(AudioFileName.Stem(Letters("alisaie", 119))));
        AddGeneration(AddClip(character, Letters("urianger", 140)), WavPath(AudioFileName.Stem(Letters("urianger", 140))));
        AddGeneration(AddClip(character, "No file yet."), "");

        var ids = _db.GetLegacyTruncatedGenerations().Select(g => g.Id).OrderBy(id => id);

        Assert.Equal(new[] { player, male, female, imported, exact }.OrderBy(id => id), ids);
    }

    [Fact]
    public void DeleteGenerationsAndClearClipPaths_DeletesOnlyTheGivenRows_ClearsClipRowsThatNamedTheirFile()
    {
        var character = AddCharacter("Gerolt");
        var stem = LegacyStem(Letters("gerolt", 132));
        // Same file, other spelling: a parent hop and other case.
        var otherSpelling = Path.Combine(LegacyDir, "sub", "..", stem.ToUpperInvariant() + ".wav");
        var legacyClip = AddClip(character, Letters("gerolt", 132), otherSpelling);
        var keptClip = AddClip(character, "Short line.", WavPath("shortline"));
        var legacy = AddGeneration(legacyClip, WavPath(stem));
        AddGeneration(keptClip, WavPath("shortline"));

        var removed = _db.DeleteGenerationsAndClearClipPaths(new[] { legacy });

        Assert.Equal(1, removed);
        using var ctx = FreshContext();
        var clearedRow = ctx.VoiceClips.AsNoTracking().Single(c => c.Id == legacyClip.Id);
        Assert.Equal("", clearedRow.SavePath);
        Assert.False(clearedRow.SavedToDisk);
        var keptRow = ctx.VoiceClips.AsNoTracking().Single(c => c.Id == keptClip.Id);
        Assert.Equal(WavPath("shortline"), keptRow.SavePath);
        Assert.True(keptRow.SavedToDisk);
        Assert.Equal(new[] { WavPath("shortline") }, ctx.VoiceClipGenerations.AsNoTracking().Select(g => g.SavePath).ToArray());
    }

    [Fact]
    public void DeleteGenerationsAndClearClipPaths_NoIds_ChangesNothing()
    {
        var character = AddCharacter("Gerolt");
        var clip = AddClip(character, Letters("gerolt", 132), WavPath(LegacyStem(Letters("gerolt", 132))));
        AddGeneration(clip, WavPath(LegacyStem(Letters("gerolt", 132))));

        Assert.Equal(0, _db.DeleteGenerationsAndClearClipPaths(Array.Empty<int>()));

        Assert.Equal(new[] { WavPath(LegacyStem(Letters("gerolt", 132))) }, _db.GetGenerationSavePaths().ToArray());
        using var ctx = FreshContext();
        Assert.True(ctx.VoiceClips.AsNoTracking().Single(c => c.Id == clip.Id).SavedToDisk);
    }
}
