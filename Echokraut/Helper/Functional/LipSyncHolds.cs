using System;
using System.Collections.Generic;

namespace Echokraut.Helper.Functional;

/// <summary>One concrete game object: an address alone can be reused by another character.</summary>
public readonly record struct LipSyncActor(IntPtr Address, ulong ObjectId);

public readonly record struct LipSyncPose(byte Mode, byte ModeParam, ushort LipsOverride);

/// <summary>Remembers the pose of every character lip sync animates, until the owning line gives it back.</summary>
public sealed class LipSyncHolds
{
    private readonly Dictionary<LipSyncActor, (object Owner, LipSyncPose Original)> _holds = [];

    public void Take(LipSyncActor actor, object owner, LipSyncPose current, byte animatedMode)
    {
        // Still in our own pose from another line: that one is not the original.
        var original = _holds.TryGetValue(actor, out var hold) && current.Mode == animatedMode ? hold.Original : current;
        _holds[actor] = (owner, original);
    }

    /// <summary>The pose to give back, or null when a newer line animates the character now.</summary>
    public LipSyncPose? Release(LipSyncActor actor, object owner)
    {
        if (!_holds.TryGetValue(actor, out var hold) || !ReferenceEquals(hold.Owner, owner)) return null;
        _holds.Remove(actor);
        return hold.Original;
    }

    public bool IsHeld(LipSyncActor actor) => _holds.ContainsKey(actor);
}
