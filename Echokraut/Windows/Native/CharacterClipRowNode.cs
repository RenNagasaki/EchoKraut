using System;
using System.Numerics;
using Echokraut.DataClasses.Database;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.Logging.Enums;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.Core.Interfaces;
using KamiToolKit.UI.Nodes;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// What every row of the character page's clip list needs from the window, passed through
/// <c>ListNode.NodeReferenceData</c> because the list creates its rows with <c>new()</c>. <see cref="Facts"/> reads the
/// facts the window holds for a clip (from <c>LoadClipGroups</c>, plus its own marks after a regenerate), never the DB.
/// </summary>
internal sealed record CharacterClipRowContext(
    Action<VoiceClipEntity> Play,
    Action<VoiceClipEntity> Generate,
    Action<VoiceClipEntity> ShowFullText,
    Action<int> ToggleGroup,
    Func<PageRow, DataClasses.ClipFacts> Facts,
    Func<int?> PlayingId,
    Func<bool> LiveGeneration,
    Func<bool> Generating,
    Func<PageRow, string> GroupText,
    string GameVoiceLabel);

/// <summary>
/// One recycled row of the character page's clip list, one fixed height for both kinds: a quest-type group header
/// (icon, "[-] Main Scenario  180 / 200", a click on the text toggles the group) or a clip (play and regenerate
/// buttons, source, one line of the stored text, timestamp; a click on the text opens the full text). Every handler
/// acts on the current <see cref="ListItemNode{T}.ItemData"/>, and <see cref="ApplyState"/> re-derives icons and
/// enabled state from it; header rows keep both buttons hidden and disabled.
/// </summary>
internal sealed class CharacterClipRowNode : ListItemNode<PageRow>, IListItemNode
{
    public static float ItemHeight => 30f;

    // Static because ListNode sizes a row before it hands over ReferenceData.
    internal static float SourceWidth { get; set; } = 70f;

    internal const float ButtonSize = 28f;
    internal const float ButtonGap = 2f;
    internal const float PlayColumnWidth = ButtonSize + ButtonGap + ButtonSize;
    internal const float TimestampWidth = 85f;
    internal const float Gap = 4f;
    private const float IconSize = 24f;

    private const NodeFlags ClickFlags = NodeFlags.RespondToMouse | NodeFlags.HasCollision | NodeFlags.EmitsEvents;

    private readonly IconImageNode groupIcon;
    private readonly TextNode groupLabel;
    private readonly DynamicIconButtonNode playButton;
    private readonly DynamicIconButtonNode generateButton;
    private readonly TextNode sourceLabel;
    private readonly TextNode textLabel;
    private readonly TextNode timestampLabel;

    private bool? appliedIsHeader;
    private (PageRow Row, bool PlayEnabled, bool GenerateEnabled)? appliedEnabled;
    private (PageRow Row, bool HasAudio, bool IsGameVoice)? appliedText;
    private (PageRow Row, string Text)? appliedGroupText;

    internal static float TextWidth(float rowWidth)
        => Math.Max(80f, rowWidth - PlayColumnWidth - SourceWidth - TimestampWidth - 3 * Gap);

    public CharacterClipRowNode()
    {
        DisableInteractions();

        groupIcon = new IconImageNode { Size = new Vector2(IconSize, IconSize), FitTexture = true };
        groupIcon.AttachNode(this);
        groupLabel = RowLabel(80f);
        groupLabel.TextColor = LabelColor;
        groupLabel.AddTextFlags(TextFlags.Ellipsis);
        groupLabel.AddNodeFlags(ClickFlags);
        groupLabel.AddEvent(AtkEventType.MouseClick, OnToggleGroup);
        groupLabel.AttachNode(this);

        playButton = IconButton(OnPlay);
        playButton.AttachNode(this);
        generateButton = IconButton(OnGenerate);
        generateButton.AttachNode(this);

        sourceLabel = RowLabel(SourceWidth);
        sourceLabel.AttachNode(this);

        textLabel = RowLabel(80f);
        textLabel.TextColor = LabelColor;
        textLabel.AddTextFlags(TextFlags.Ellipsis);
        textLabel.AddNodeFlags(ClickFlags);
        textLabel.AddEvent(AtkEventType.MouseClick, OnShowFullText);
        textLabel.TextTooltip = Loc.S("Click for the full text");
        textLabel.AttachNode(this);

        timestampLabel = RowLabel(TimestampWidth);
        timestampLabel.AttachNode(this);
    }

    protected override void SetNodeData(PageRow itemData)
    {
        ApplyKind(itemData.IsHeader);
        appliedText = null;
        appliedGroupText = null;
        if (itemData.Clip is { } clip)
        {
            sourceLabel.String = ((TextSource)clip.TextSource).ToString();
            timestampLabel.String = clip.Timestamp.ToLocalTime().ToString("MM/dd HH:mm");
            ApplyClipText(itemData, clip);
            return;
        }
        groupIcon.IconId = itemData.IconId;
        ApplyGroupText(itemData);
    }

    protected override void OnSizeChanged()
    {
        base.OnSizeChanged();

        groupIcon.Position = new Vector2(2, 3);
        groupLabel.Size = new Vector2(Math.Max(80f, Width - IconSize - 8), 18);
        groupLabel.Position = new Vector2(IconSize + 6, 6);

        playButton.Position = new Vector2(0, 1);
        generateButton.Position = new Vector2(ButtonSize + ButtonGap, 1);
        var x = PlayColumnWidth + Gap;
        sourceLabel.Size = new Vector2(SourceWidth, 18);
        sourceLabel.Position = new Vector2(x, 6);
        x += SourceWidth + Gap;
        var textWidth = TextWidth(Width);
        textLabel.Size = new Vector2(textWidth, 18);
        textLabel.Position = new Vector2(x, 6);
        x += textWidth + Gap;
        timestampLabel.Position = new Vector2(x, 6);
    }

    /// <summary>
    /// Text, icons, tooltips and enabled state for the row's current entry. Flags are written only when the entry or
    /// its enabled state changed; returns true then, so the window refreshes the addon's collision list.
    /// </summary>
    public bool ApplyState()
    {
        if (ItemData is not { } row || ReferenceData is not CharacterClipRowContext context) return false;

        if (row.Clip is not { } clip)
        {
            ApplyGroupText(row);
            return ApplyEnabled(row, false, false);
        }

        ApplyClipText(row, clip);
        var facts = context.Facts(row);
        var isPlaying = context.PlayingId() == clip.Id;
        var (playIcon, generateIcon, playTooltip, generateTooltip) = ClipRowView.Buttons(facts.HasAudio, isPlaying);
        playButton.Icon = playIcon;
        playButton.Tooltip = Loc.S(playTooltip);
        generateButton.Icon = generateIcon;
        generateButton.Tooltip = Loc.S(generateTooltip);

        var current = row with { Facts = facts };
        var liveGeneration = context.LiveGeneration();
        var generating = context.Generating();
        return ApplyEnabled(row,
            ClipRowView.CanPlay(current, isPlaying, liveGeneration, generating),
            ClipRowView.CanGenerate(current, liveGeneration, generating));
    }

    private bool ApplyEnabled(PageRow row, bool play, bool generate)
    {
        if (appliedEnabled is { } applied && ReferenceEquals(applied.Row, row)
            && applied.PlayEnabled == play && applied.GenerateEnabled == generate)
            return false;
        appliedEnabled = (row, play, generate);
        // ApplyEnabled, not IsEnabled: the click is a raw MouseClick on the ImageNode (docs/claude/windows/node-state.md).
        playButton.ApplyEnabled(play);
        generateButton.ApplyEnabled(generate);
        return true;
    }

    private void ApplyKind(bool isHeader)
    {
        if (appliedIsHeader == isHeader) return;
        appliedIsHeader = isHeader;
        groupIcon.IsVisible = isHeader;
        groupLabel.IsVisible = isHeader;
        playButton.IsVisible = !isHeader;
        generateButton.IsVisible = !isHeader;
        sourceLabel.IsVisible = !isHeader;
        textLabel.IsVisible = !isHeader;
        timestampLabel.IsVisible = !isHeader;
    }

    private void ApplyClipText(PageRow row, VoiceClipEntity clip)
    {
        if (ReferenceData is not CharacterClipRowContext context)
        {
            textLabel.String = OneLineText.Of(clip.OriginalText);
            return;
        }
        var facts = context.Facts(row);
        if (appliedText is { } applied && ReferenceEquals(applied.Row, row)
            && applied.HasAudio == facts.HasAudio && applied.IsGameVoice == facts.IsGameVoice)
            return;
        appliedText = (row, facts.HasAudio, facts.IsGameVoice);
        textLabel.String = OneLineText.Of(ClipRowView.Text(clip.OriginalText, facts.HasAudio, facts.IsGameVoice, context.GameVoiceLabel));
    }

    private void ApplyGroupText(PageRow row)
    {
        if (ReferenceData is not CharacterClipRowContext context) return;
        var text = context.GroupText(row);
        if (appliedGroupText is { } applied && ReferenceEquals(applied.Row, row) && applied.Text == text) return;
        appliedGroupText = (row, text);
        groupLabel.String = text;
    }

    private void OnPlay()
    {
        if (ItemData?.Clip is not { } clip || ReferenceData is not CharacterClipRowContext context) return;
        context.Play(clip);
    }

    private void OnGenerate()
    {
        if (ItemData?.Clip is not { } clip || ReferenceData is not CharacterClipRowContext context) return;
        context.Generate(clip);
    }

    private void OnShowFullText()
    {
        if (ItemData?.Clip is not { } clip || ReferenceData is not CharacterClipRowContext context) return;
        context.ShowFullText(clip);
    }

    private void OnToggleGroup()
    {
        if (ItemData is not { IsHeader: true } row || ReferenceData is not CharacterClipRowContext context) return;
        context.ToggleGroup(row.QuestType);
    }

    private static DynamicIconButtonNode IconButton(Action onClick)
    {
        var button = new DynamicIconButtonNode { Size = new Vector2(ButtonSize, ButtonSize), Icon = CircleButtonIcon.Volume };
        // The Tooltip setter's own MouseOver sits on the component, which never gets events here.
        WireIconButtonHover(button, () => true, button.ShowTooltip, button.HideTooltip);
        button.OnClick = onClick;
        return button;
    }

    private static TextNode RowLabel(float width) => new()
    {
        Size = new Vector2(width, 18),
        FontType = FontType.Axis,
        FontSize = 12,
        String = " ",
    };
}
