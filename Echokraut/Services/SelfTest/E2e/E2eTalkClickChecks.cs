using System;
using System.Globalization;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>Speaker and text of the dialogue the clicks of stage <c>talk-click</c> must leave alone.</summary>
public sealed record E2eTalkClickBaseline(string Speaker, string Text)
{
    private const int MaxText = 40;

    public static E2eTalkClickBaseline Of(TalkDialogueState state) => new(state.Speaker, state.Text);

    public override string ToString() => $"{Speaker}: \"{(Text.Length > MaxText ? Text[..MaxText] + "..." : Text)}\"";
}

/// <summary>How stage <c>talk-click</c> judges the dialogue after a click; null = right, else what is wrong.</summary>
public static class E2eTalkClickChecks
{
    public const string NotJudgedPrefix = "not judged, ";

    /// <summary>The dialogue still shows the baseline's speaker and text.</summary>
    public static string? Unchanged(E2eTalkClickBaseline baseline, TalkDialogueState now, string click)
    {
        if (!now.Visible) return $"{click} closed the dialogue ({baseline})";
        var shown = E2eTalkClickBaseline.Of(now);
        return shown == baseline ? null : $"{click} changed the dialogue from {baseline} to {shown}";
    }

    /// <summary>
    /// No dialogue line was cancelled. The epoch rises with every cancel, also when the line has already ended, which the
    /// line's queue state would not show.
    /// </summary>
    public static string? SameEpoch(long before, long after, string click) =>
        before == after ? null : string.Create(CultureInfo.InvariantCulture, $"{click} cancelled the dialogue line (epoch {before} -> {after})");

    /// <summary>The click on the dialogue box showed the next text; a closed dialogue proves nothing.</summary>
    public static string? Advanced(E2eTalkClickBaseline baseline, TalkDialogueState now)
    {
        if (!now.Visible) return NotJudged("the click on the dialogue box closed the dialogue instead of showing a next text");
        return now.Text.Length == 0 || E2eTalkClickBaseline.Of(now) == baseline
            ? $"the click on the dialogue box did not advance the dialogue ({baseline})"
            : null;
    }

    /// <summary>The text of a click that was not made or proves nothing.</summary>
    public static string NotJudged(string problem) =>
        problem.StartsWith(NotJudgedPrefix, StringComparison.Ordinal) ? problem : NotJudgedPrefix + problem;
}
