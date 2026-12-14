using System.Collections.Generic;
using System.Numerics;
using Echokraut.Enums;

namespace Echokraut.Helper.Functional;

/// <param name="TextColor">Null keeps the button's themed default text colour.</param>
public sealed record ChoiceButtonLook(Vector4? TextColor, bool Enabled);

/// <summary>
/// Engine selector rules shared by the Engine page and the first-time wizard: AllTalk is offered only
/// while it is the current engine, and leaving it needs a confirmation. Also the look of a radio-style
/// choice button (mode buttons, wizard engine buttons).
/// </summary>
public static class EngineChoiceView
{
    public static readonly Vector4 SelectedTextRgba = new(0.83f, 0.69f, 0.42f, 1f);

    private static readonly TTSBackends[] EchokrauTtsOnly = [TTSBackends.EchokrauTTS];
    private static readonly TTSBackends[] WithAllTalk = [TTSBackends.Alltalk, TTSBackends.EchokrauTTS];

    public static IReadOnlyList<TTSBackends> Offered(TTSBackends current) =>
        current == TTSBackends.Alltalk ? WithAllTalk : EchokrauTtsOnly;

    public static bool IsOffered(TTSBackends engine, TTSBackends current) =>
        engine == TTSBackends.EchokrauTTS || current == TTSBackends.Alltalk;

    /// <summary>True when the selector has a choice to offer; otherwise a plain engine line replaces it.</summary>
    public static bool SelectorShown(TTSBackends current) => Offered(current).Count > 1;

    public static bool NeedsConfirm(TTSBackends from, TTSBackends to) =>
        from == TTSBackends.Alltalk && to == TTSBackends.EchokrauTTS;

    public static bool ClickApplies(bool selected) => !selected;

    /// <summary>Product name, not localized.</summary>
    public static string Label(TTSBackends engine) => engine switch
    {
        TTSBackends.Alltalk => "AllTalk",
        _ => "EchokrauTTS",
    };

    /// <summary>Disabled wins over selected: a dimmed button is never gold.</summary>
    public static ChoiceButtonLook ChoiceLook(bool selected, bool enabled) => (selected, enabled) switch
    {
        (_, false) => new ChoiceButtonLook(null, false),
        (true, true) => new ChoiceButtonLook(SelectedTextRgba, true),
        _ => new ChoiceButtonLook(null, true),
    };
}
