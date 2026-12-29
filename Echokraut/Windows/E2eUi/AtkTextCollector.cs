using System.Collections.Generic;
using Echokraut.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.ReadOnly;

namespace Echokraut.Windows.E2eUi;

/// <summary>
/// Reads the texts a window really shows, straight from its ATK node tree (read-only, framework thread):
/// every text node whose own and every ancestor's visibility flag is set, components included. Used by the
/// E2E stage <c>ui</c> for section visibility, truncation and untranslated texts. Texts below one of the
/// <c>verbatimRoots</c> come out with <see cref="OwnedWindowText.Verbatim"/> set; texts below one of the
/// <c>secretRoots</c> are not collected at all.
/// </summary>
internal static unsafe class AtkTextCollector
{
    private const int MaxNodes = 20000;

    internal static List<OwnedWindowText> Collect(AtkUnitBase* addon, IReadOnlySet<nint> verbatimRoots, IReadOnlySet<nint> secretRoots)
    {
        var texts = new List<OwnedWindowText>();
        if (addon == null || addon->RootNode == null) return texts;
        var walk = new WalkState(texts, new HashSet<nint>(), addon->Scale > 0 ? addon->Scale : 1f, verbatimRoots, secretRoots);
        Walk(addon->RootNode, walk, null, default, 1f);
        return texts;
    }

    private sealed record WalkState(List<OwnedWindowText> Texts, HashSet<nint> Seen, float Scale,
        IReadOnlySet<nint> VerbatimRoots, IReadOnlySet<nint> SecretRoots);

    /// <param name="clip">The area the node's parent chain shows (intersection of every clipping ancestor); null = none.</param>
    /// <param name="opacity">The product of every ancestor's alpha: a dimmed control sets it on its component node.</param>
    private static void Walk(AtkResNode* node, WalkState walk, ProbeRect? clip, TextWalkFlags flags, float opacity)
    {
        if (node == null || walk.Seen.Count >= MaxNodes || !walk.Seen.Add((nint)node)) return;
        if (!node->IsVisible()) return;
        flags = flags.Enter(walk.VerbatimRoots.Contains((nint)node), walk.SecretRoots.Contains((nint)node));
        opacity = ProbeGeometry.Opacity(opacity, node->Color.A);

        if (node->Type == NodeType.Text)
            Add((AtkTextNode*)node, walk, clip, flags, opacity);

        // A clipping node limits only what lies below it, never its siblings.
        var childClip = (node->NodeFlags & NodeFlags.Clip) != 0
            ? ProbeGeometry.Intersect(clip, ProbeGeometry.NodeRect(node->ScreenX, node->ScreenY, node->Width, node->Height, walk.Scale))
            : clip;

        // KamiToolKit attaches a component's children as SIBLINGS of the component's root node (its collision
        // node, NodeBase.Linking: AsLastChild → AfterAllSiblings of UldManager.RootNode), so the whole sibling
        // chain of that root is the component's content — walking only below the root missed every
        // ScrollingListNode's items (run 20261125-175241).
        if ((ushort)node->Type >= 1000)
        {
            var component = ((AtkComponentNode*)node)->Component;
            if (component != null) WalkChain(component->UldManager.RootNode, walk, childClip, flags, opacity);
        }

        WalkChain(node->ChildNode, walk, childClip, flags, opacity);
    }

    /// <summary><paramref name="start"/> and every sibling in both directions (the seen set stops loops and double counts).</summary>
    private static void WalkChain(AtkResNode* start, WalkState walk, ProbeRect? clip, TextWalkFlags flags, float opacity)
    {
        for (var n = start; n != null; n = n->PrevSiblingNode) Walk(n, walk, clip, flags, opacity);
        if (start != null)
            for (var n = start->NextSiblingNode; n != null; n = n->NextSiblingNode) Walk(n, walk, clip, flags, opacity);
    }

    private static void Add(AtkTextNode* node, WalkState walk, ProbeRect? clip, TextWalkFlags flags, float opacity)
    {
        if (flags.Secret) return;
        var text = new ReadOnlySeString(node->GetText().AsSpan()).ExtractText().Trim();
        if (text.Length == 0) return;
        ushort w = 0, h = 0;
        node->GetTextDrawSize(&w, &h, considerScale: false);
        var wraps = (node->TextFlags & (TextFlags.WordWrap | TextFlags.MultiLine)) != 0;
        var res = &node->AtkResNode;
        var item = ProbeGeometry.Text(text, res->ScreenX, res->ScreenY, res->Width, res->Height, w, h, wraps, walk.Scale, clip,
            DrawnAlignment(node->AlignmentType)) with
        {
            Color = ProbeGeometry.Color(node->TextColor.R, node->TextColor.G, node->TextColor.B, node->TextColor.A),
            Opacity = opacity,
            Ellipsis = (node->TextFlags & TextFlags.Ellipsis) != 0,
        };
        SecretTextFilter.Add(walk.Texts, item, flags);
    }

    private static float DrawnAlignment(AlignmentType alignment) => alignment switch
    {
        AlignmentType.TopRight or AlignmentType.Right or AlignmentType.BottomRight => 1f,
        AlignmentType.Top or AlignmentType.Center or AlignmentType.Bottom => 0.5f,
        _ => 0f,
    };
}
