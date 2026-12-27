using System;
using System.Collections.Generic;
using Echokraut.Helper.Functional;

namespace Echokraut.Services;

/// <summary>The game characters lip sync reads and animates. Framework thread only.</summary>
public interface ILipSyncActors
{
    IEnumerable<LipSyncCandidate> Candidates();
    LipSyncPose ReadPose(IntPtr address);
    ushort ReadSlotTimeline(IntPtr address, uint slot);
    void SetMode(IntPtr address, byte mode, byte modeParam);
    void SetLipsOverride(IntPtr address, ushort timeline);
}
