using Dalamud.Game.ClientState.Objects.Types;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echokraut.Enums;
using Echotools.Logging.Enums;

namespace Echokraut.Services;

public interface ICharacterDataService
{
    NpcRaces GetSpeakerRace(EKEventId eventId, IGameObject? speaker, out string raceStr, out int modelId);
    Genders GetCharacterGender(EKEventId eventId, IGameObject? speaker, NpcRaces race, out byte modelBody);

    /// <summary>Body type of an NPC from its ENpcBase row (sheet data only, any thread); Adult when unknown.</summary>
    BodyType GetBodyType(EKEventId eventId, uint baseId);
}
