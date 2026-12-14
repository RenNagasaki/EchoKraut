using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Echokraut.Enums;
using Echokraut.Helper.Functional;

namespace Echokraut.DataClasses;

/// <summary>
/// What the dialogue pipeline needs to know about a speaker, read from its game object on the
/// framework thread by <c>IVoiceMessageProcessor.CaptureSpeaker</c>. Dalamud throws
/// "Not on main thread!" for any game object read elsewhere, and the pipeline runs on the thread
/// pool for every source, so it reads only this, game state (volume, zone) included.
/// A class, not a record: a generated ToString would call into <see cref="LocalPlayer"/>.
/// </summary>
public sealed class SpeakerSnapshot
{
    private static readonly IReadOnlySet<uint> NoBaseIds = new HashSet<uint>();

    public ObjectKind ObjectKind { get; init; } = ObjectKind.None;

    /// <summary>ENpcBase row id, 0 without a speaker (players have none either).</summary>
    public uint BaseId { get; init; }

    public string Name { get; init; } = "";

    /// <summary>World position, null without a speaker.</summary>
    public Vector3? Position { get; init; }

    public NpcRaces Race { get; init; } = NpcRaces.Unknown;
    public string RaceStr { get; init; } = NpcRaces.Unknown.ToString();
    public int ModelId { get; init; }
    public Genders Gender { get; init; } = Genders.None;
    public byte ModelBody { get; init; }

    /// <summary>Name of the local player at capture time, "" when no player is present.</summary>
    public string LocalPlayerName { get; init; } = "";

    public bool LocalPlayerIsMale { get; init; } = true;

    /// <summary>
    /// BaseIds of the NPCs spawned at capture time, for the alias tie-break. Empty when the line
    /// cannot reach the alias lookup (players, chat), which skips the object table walk.
    /// </summary>
    public IReadOnlySet<uint> SpawnedNpcBaseIds { get; init; } = NoBaseIds;

    /// <summary>
    /// The local player's object: the 3D follow target of a line without a speaker. Carried as a
    /// reference only; its members are read by playback on the framework thread, never here.
    /// </summary>
    public IGameObject? LocalPlayer { get; init; }

    /// <summary>The game's effective voice volume (master x voice bus, mute switches applied) at capture time.</summary>
    public float GameVoiceVolume { get; init; } = 1f;

    /// <summary>Place name of the current zone, null when the territory is unknown.</summary>
    public string? ZoneName { get; init; }

    /// <summary>Map parameters of the current zone for map coordinates, null when unavailable.</summary>
    public MapParameters? Map { get; init; }
}
