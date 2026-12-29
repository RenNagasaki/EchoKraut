using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

[Collection(LocOverrideCollection.Name)]
public class E2eLayoutChecksTests
{
    private static readonly Vector4 Gold = EngineChoiceView.SelectedTextRgba;
    private static readonly Vector4 Plain = new(0.9f, 0.9f, 0.9f, 1f);
    private static readonly string[] Modes = ["Local TTS", "Remote Server", "Audio Files Only"];

    /// <summary>A text drawn at its node's left edge, inside the window of <see cref="Cut"/> (x 100 to 500).</summary>
    private static OwnedWindowText T(string text, float x = 110, float y = 0, float node = 200, float draw = 50, bool ellipsis = false) =>
        new(text, node, draw, false, x, y, 18, 14, Ellipsis: ellipsis);

    private static OwnedWindowText Short(string text) => T(text, ellipsis: true);

    private static E2eCutResult Cut(params OwnedWindowText[] texts) => Cut(E2eShownTexts.ForCurrentLanguage(), texts);

    private static E2eCutResult Cut(E2eShownTexts shown, params OwnedWindowText[] texts) =>
        E2eLayoutChecks.Cut(Window(texts), shown);

    private static OwnedWindowState Window(OwnedWindowText[] texts) =>
        new("w", true, true, new Vector2(100, 0), new Vector2(400, 300), new Vector2(1920, 1080), texts);

    // ── cut ────────────────────────────────────────────────────────────────

    [Fact]
    public void Cut_LabelThatEndsWithDotsItself_IsComplete_ItsShortenedFormIsCut()
    {
        Assert.Contains("Generating voice clips...", Loc.Keys);

        var result = Cut(Short("Generating voice clips..."), Short("Generating voi..."), Short("Generating voi\u2026"));

        Assert.Equal(["'Generating voi...' shortened from 'Generating voice clips...'",
            "'Generating voi\u2026' shortened from 'Generating voice clips...'"], result.Findings);
        Assert.Empty(result.Unjudged);
    }

    [Fact]
    public void Cut_ShortenedNameAndUnknownText_NoFinding_ButNamed()
    {
        var result = Cut(Short("Echokraut Selftest 001 of the very long na..."), Short("..."));

        Assert.Empty(result.Findings);
        Assert.Equal(["'Echokraut Selftest 001 of the very long na...'", "'...'"], result.Unjudged);
    }

    [Fact]
    public void Cut_TextWithDotsInANodeWithoutTheEllipsisFlag_IsWhole()
    {
        var result = Cut(T("Generating voi..."));

        Assert.Empty(result.Findings);
        Assert.Empty(result.Unjudged);
    }

    [Theory]
    [InlineData(ClientLanguage.English)]
    [InlineData(ClientLanguage.French)]
    [InlineData(ClientLanguage.Japanese)]
    [InlineData(ClientLanguage.German)]
    public void Cut_ShortenedRaceGenderCell_OfTheShownLanguage(ClientLanguage language)
    {
        using var _ = Loc.Override(language);
        var cell = CharacterListView.RaceGenderText(Genders.Female, NpcRaces.Roegadyn);
        var race = Loc.S(nameof(NpcRaces.Roegadyn));

        var result = Cut(Short(cell), Short(race + " - ..."));

        var finding = Assert.Single(result.Findings);
        Assert.StartsWith($"'{race} - ...' shortened from '{race} - ", finding);
    }

    [Fact]
    public void Cut_FormattedText_ByItsFixedStart()
    {
        var shown = E2eShownTexts.From(["Version {0}", "Scanning {0} for dialogs...", "{0} / {1} clips"]);

        var result = Cut(shown, Short("Version 0.21..."), Short("Scanning Gridania for dialogs..."), Short("Scanning Grid..."), Short("12 / 24 cl..."));

        Assert.Equal(["'Version 0.21...' shortened from 'Version {0}'", "'Scanning Grid...' shortened from 'Scanning {0} for dialogs...'"], result.Findings);
        Assert.Equal(["'12 / 24 cl...'"], result.Unjudged);
    }

    [Fact]
    public void Cut_FoldToggle_IsJudgedWithoutItsMark()
    {
        var result = Cut(E2eShownTexts.From(["Advanced"]), Short("[+] Advanced"), Short("[-] Adva..."));

        Assert.Equal(["'[-] Adva...' shortened from 'Advanced'"], result.Findings);
    }

    [Fact]
    public void Cut_TooWideOrTooTallText_NamedWithItsSizes_VerbatimTextLeftOut()
    {
        var result = Cut(T("Reload voices", node: 60, draw: 90), T("a log row", node: 60, draw: 90) with { Verbatim = true },
            new OwnedWindowText("two lines", 200, 150, true, 110, 0, 20, 40));

        Assert.Equal(["'Reload voices' cut off (90 px text in 60 px)", "'two lines' cut off (40 px high text in 20 px)"], result.Findings);
    }

    [Fact]
    public void Cut_SidesOfThePanelCount_AboveAndBelowIsScrolledAway()
    {
        var panel = new ProbeRect(120, 50, 200, 100);
        OwnedWindowText In(string text, float x, float y, float draw = 50) => T(text, x, y, draw: draw) with { Clip = panel, InClip = false };

        var result = Cut(In("right", 280, 60), In("left", 110, 60), In("above", 130, 0), In("below", 130, 400), In("wide node", 200, 60));

        Assert.Equal(["'right' reaches 10 px past the right edge of its panel", "'left' reaches 10 px past the left edge of its panel"], result.Findings);
    }

    [Fact]
    public void Cut_TextPastTheWindowEdge_JudgedWhereItsLettersAre()
    {
        // The same node (420 to 620, window ends at 500): the left-aligned text fits, the right-aligned one does not.
        var result = Cut(T("fits", 420), T("cut", 420) with { DrawX = 570 });

        Assert.Equal(["'cut' reaches 120 px past the right edge of the window"], result.Findings);
    }

    [Fact]
    public void Cut_SubtitleWiderThanItsNode_NoFinding_UnlessItLeavesTheWindow()
    {
        const string subtitle = "Echokraut v0.21.0.0";
        E2eCutResult Judge(params OwnedWindowText[] texts) => E2eLayoutChecks.Cut(Window(texts), E2eShownTexts.ForCurrentLanguage(), subtitle);

        Assert.Equal(["'other' cut off (120 px text in 46 px)"], Judge(T(subtitle, node: 46, draw: 120), T("other", node: 46, draw: 120)).Findings);
        Assert.Equal(["'Echokraut v0.21.0.0' reaches 20 px past the right edge of the window"], Judge(T(subtitle, 400, node: 46, draw: 120)).Findings);
    }

    // ── overlaps ───────────────────────────────────────────────────────────

    [Fact]
    public void Overlaps_LettersOverEachOther_NamedOnce_ScrolledAwayTextsLeftOut()
    {
        var problem = E2eLayoutChecks.Overlaps([T("Name", 0, draw: 80), T("Race - gender", 70), T("hidden", 0) with { InClip = false }]);

        Assert.Equal("'Name' at (0,0) 80x18 overlaps 'Race - gender' at (70,0) 50x18", problem);
    }

    [Fact]
    public void Overlaps_WideNodesWithShortTexts_AreApart()
    {
        Assert.Null(E2eLayoutChecks.Overlaps([T("Name", 0, node: 300), T("100%", 0, node: 300) with { DrawX = 250 }, T("next row", 0, 24)]));
    }

    [Fact]
    public void Overlaps_TextWhoseNodeLeavesThePanelButNotItsLetters_IsJudged()
    {
        var panel = new ProbeRect(0, 0, 150, 100);

        var problem = E2eLayoutChecks.Overlaps([T("a", 0) with { InClip = false, Clip = panel }, T("b", 20) with { InClip = false, Clip = panel }]);

        Assert.Equal("'a' at (0,0) 50x18 overlaps 'b' at (20,0) 50x18", problem);
    }

    // ── header ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(ClientLanguage.English)]
    [InlineData(ClientLanguage.French)]
    [InlineData(ClientLanguage.Japanese)]
    [InlineData(ClientLanguage.German)]
    public void Header_WithEachState_PassesAndNamesTheState(ClientLanguage language)
    {
        using var _ = Loc.Override(language);
        foreach (var key in E2eLayoutChecks.StatusKeys)
        {
            var status = Loc.S(key);

            var read = E2eLayoutChecks.HeaderProblem([T(Loc.S("Local instance"), 0), T("other line", 0, 40), T(status, 220, 2)]);

            Assert.Null(read.Problem);
            Assert.Equal(status, read.Status);
        }
    }

    [Fact]
    public void Header_ShortenedStatus_MissingStatus_MissingHeader_Fail()
    {
        Assert.Equal("'Backend: onl...' next to 'Local instance' is no complete engine status",
            E2eLayoutChecks.HeaderProblem([T("Local instance", 0), T("Backend: onl...", 220)]).Problem);
        Assert.Equal("no engine status next to 'Local instance'",
            E2eLayoutChecks.HeaderProblem([T("Local instance", 0), T("Backend: online", 220, 40)]).Problem);
        Assert.Equal("header 'Local instance' not shown", E2eLayoutChecks.HeaderProblem([T("Backend: online", 220)]).Problem);
    }

    [Fact]
    public void Header_StatusDrawnOverTheHeader_OrPastItsPanel_Fails()
    {
        Assert.Equal("'Local instance' overlaps its status 'Backend: online'",
            E2eLayoutChecks.HeaderProblem([T("Local instance", 0, draw: 100), T("Backend: online", 90)]).Problem);
        Assert.Equal("'Backend: online' reaches 20 px past the right edge of its panel",
            E2eLayoutChecks.HeaderProblem([T("Local instance", 0), T("Backend: online", 220) with { Clip = new ProbeRect(0, 0, 250, 100) }]).Problem);
    }

    [Fact]
    public void StatusKeys_AreEveryStateTheStatusViewCanShow()
    {
        bool[] flags = [false, true];
        bool?[] reachable = [null, false, true];
        var states =
            from live in flags
            from unsupported in flags
            from type in Enum.GetValues<AlltalkInstanceType>()
            from reach in reachable
            select EngineStatusView.For(new EngineStatusInput(live, TTSBackends.EchokrauTTS, type, reach, true, false, false, false, false,
                false, null, null, LocalHostingUnsupported: unsupported)).StateText;

        Assert.Equal(E2eLayoutChecks.StatusKeys.Order(StringComparer.Ordinal), states.Distinct().Order(StringComparer.Ordinal));
    }

    // ── mode colours ───────────────────────────────────────────────────────

    private static OwnedWindowText Mode(string label, Vector4? color, float? opacity) => T(label) with { Color = color, Opacity = opacity };

    private static OwnedWindowText[] Row((Vector4 Color, float Opacity) local, (Vector4 Color, float Opacity) remote, (Vector4 Color, float Opacity) none) =>
        [Mode(Modes[0], local.Color, local.Opacity), Mode(Modes[1], remote.Color, remote.Opacity), Mode(Modes[2], none.Color, none.Opacity)];

    private static string? Colours(OwnedWindowText[] row, bool locked = false, string[]? dimmable = null, string selected = "Local TTS") =>
        E2eLayoutChecks.ModeColours(row, Modes, selected, locked, dimmable ?? Modes);

    [Fact]
    public void ModeColours_Idle_OnlyTheSelectedIsGold()
    {
        // 0.83 / 0.69 / 0.42 as the game stores it, one byte per channel.
        var stored = ProbeGeometry.Color(211, 175, 107, 255);

        Assert.Null(Colours(Row((stored, 1f), (Plain, 1f), (Plain, 1f))));
        Assert.Equal("'Local TTS' is selected but not gold; 'Remote Server' is gold", Colours(Row((Plain, 1f), (Gold, 1f), (Plain, 1f))));
        Assert.Equal("'Remote Server' is gold", Colours(Row((Gold, 1f), (Gold, 1f), (Plain, 1f))));
    }

    [Fact]
    public void ModeColours_NearlyGold_IsNotGold()
    {
        Assert.Equal("'Local TTS' is selected but not gold", Colours(Row((Gold - new Vector4(0.01f, 0, 0, 0), 1f), (Plain, 1f), (Plain, 1f))));
    }

    [Fact]
    public void ModeColours_Locked_AllGreyedNoneGold()
    {
        Assert.Null(Colours(Row((Plain, 0.24f), (Plain, 0.4f), (Plain, 0.5f)), locked: true));
        Assert.Equal("'Local TTS' is gold", Colours(Row((Gold, 0.24f), (Plain, 0.24f), (Plain, 0.24f)), locked: true));
        Assert.Equal("'Remote Server' is not greyed (opacity 1.00)", Colours(Row((Plain, 0.24f), (Plain, 1f), (Plain, 0.24f)), locked: true));
    }

    [Fact]
    public void ModeColours_GreyedWhileIdle_Fails()
    {
        Assert.Equal("'Audio Files Only' is greyed (opacity 0.60)", Colours(Row((Gold, 1f), (Plain, 1f), (Plain, 0.6f))));
    }

    [Fact]
    public void ModeColours_LocalGreyedForGood_FailsOnlyWhenItIsDimmable()
    {
        var row = Row((Plain, 0.24f), (Gold, 1f), (Plain, 1f));

        Assert.Null(Colours(row, dimmable: [Modes[1], Modes[2]], selected: Modes[1]));
        Assert.Equal("'Local TTS' is greyed (opacity 0.24)", Colours(row, selected: Modes[1]));
    }

    [Fact]
    public void ModeColours_MissingLabelOrUnreadColour_IsNeverAPass()
    {
        Assert.Equal("'Local TTS' not shown; colour of 'Remote Server' not read; colour of 'Audio Files Only' not read",
            Colours([Mode(Modes[1], null, 1f), Mode(Modes[2], Plain, null)]));
    }
}
