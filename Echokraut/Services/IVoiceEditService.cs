using System;
using Echokraut.Enums;

namespace Echokraut.Services;

/// <summary>
/// Immediate edits of one voice, addressed by its backend key. Each setter resolves the stored voice, writes only
/// on a change (database upsert + refreshed voice lists of the mapped characters) and returns whether anything
/// changed. Unknown keys change nothing.
/// </summary>
public interface IVoiceEditService
{
    /// <summary>Raised with the backend key after a stored change (any thread the setter ran on).</summary>
    event Action<string>? VoiceChanged;

    bool SetEnabled(string key, bool enabled);

    /// <summary>Clamped to 0..2.</summary>
    bool SetVolume(string key, float volume);

    bool SetUseAsRandom(string key, bool useAsRandom);

    /// <summary>
    /// The narrator is one config key (<c>Configuration.NarratorVoice</c>), not a voice field: ticking names this
    /// voice, unticking clears it only when it names this voice.
    /// </summary>
    bool SetNarrator(string key, bool narrator);

    bool SetBodyType(string key, BodyType bodyType, bool allowed);

    /// <summary>Cut to <see cref="VoiceEditService.MaxNoteLength"/> characters.</summary>
    bool SetNote(string key, string note);

    bool SetGenderAllowed(string key, Genders gender, bool allowed);

    bool SetRaceAllowed(string key, NpcRaces race, bool allowed);

    /// <summary>True allows exactly the race list, false allows none.</summary>
    bool SetAllRaces(string key, bool all);

    /// <summary>The genders <see cref="INpcDataService.ReSetVoiceGenders"/> reads from the voice's file name.</summary>
    bool ResetGenders(string key);

    /// <summary>The races and body types <see cref="INpcDataService.ReSetVoiceRaces"/> reads from the voice's file name.</summary>
    bool ResetRaces(string key);
}
