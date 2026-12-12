using System.Collections.Generic;
using Dalamud.Game;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;

namespace Echokraut.DataClasses;

/// <summary>One row of the Characters list. Identity only: the page re-resolves the canonical NpcMapData.</summary>
public sealed record CharacterRow(
    int CharacterId,
    string Name,
    Genders Gender,
    NpcRaces Race,
    ClientLanguage Language,
    string Voice,
    int Saved,
    int Total,
    bool IsPlayer);

public readonly record struct ClipFacts(bool HasAudio, bool IsGameVoice);

/// <summary>The clips of one character for one quest type; Facts is keyed by the clip id.</summary>
public sealed record ClipGroup(
    int QuestType,
    IReadOnlyList<VoiceClipEntity> Clips,
    IReadOnlyDictionary<int, ClipFacts> Facts,
    int Saved);

public sealed record CharacterRowQuery(bool Players, int? QuestType, ClientLanguage Language);
