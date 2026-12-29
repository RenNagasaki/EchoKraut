using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using static Echokraut.Services.SelfTest.E2e.E2eUiChecks;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>A translated text with placeholders: its fixed start and the pattern of the whole text.</summary>
public sealed record E2eShownFormat(string Shown, string Start, Regex Whole)
{
    /// <summary>Only then can a shown text with dots at its end be this format in full.</summary>
    public bool EndsWithDots => EllipsisStem(Shown) != null;
}

/// <summary>
/// Every label a window can show in one language: <see cref="Complete"/> texts (plain translations and the race and gender
/// cells) and <see cref="Formats"/> whose fixed start has a letter (without one nothing can be recognized).
/// </summary>
public sealed record E2eShownTexts(IReadOnlySet<string> Complete, IReadOnlyList<E2eShownFormat> Formats)
{
    private static readonly Regex Placeholder = new(@"\{\d+(?::[^}]*)?\}", RegexOptions.CultureInvariant);

    /// <summary>The texts of the language <see cref="Loc.S"/> answers in now.</summary>
    public static E2eShownTexts ForCurrentLanguage() => From(Loc.Keys.Select(Loc.S).Concat(
        from race in Enum.GetValues<NpcRaces>()
        from gender in Enum.GetValues<Genders>()
        select CharacterListView.RaceGenderText(gender, race)));

    internal static E2eShownTexts From(IEnumerable<string> shown)
    {
        var complete = new HashSet<string>(StringComparer.Ordinal);
        var formats = new List<E2eShownFormat>();
        foreach (var text in shown.Where(t => t.Length > 0).Distinct(StringComparer.Ordinal))
        {
            var fixedParts = Placeholder.Split(text);
            if (fixedParts.Length == 1) complete.Add(text);
            else if (fixedParts[0].Any(char.IsLetter))
                formats.Add(new E2eShownFormat(text, fixedParts[0],
                    new Regex("^" + string.Join(".*", fixedParts.Select(Regex.Escape)) + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant)));
        }
        return new E2eShownTexts(complete, formats);
    }
}

/// <summary>Cut labels, and shortened texts that match no label (data like a name, or a composed text).</summary>
public sealed record E2eCutResult(IReadOnlyList<string> Findings, IReadOnlyList<string> Unjudged);

/// <summary>
/// The layout and colour judgements of the E2E stage <c>ui</c> (plan 2026-12-29-e2e-ui-layout-click-voiceless) over what
/// the window probe reports, kept apart from the game so they are unit-tested: labels cut off, texts drawn over each other,
/// the "Local instance" header with its status, the colours of the mode buttons.
/// </summary>
public static class E2eLayoutChecks
{
    /// <summary>A dimmed control is at <c>NodeState.DisabledAlpha</c> (0.4) or below, an enabled one at 1.</summary>
    internal const float GreyedAtMost = 0.5f;
    internal const float IdleAbove = 0.9f;

    /// <summary>Every state text of <see cref="EngineStatusView"/> (Loc keys).</summary>
    internal static readonly string[] StatusKeys =
        ["Backend: online", "Backend: offline", "Backend: checking...", "Audio Files Only", HostPlatformRules.LocalUnsupportedStatus];

    private const string LocalHeaderKey = "Local instance";

    /// <summary>
    /// The texts of a window that are cut off: wider or taller than their node, shortened by the node itself although they
    /// are a label of <paramref name="shown"/>, or drawn past the left or right edge of their panel or the window. Above or below
    /// the panel is scrolled away, no finding. Verbatim texts stay out. <paramref name="subtitle"/> (title bar) is drawn whole past
    /// its narrow node, so only the window edge counts for it.
    /// </summary>
    public static E2eCutResult Cut(OwnedWindowState window, E2eShownTexts shown, string? subtitle = null)
    {
        var findings = new List<string>();
        var unjudged = new List<string>();
        foreach (var t in window.Texts.Where(t => !t.Verbatim))
        {
            if (t.Text != subtitle && SizeCut(t) is { } size) findings.Add(size);
            else if (Shortened(t, shown) is { } shortened) (shortened.Label == null ? unjudged : findings).Add(shortened.Text);
            else if (SideCut(t, window) is { } side) findings.Add(side);
        }
        return new E2eCutResult(findings.Distinct(StringComparer.Ordinal).ToList(), unjudged.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>Pairs of texts inside their panel whose letters are drawn over each other, null without one.</summary>
    public static string? Overlaps(IReadOnlyList<OwnedWindowText> texts)
    {
        var drawn = texts.Where(t => t.InClip || t.Clip != null && ProbeGeometry.Inside(t.DrawnRect, t.Clip))
            .Select(t => t with { ScreenX = t.DrawnRect.X, NodeWidth = t.DrawWidth, DrawX = null }).ToList();
        return OverlapProblem(Enumerable.Range(0, drawn.Count).ToList(), drawn);
    }

    /// <summary>
    /// "Local instance" and an engine state (<see cref="StatusKeys"/>) to its right on the same line, both uncut and apart.
    /// <c>Status</c> = the state seen.
    /// </summary>
    public static (string? Problem, string? Status) HeaderProblem(IReadOnlyList<OwnedWindowText> texts)
    {
        var header = Loc.S(LocalHeaderKey);
        if (texts.FirstOrDefault(t => t.Text == header) is not { } label) return ($"header {Quote(header)} not shown", null);
        var beside = texts.Where(t => SameLine(t, label) && t.DrawnRect.X > label.DrawnRect.X).OrderBy(t => t.DrawnRect.X).ToList();
        if (beside.Count == 0) return ($"no engine status next to {Quote(header)}", null);
        var states = StatusKeys.Select(Loc.S).ToHashSet(StringComparer.Ordinal);
        if (beside.FirstOrDefault(t => states.Contains(t.Text)) is not { } status)
            return ($"{Quote(beside[0].Text)} next to {Quote(header)} is no complete engine status", null);

        var problems = new[] { label, status }.Select(t => SizeCut(t) ?? SideCut(t, null)).OfType<string>().ToList();
        if (ProbeGeometry.Overlap(label.DrawnRect, status.DrawnRect)) problems.Add($"{Quote(header)} overlaps its status {Quote(status.Text)}");
        return (problems.Count == 0 ? null : string.Join("; ", problems), status.Text);
    }

    /// <summary>
    /// The mode buttons' look. Idle: exactly <paramref name="selected"/> has the gold text colour and no button is greyed;
    /// <paramref name="locked"/>: every button is greyed and none is gold. A label missing in <paramref name="dimmable"/> is
    /// greyed for good on this host: its opacity is not judged and it is never gold.
    /// </summary>
    public static string? ModeColours(IReadOnlyList<OwnedWindowText> texts, IReadOnlyList<string> labels, string selected, bool locked,
        IReadOnlyCollection<string> dimmable)
    {
        var problems = new List<string>();
        foreach (var label in labels)
        {
            if (texts.Where(t => t.Text == label).MinBy(t => t.ScreenY) is not { } text)
            {
                problems.Add($"{Quote(label)} not shown");
                continue;
            }
            if (text.Color is not { } color || text.Opacity is not { } opacity)
            {
                problems.Add($"colour of {Quote(label)} not read");
                continue;
            }
            var judged = dimmable.Contains(label);
            var wantsGold = !locked && judged && label == selected;
            if (IsGold(color) != wantsGold) problems.Add(wantsGold ? $"{Quote(label)} is selected but not gold" : $"{Quote(label)} is gold");
            if (!judged) continue;
            if (locked && opacity > GreyedAtMost) problems.Add($"{Quote(label)} is not greyed ({Opacity(opacity)})");
            if (!locked && opacity <= IdleAbove) problems.Add($"{Quote(label)} is greyed ({Opacity(opacity)})");
        }
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    private static bool IsGold(Vector4 color)
    {
        const float step = 1f / 255f + 0.0001f;
        var off = Vector4.Abs(color - EngineChoiceView.SelectedTextRgba);
        return off.X <= step && off.Y <= step && off.Z <= step && off.W <= step;
    }

    private static string? SideCut(OwnedWindowText t, OwnedWindowState? window)
    {
        var drawn = t.DrawnRect;
        return t.Clip is { } clip && Past(drawn, clip.X, clip.Right) is { } panel ? $"{Quote(t.Text)} reaches {panel} edge of its panel"
            : window != null && Past(drawn, window.Position.X, window.Position.X + window.Size.X) is { } edge ? $"{Quote(t.Text)} reaches {edge} edge of the window"
            : null;
    }

    private static string? Past(ProbeRect drawn, float left, float right) =>
        drawn.Right > right + ProbeGeometry.Slack ? $"{drawn.Right - right:0} px past the right"
        : drawn.X < left - ProbeGeometry.Slack ? $"{left - drawn.X:0} px past the left"
        : null;

    /// <summary>What an ellipsis node made of a longer text; null when it shows its text whole. Label = what it should read, null for no known one.</summary>
    private static (string Text, string? Label)? Shortened(OwnedWindowText t, E2eShownTexts shown)
    {
        if (!t.Ellipsis) return null;
        var text = WithoutFoldMark(t.Text);
        if (EllipsisStem(text)?.TrimEnd() is not { } stem || shown.Complete.Contains(text) || shown.Formats.Any(f => f.EndsWithDots && f.Whole.IsMatch(text))) return null;
        var label = stem.Length == 0 ? null
            : shown.Complete.Where(c => c.Length > stem.Length && c.StartsWith(stem, StringComparison.Ordinal)).MinBy(c => c, StringComparer.Ordinal)
              ?? shown.Formats.FirstOrDefault(f => stem.StartsWith(f.Start, StringComparison.Ordinal) || f.Start.StartsWith(stem, StringComparison.Ordinal))?.Shown;
        return label == null ? (Quote(t.Text), null) : ($"{Quote(t.Text)} shortened from {Quote(label)}", label);
    }

    private static string WithoutFoldMark(string text) =>
        text.StartsWith(E2eBackendTab.CollapsedMark + " ", StringComparison.Ordinal) || text.StartsWith(E2eBackendTab.ExpandedMark + " ", StringComparison.Ordinal)
            ? text[(E2eBackendTab.CollapsedMark.Length + 1)..]
            : text;

    private static bool SameLine(OwnedWindowText a, OwnedWindowText b) =>
        !ReferenceEquals(a, b) && Math.Abs(a.ScreenY - b.ScreenY) <= Math.Max(a.NodeHeight, b.NodeHeight) / 2 + ProbeGeometry.Slack;

    private static string Opacity(float value) => string.Create(CultureInfo.InvariantCulture, $"opacity {value:0.00}");
}
