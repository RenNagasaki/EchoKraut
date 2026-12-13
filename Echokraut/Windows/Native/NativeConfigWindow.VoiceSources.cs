using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The Voices tab, level 2 "Voice sources" (opened from the list's "Voice sources" button): header with Back, title and
/// the developer-only "Game voice characters..." button, then the voice pack panel (fixed height) and the game voice
/// panel (the rest). Each panel has its title above it, outside the scrolling list, and the two stay separate
/// <see cref="Echotools.UI.Nodes.ScrollingListNode"/>s: one list with more controls made its last controls vanish
/// (<c>docs/claude/windows/game-voice-characters.md</c>). Panel contents: <c>.VoicePack.cs</c>, <c>.GameVoice.cs</c>.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private const float VoiceSourcesTitleHeight = 22f;
    private const float VoiceSourcesSectionGap = 8f;
    // StatusProgressBar puts its 14 px action label at y 14, but the drawn 12 pt text needs ~17 px: at a scrolled
    // panel's end a shorter node lets the clip cut the text.
    private const float StatusProgressBarHeight = 34f;

    private TextButtonNode? _vsrcBackButton;
    private TextNode? _vsrcTitle;
    private TextNode? _vsrcVoicePackTitle;
    private TextNode? _vsrcGameVoiceTitle;
    private bool _vsrcBackRequested;

    private void SetupVoiceSources()
    {
        var x = _topContentPos.X;
        var y = _topContentPos.Y;
        var w = _contentWidth;
        var bottom = _topContentPos.Y + _topContentSize.Y;

        _vsrcBackButton = Button(Loc.S("Back"), 80, OnVoiceSourcesBackClick);
        _vsrcTitle = Label(Loc.S("Voice sources"), w);
        _vsrcTitle.AddTextFlags(TextFlags.Ellipsis);

        var vpTitleY = y + 36;
        _vsrcVoicePackTitle = SectionTitle(Loc.S("Voice pack"), w);
        _vsrcVoicePackTitle.Position = new Vector2(x, vpTitleY);
        SetupVoicePackPanel(new Vector2(x, vpTitleY + VoiceSourcesTitleHeight), w);

        var gvTitleY = vpTitleY + VoiceSourcesTitleHeight + (_vpPanel?.Height ?? 0) + VoiceSourcesSectionGap;
        _vsrcGameVoiceTitle = SectionTitle(Loc.S("Game voice reference"), w);
        _vsrcGameVoiceTitle.Position = new Vector2(x, gvTitleY);
        var gvY = gvTitleY + VoiceSourcesTitleHeight;
        SetupGameVoicePanel(new Vector2(x, gvY), new Vector2(w, bottom - gvY));

        LayoutVoiceSourcesHeader(DeveloperModeView.ShowsDevControls(_config));
    }

    /// <summary>Back and title on the left; with developer mode "Game voice characters..." takes its width at the right end.</summary>
    private void LayoutVoiceSourcesHeader(bool dev)
    {
        if (_vsrcBackButton == null || _vsrcTitle == null || _gvCharactersButton == null) return;
        const float gap = 8f;
        var x = _topContentPos.X;
        var y = _topContentPos.Y;
        _vsrcBackButton.Position = new Vector2(x, y);
        var titleX = x + _vsrcBackButton.Width + gap;
        var charactersW = dev ? _gvCharactersButton.Width + gap : 0f;
        _vsrcTitle.Position = new Vector2(titleX, y + 3);
        _vsrcTitle.Size = new Vector2(_contentWidth - (titleX - x) - charactersW, _vsrcTitle.Height);
        _gvCharactersButton.Position = new Vector2(x + _contentWidth - _gvCharactersButton.Width, y);
        SetVisible(_gvCharactersButton, VoiceSourcesShown && dev);
    }

    private IEnumerable<NodeBase> VoiceSourcesNodes()
    {
        NodeBase?[] nodes = [_vsrcBackButton, _vsrcTitle, _vsrcVoicePackTitle, _vpPanel, _vsrcGameVoiceTitle, _gvPanel];
        return nodes.OfType<NodeBase>();
    }

    private void AddVoiceSourcesNodes()
    {
        foreach (var node in VoiceSourcesNodes()) AddNode(node);
        if (_gvCharactersButton != null) AddNode(_gvCharactersButton);
    }

    private void ResetVoiceSourcesState() => _vsrcBackRequested = false;

    private void ApplyVoiceSourcesVisibility(bool visible)
    {
        foreach (var node in VoiceSourcesNodes()) SetVisible(node, visible);
        SetVisible(_gvCharactersButton, visible && DeveloperModeView.ShowsDevControls(_config));
    }

    private void OnVoiceSourcesBackClick() => _vsrcBackRequested = true;

    /// <summary>Per frame while the Voices tab is shown.</summary>
    private void UpdateVoiceSources()
    {
        if (!_vsrcBackRequested) return;
        _vsrcBackRequested = false;
        if (_voicesLevel == VoicesLevel.Sources) ShowVoicesList();
    }

    private void ScrollVoiceSources(int position)
    {
        if (_vpPanel != null) _vpPanel.ScrollPosition = position;
        if (_gvPanel != null) _gvPanel.ScrollPosition = position;
    }
}
