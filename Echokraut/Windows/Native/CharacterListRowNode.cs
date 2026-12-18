using System;
using System.Collections.Generic;
using System.Numerics;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using KamiToolKit.Core.Interfaces;
using KamiToolKit.UI.Nodes;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// What every row of the Characters list needs from the window, passed through <c>ListNode.NodeReferenceData</c>:
/// the Race - gender column per character id, built on the frame thread from the canonical entries (effective values).
/// </summary>
internal sealed record CharacterListRowContext(IReadOnlyDictionary<int, string> RaceGender);

/// <summary>
/// One recycled row of the Characters list: name (verbatim), race - gender, voice, saved / total clips and a chevron.
/// No interactive children: the whole row is selectable and the list's <c>OnOptionSelected</c> opens the page.
/// </summary>
internal sealed class CharacterListRowNode : ListItemNode<CharacterRow>, IListItemNode
{
    public static float ItemHeight => 24f;

    internal const float NameWidth = 280f;
    internal const float RaceGenderWidth = 200f;
    internal const float ClipsWidth = 90f;
    internal const float ChevronWidth = 16f;
    internal const float Gap = 4f;

    private readonly TextNode nameLabel;
    private readonly TextNode raceGenderLabel;
    private readonly TextNode voiceLabel;
    private readonly TextNode clipsLabel;
    private readonly TextNode chevronLabel;

    internal static float VoiceWidth(float rowWidth)
        => Math.Max(60f, rowWidth - NameWidth - RaceGenderWidth - ClipsWidth - ChevronWidth - 4 * Gap);

    public CharacterListRowNode()
    {
        nameLabel = Cell(NameWidth);
        raceGenderLabel = Cell(RaceGenderWidth);
        voiceLabel = Cell(60f);
        clipsLabel = Cell(ClipsWidth);
        chevronLabel = Cell(ChevronWidth);
        chevronLabel.String = ">";
    }

    private TextNode Cell(float width)
    {
        var node = HeaderLabel(" ", width);
        node.AttachNode(this);
        return node;
    }

    protected override void SetNodeData(CharacterRow itemData)
    {
        nameLabel.String = itemData.Name;
        raceGenderLabel.String = ReferenceData is CharacterListRowContext context
                                 && context.RaceGender.TryGetValue(itemData.CharacterId, out var text)
            ? text
            : CharacterListView.RaceGenderText(itemData.Gender, itemData.Race);
        voiceLabel.String = itemData.Voice;
        clipsLabel.String = CharacterListView.ClipsText(itemData);
    }

    protected override void OnSizeChanged()
    {
        base.OnSizeChanged();

        var x = 0f;
        nameLabel.Position = new Vector2(x, 3);
        x += NameWidth + Gap;
        raceGenderLabel.Position = new Vector2(x, 3);
        x += RaceGenderWidth + Gap;
        var voiceWidth = VoiceWidth(Width);
        voiceLabel.Size = new Vector2(voiceWidth, 18);
        voiceLabel.Position = new Vector2(x, 3);
        x += voiceWidth + Gap;
        clipsLabel.Position = new Vector2(x, 3);
        x += ClipsWidth + Gap;
        chevronLabel.Position = new Vector2(x, 3);
    }
}
