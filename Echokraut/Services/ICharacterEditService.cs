using Echokraut.DataClasses;
using Echokraut.Enums;

namespace Echokraut.Services;

/// <summary>
/// Immediate edits of one character from the Characters page. Every setter resolves the CANONICAL
/// <see cref="NpcMapData"/> from <see cref="INpcDataService"/> by the row's identity (name, game gender,
/// game race, language, NPC or player), writes only when the value changes and returns the stored entry,
/// or null when the character is gone.
/// </summary>
public interface ICharacterEditService
{
    NpcMapData? SetVoice(CharacterRow row, string voiceKey);
    NpcMapData? SetEnabled(CharacterRow row, bool enabled);
    NpcMapData? SetVolume(CharacterRow row, float volume);

    /// <summary>
    /// <paramref name="race"/> and <paramref name="gender"/> are the picked (effective) values; a value equal
    /// to the game's own clears that override, as NPC Edit did.
    /// </summary>
    NpcMapData? SetIdentity(CharacterRow row, NpcRaces race, Genders gender);
}
