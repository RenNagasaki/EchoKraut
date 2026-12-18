using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;

namespace Echokraut.Helper.Functional;

/// <summary>
/// The character a line belongs to: the mapped entry when it resolves, else only its kind and the speaker's name
/// (the Characters list then searches for that name).
/// </summary>
public sealed record CharacterTarget(NpcMapData? Npc, bool IsPlayer, string? SpeakerName)
{
    public static readonly CharacterTarget None = new(null, false, null);

    /// <summary>
    /// Looks in the mapped players for a player speaker, else in the mapped NPCs, by the same name and language;
    /// <see cref="Npc"/> is null without a line or after the character was removed (a reset).
    /// </summary>
    public static CharacterTarget Resolve(VoiceMessage? message, IReadOnlyList<NpcMapData> mappedNpcs,
        IReadOnlyList<NpcMapData> mappedPlayers)
    {
        if (message?.Speaker is not { } speaker) return None;
        var isPlayer = speaker.ObjectKind == ObjectKind.Pc;
        var mapped = isPlayer ? mappedPlayers : mappedNpcs;
        var npc = mapped.FirstOrDefault(n => n.Name == speaker.Name && n.Language == speaker.Language);
        var name = string.IsNullOrWhiteSpace(speaker.Name) ? null : speaker.Name;
        return new CharacterTarget(npc, isPlayer, name);
    }
}
