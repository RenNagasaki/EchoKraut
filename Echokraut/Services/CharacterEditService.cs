using System;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;

namespace Echokraut.Services;

public sealed class CharacterEditService : ICharacterEditService
{
    private const float VolumeTolerance = 0.001f;

    private readonly INpcDataService _npcData;
    private readonly ILogService _log;

    public CharacterEditService(INpcDataService npcData, ILogService log)
    {
        _npcData = npcData ?? throw new ArgumentNullException(nameof(npcData));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public NpcMapData? SetVoice(CharacterRow row, string voiceKey)
    {
        var key = voiceKey ?? "";
        return Edit(row, npc => (npc.voice ?? "") != key, npc =>
        {
            npc.voice = key;
            _npcData.SaveCharacter(npc);
            return $"Voice='{key}'";
        });
    }

    public NpcMapData? SetEnabled(CharacterRow row, bool enabled)
        => Edit(row, npc => npc.IsEnabled != enabled, npc =>
        {
            npc.IsEnabled = enabled;
            _npcData.SaveCharacter(npc);
            return $"Enabled={enabled}";
        });

    public NpcMapData? SetVolume(CharacterRow row, float volume)
        => Edit(row, npc => Math.Abs(npc.Volume - volume) > VolumeTolerance, npc =>
        {
            npc.Volume = volume;
            _npcData.SaveCharacter(npc);
            return $"Volume={volume:0.00}";
        });

    public NpcMapData? SetIdentity(CharacterRow row, NpcRaces race, Genders gender)
        => Edit(row, npc => CharacterPageView.OverrideFor(npc.Race, race) != npc.RaceOverride
                            || CharacterPageView.OverrideFor(npc.Gender, gender) != npc.GenderOverride, npc =>
        {
            var raceOverride = CharacterPageView.OverrideFor(npc.Race, race);
            var genderOverride = CharacterPageView.OverrideFor(npc.Gender, gender);
            _npcData.SaveCharacterWithIdentityOverride(npc, genderOverride, raceOverride);
            return $"GenderOverride={Describe(genderOverride)}, RaceOverride={Describe(raceOverride)}";
        });

    private static string Describe<T>(T? value) where T : struct, Enum
        => value?.ToString() ?? "none (game value)";

    private NpcMapData? Edit(CharacterRow row, Func<NpcMapData, bool> changes, Func<NpcMapData, string> write)
    {
        var npc = Canonical(row);
        if (npc == null || !changes(npc)) return npc;

        var what = write(npc);
        _log.Info(nameof(CharacterEditService),
            $"Updated character {npc.Name} (game: {npc.Gender}/{npc.Race}): {what}",
            new EKEventId(0, TextSource.None));
        return Canonical(row);
    }

    // The mapped lists are rebuilt after spoken lines, so a held instance can be stale; always look it up.
    private NpcMapData? Canonical(CharacterRow row)
        => CharacterListView.Canonical(row, row.IsPlayer ? _npcData.MappedPlayers : _npcData.MappedNpcs);
}
