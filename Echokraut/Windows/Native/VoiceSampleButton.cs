using System;
using System.Numerics;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using KamiToolKit.UI.Nodes.ComponentNode;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The "Play voice sample" button of the voice page and the character page: one <see cref="TextButtonNode"/> wide
/// enough for both labels, driven by a <see cref="VoiceSampleController"/>. Label and enabled state are written in
/// <see cref="Update"/> (frame thread) and only when they change. Disposing releases the controller; the node belongs
/// to the window.
/// </summary>
internal sealed class VoiceSampleButton : IDisposable
{
    private readonly VoiceSampleController _controller;
    private string? _labelShown;
    private bool _liveGeneration;

    public TextButtonNode Node { get; }

    /// <summary>Framework thread (builds a node).</summary>
    public VoiceSampleButton(VoiceSampleController controller, float minWidth)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        var play = Loc.S(VoicePageView.PlaySampleLabel);
        Node = new TextButtonNode { Size = new Vector2(minWidth, 24), String = play };
        var width = Math.Max(Node.LabelNode.GetTextDrawSize(play).X,
            Node.LabelNode.GetTextDrawSize(Loc.S(VoicePageView.StopSampleLabel)).X) + 36;
        if (width > minWidth) Node.Size = new Vector2(width, 24);
        Node.OnClick = OnClick;
    }

    public void StopIfOwn() => _controller.StopIfOwn();

    /// <summary>Frame thread, once per frame while the button's page is shown.</summary>
    public void Update(bool liveGeneration)
    {
        _liveGeneration = liveGeneration;
        _controller.Update();
        if (_controller.Dirty) _labelShown = null;
        var label = Loc.S(_controller.LabelKey);
        if (_labelShown != label)
        {
            _labelShown = label;
            Node.String = label;
        }
        Dim(Node, _controller.IsEnabled(liveGeneration));
    }

    public void Dispose() => _controller.Dispose();

    private void OnClick() => _controller.Click(_liveGeneration);
}
