using System.Collections.Generic;
using Echokraut.Services;
using Echotools.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Echokraut.Windows.E2eUi;

/// <summary>
/// Reads the dropdown state of one probe target (probe <see cref="OwnedWindowProbeKind.DropDowns"/> and the close probes)
/// from the registry and the native node tree. Framework thread; the caller passes a live addon or null, and only
/// nodes of a live addon (a dead addon's nodes are freed).
/// </summary>
internal static unsafe class DropDownNativeProbe
{
    public static OwnedWindowDropDowns Read(string windowId, DropDownRegistry registry, object owner,
        IReadOnlyDictionary<string, ISweepDropDown> nodes, AtkUnitBase* addon, bool addonVisible)
    {
        var native = new Dictionary<string, DropDownNativeState>();
        if (addon != null)
            foreach (var (name, dropDown) in nodes)
                native[name] = StateOf(dropDown, addon);
        return OwnedWindowDropDowns.From(windowId, registry.Registered(owner), registry.Open(owner), native,
            FocusSlotsUsed(addon), addonVisible);
    }

    private static int FocusSlotsUsed(AtkUnitBase* addon)
    {
        if (addon == null) return -1;
        var used = 0;
        foreach (var slot in addon->AdditionalFocusableNodes)
            if (slot.Value != null) used++;
        return used;
    }

    private static DropDownNativeState StateOf(ISweepDropDown dropDown, AtkUnitBase* addon)
    {
        var node = (AtkResNode*)dropDown.Node;
        var shown = node != null;
        for (var n = node; n != null; n = n->ParentNode)
        {
            if (n->NodeFlags.HasFlag(NodeFlags.Visible)) continue;
            shown = false;
            break;
        }

        // A never opened dropdown's collision node hangs below its popup, visible but 0 x 0 (KTK ctor).
        var collision = (AtkResNode*)dropDown.FocusCollisionNode;
        var onRoot = collision != null
                     && (collision->ParentNode == addon->RootNode
                         || (collision->NodeFlags.HasFlag(NodeFlags.Visible) && (collision->Width > 0 || collision->Height > 0)));
        return new DropDownNativeState(shown, onRoot);
    }
}
