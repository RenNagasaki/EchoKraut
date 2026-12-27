using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using Echokraut.Helper.Functional;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace Echokraut.Services;

public sealed unsafe class LipSyncActors : ILipSyncActors
{
    private readonly IObjectTable _objectTable;

    public LipSyncActors(IObjectTable objectTable)
    {
        _objectTable = objectTable ?? throw new ArgumentNullException(nameof(objectTable));
    }

    public IEnumerable<LipSyncCandidate> Candidates()
    {
        var candidates = new List<LipSyncCandidate>();
        foreach (IGameObject gameObject in _objectTable)
        {
            bool isCharacter = gameObject is ICharacter;
            candidates.Add(new LipSyncCandidate(gameObject.Address, gameObject.Name.TextValue, gameObject.BaseId,
                                                isCharacter, isCharacter && IsVisible(gameObject.Address),
                                                gameObject.GameObjectId));
        }
        return candidates;
    }

    public LipSyncPose ReadPose(IntPtr address)
    {
        var character = (Character*)address;
        return new LipSyncPose((byte)character->Mode, character->ModeParam, character->Timeline.LipsOverride);
    }

    public ushort ReadSlotTimeline(IntPtr address, uint slot)
        => ((Character*)address)->Timeline.TimelineSequencer.GetSlotTimeline(slot);

    public void SetMode(IntPtr address, byte mode, byte modeParam)
        => ((Character*)address)->SetMode((CharacterModes)mode, modeParam);

    public void SetLipsOverride(IntPtr address, ushort timeline)
        => ((Character*)address)->Timeline.SetLipsOverrideTimeline(timeline);

    private static bool IsVisible(IntPtr address)
    {
        var obj = (GameObject*)address;
        return obj != null && obj->RenderFlags == VisibilityFlags.None;
    }
}
