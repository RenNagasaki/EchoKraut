using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Services.SelfTest.Checks;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// Throwaway data of the ui parts <c>character-clips</c>, <c>character-volume</c> and <c>batch-voiceless</c>: three NPCs with
/// <see cref="ClipsA"/>, <see cref="ClipsB"/> and <see cref="ClipsC"/> clips without audio. Every name is in
/// <see cref="E2eState.CreatedIds"/> before it is written. Only on an E2E config.
/// </summary>
public sealed class E2eCharacterClipsSeed(IDatabaseService db, INpcDataService npcData, IBackendService backend,
    IVoiceClipManagerService clips)
{
    public const string NamePrefix = PipelineCheck.SpeakerName + " Batch";
    public const string NameA = NamePrefix + " A";
    public const string NameB = NamePrefix + " B";
    public const string NameC = NamePrefix + " C";
    public const int ClipsA = 8;
    public const int ClipsB = 2;
    public const int ClipsC = 1;

    internal static readonly IReadOnlyList<(string Name, int Clips)> Characters = [(NameA, ClipsA), (NameB, ClipsB), (NameC, ClipsC)];

    private const int AllClips = 100000;

    private static readonly string[] Ordinals =
        ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth"];

    private static readonly string[] Nouns =
    [
        "apples", "barrels", "candles", "daggers", "emeralds", "feathers", "gardens", "hammers", "islands", "jackets", "kettles",
        "lanterns", "meadows", "needles", "orchards", "pebbles", "quarries", "rivers", "saddles", "temples", "umbrellas",
        "valleys", "windmills", "anchors", "bridges", "castles", "dragons", "engines", "forests", "glaciers", "harbours", "ladders",
    ];

    /// <summary>The dialogue line spoken while the batch runs: built like the clip texts, equal to none of them.</summary>
    public static string LiveLine(string runId) => Sentence(runId, Ordinals.Length - 1);

    /// <summary>Text of the <paramref name="index"/>-th seeded clip over all characters (0-based): no digits, different in every run.</summary>
    internal static string ClipText(string runId, int index) => Sentence(runId, index);

    // The words come from the run id: a repeated text would find the WAV or the engine's cached answer of an earlier run.
    private static string Sentence(string runId, int index)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{runId}|{index}")));
        string Noun(int i) => Nouns[hash[i] % Nouns.Length];
        return $"The {Ordinals[index]} traveller carried {Noun(0)} and {Noun(1)} past {Noun(2)} and {Noun(3)}, then rested near {Noun(4)} and {Noun(5)}.";
    }

    /// <summary>Writes the three NPCs and their clips; what an unload left of an earlier seed goes first.</summary>
    /// <param name="voiceKey">The voice pinned on every clip; empty = none.</param>
    public void Seed(E2eContext ctx, ClientLanguage language, string voiceKey)
    {
        var left = Remove(ctx);
        if (left.Count > 0) throw new InvalidOperationException($"an earlier seed is still there: {string.Join(", ", left)}");
        foreach (var (name, _) in Characters) ctx.State.CreatedIds.Add(CleanupStage.CharacterPrefix + name);
        ctx.Save();

        var eventId = new EKEventId(0, TextSource.AddonTalk);
        var index = 0;
        foreach (var (name, count) in Characters)
        {
            npcData.GetAddCharacterMapData(new NpcMapData(ObjectKind.EventNpc)
            {
                Name = name,
                Race = NpcRaces.Hyur,
                Gender = Genders.Male,
                Language = language,
            }, eventId, backend);
            var characterId = RowOf(name, language).CharacterId;
            for (var c = 0; c < count; c++, index++)
            {
                var text = ClipText(ctx.State.Id, index);
                db.LogOrUpdateVoiceClip(new VoiceClipEntity
                {
                    CharacterId = characterId,
                    Language = (int)language,
                    TextSource = (int)TextSource.AddonTalk,
                    VoiceKey = voiceKey,
                    OriginalText = text,
                    CleanedText = text,
                    BodyType = (int)BodyType.Adult,
                    QuestType = (int)QuestType.MSQ,
                });
            }
        }
    }

    /// <summary>The seeded character as the clip manager takes it.</summary>
    public CharacterRow RowOf(string name, ClientLanguage language)
    {
        var character = db.FindCharacter(name, Genders.Male, NpcRaces.Hyur, (int)language)
                        ?? throw new InvalidOperationException($"{name} is not in the database");
        return new CharacterRow(character.Id, name, Genders.Male, NpcRaces.Hyur, language, "", 0, 0, false);
    }

    /// <summary>Removes the WAVs, then the rows, then the ids of the three NPCs; returns what is left.</summary>
    public IReadOnlyList<string> Remove(E2eContext ctx)
    {
        var left = new List<string>();
        foreach (var (name, _) in Characters)
        {
            // The WAV paths are only known through the rows, so the files go first.
            var stored = SelfTestTraces.CharactersNamed(db, name).SelectMany(c => db.GetVoiceClipsForCharacter(c.Id, AllClips)).ToList();
            clips.DeleteAllSaved(stored);
            var saved = stored.Count(clips.HasLocalAudio);
            if (saved > 0) left.Add($"{saved.ToString(CultureInfo.InvariantCulture)} audio file(s) of {name}");

            SelfTestTraces.RemoveCharactersNamed(db, npcData, name);
            if (SelfTestTraces.CharactersNamed(db, name).Count == 0) ctx.State.CreatedIds.Remove(CleanupStage.CharacterPrefix + name);
            else left.Add(name);
        }
        ctx.Save();
        return left;
    }
}
