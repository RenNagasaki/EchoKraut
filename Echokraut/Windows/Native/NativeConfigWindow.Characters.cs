using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>The Characters top tab: until the characters page exists, one line and the way to the Voice Clip Manager.</summary>
public sealed unsafe partial class NativeConfigWindow
{
    private ScrollingListNode? _charactersPanel;
    private TextButtonNode? _charactersOpenVcmButton;

    private void BuildCharacters()
    {
        var rowW = _contentWidth - ScrollbarWidth;
        _charactersPanel = Panel(_topContentPos, _topContentSize);
        // Hidden until ShowTopPanel shows it, so the first show re-flows it.
        _charactersPanel.IsVisible = false;
        _charactersPanel.AddNode(Label(Loc.S(HomeView.CharactersHint), rowW));
        _charactersOpenVcmButton = Button(Loc.S(HomeView.OpenVoiceClipManagerLabel), 200, _toggleVoiceClipManager);
        _charactersPanel.AddNode(_charactersOpenVcmButton);
    }

    private void AddCharactersNodes() => AddNode(_charactersPanel!);

    private void ShowCharactersSection(bool visible)
    {
        if (_charactersPanel == null || _charactersPanel.IsVisible == visible) return;
        _charactersPanel.IsVisible = visible;
        if (visible) _charactersPanel.RecalculateLayout();
    }
}
