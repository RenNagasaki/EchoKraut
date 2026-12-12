using System;
using System.Collections.Generic;

namespace Echokraut.Helper.Functional;

public readonly record struct OwnAddonSnapshot(nint Addon, nint FocusNode, IReadOnlySet<nint> LiveNodes);

public readonly record struct FocusEntrySnapshot(int Index, nint Listener, nint Target);

public sealed record FocusStateSnapshot(
    IReadOnlyList<OwnAddonSnapshot> OwnAddons,
    IReadOnlyList<FocusEntrySnapshot> Entries,
    nint FocusedNode,
    nint IntersectingCollisionNode);

public sealed record FocusCleanupPlan(
    IReadOnlyList<nint> ResetFocusNodeOf,
    IReadOnlyList<int> ClearEntryIndices,
    bool ResetFocusedNode,
    bool ResetIntersectingCollisionNode)
{
    public static readonly FocusCleanupPlan None = new(Array.Empty<nint>(), Array.Empty<int>(), false, false);

    public bool IsEmpty => ResetFocusNodeOf.Count == 0 && ClearEntryIndices.Count == 0
                           && !ResetFocusedNode && !ResetIntersectingCollisionNode;
}

public static class AddonFocusCleanup
{
    private static readonly IReadOnlySet<nint> NoNodes = new HashSet<nint>();

    public static FocusCleanupPlan Sweep(FocusStateSnapshot state) => Compute(state, 0, NoNodes);

    // Keyed on pointers read while the closing addon still exists, so a later reuse of the address cannot match.
    public static FocusCleanupPlan Compute(FocusStateSnapshot state, nint closingAddon, IReadOnlySet<nint> closingNodes)
    {
        var resetFocusNodeOf = new List<nint>();
        foreach (var own in state.OwnAddons)
        {
            if (own.FocusNode != 0 && !own.LiveNodes.Contains(own.FocusNode))
                resetFocusNodeOf.Add(own.Addon);
        }

        var clearEntries = new List<int>();
        var resetFocused = false;
        var resetCollision = false;
        if (closingAddon != 0)
        {
            foreach (var entry in state.Entries)
            {
                if (entry.Listener == closingAddon || IsNodeOf(entry.Target, closingNodes))
                    clearEntries.Add(entry.Index);
            }
            resetFocused = IsNodeOf(state.FocusedNode, closingNodes);
            resetCollision = IsNodeOf(state.IntersectingCollisionNode, closingNodes);
        }

        if (resetFocusNodeOf.Count == 0 && clearEntries.Count == 0 && !resetFocused && !resetCollision)
            return FocusCleanupPlan.None;
        return new FocusCleanupPlan(resetFocusNodeOf, clearEntries, resetFocused, resetCollision);
    }

    private static bool IsNodeOf(nint node, IReadOnlySet<nint> nodes) => node != 0 && nodes.Contains(node);
}
