using System.Collections.Generic;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

/// <summary>
/// English keys of Settings > Storage and sharing > "Discard cached long lines" and its confirm window.
/// Shown through <see cref="Loc.S"/>; the formatted ones take the clip count.
/// </summary>
public static class LongLineCacheText
{
    public const string Explanation =
        "Older versions could save two long lines of one NPC under the same audio file, so a cached long line may " +
        "play the audio of a different line. Discarding removes these cached clips; they are generated again the " +
        "next time they play or through batch generation.";
    public const string Button = "Discard cached long lines";
    public const string ConfirmTitle = "Discard cached long lines?";
    public const string ConfirmBody =
        "{0} cached clip(s) of long lines are discarded. Their audio files are deleted and generated again the " +
        "next time the line plays or through batch generation.";
    public const string Confirm = "Discard";
    public const string Cancel = "Keep cached lines";
    public const string Running = "Discarding cached long lines...";
    public const string NoneFound = "No cached long lines to discard.";
    public const string Discarded = "Discarded {0} cached clip(s) of long lines.";

    public static IReadOnlyList<string> Keys { get; } =
        [Explanation, Button, ConfirmTitle, ConfirmBody, Confirm, Cancel, Running, NoneFound, Discarded];

    public static string Body(int clips) => string.Format(Loc.S(ConfirmBody), clips);

    public static string Result(int clips) => string.Format(Loc.S(Discarded), clips);
}
