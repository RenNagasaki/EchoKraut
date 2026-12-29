using System.Numerics;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public class E2eTalkClickChecksTests
{
    private static readonly E2eTalkClickBaseline Baseline = new("Tataru", "Welcome back.");

    private static TalkDialogueState Shown(string speaker, string text, bool visible = true) =>
        new(visible, speaker, text, new Vector2(1920, 1080), null, null, [], []);

    [Theory]
    [InlineData("Tataru", "Welcome back.", true, null)]
    [InlineData("Tataru", "Next.", true, "tab Engine changed the dialogue from Tataru: \"Welcome back.\" to Tataru: \"Next.\"")]
    [InlineData("Alphinaud", "Welcome back.", true, "tab Engine changed the dialogue from Tataru: \"Welcome back.\" to Alphinaud: \"Welcome back.\"")]
    [InlineData("Tataru", "Welcome back.", false, "tab Engine closed the dialogue (Tataru: \"Welcome back.\")")]
    public void Unchanged_NeedsTheSameSpeakerAndText(string speaker, string text, bool visible, string? expected) =>
        Assert.Equal(expected, E2eTalkClickChecks.Unchanged(Baseline, Shown(speaker, text, visible), "tab Engine"));

    [Theory]
    [InlineData(4, 4, null)]
    [InlineData(4, 5, "tab Engine cancelled the dialogue line (epoch 4 -> 5)")]
    public void SameEpoch_NamesTheClickThatCancelled(long before, long after, string? expected) =>
        Assert.Equal(expected, E2eTalkClickChecks.SameEpoch(before, after, "tab Engine"));

    [Theory]
    [InlineData("Tataru", "Next.", true, null)]
    [InlineData("Alphinaud", "Welcome back.", true, null)]
    [InlineData("Tataru", "Welcome back.", true, "the click on the dialogue box did not advance the dialogue (Tataru: \"Welcome back.\")")]
    [InlineData("Tataru", "", true, "the click on the dialogue box did not advance the dialogue (Tataru: \"Welcome back.\")")]
    [InlineData("", "", false, "not judged, the click on the dialogue box closed the dialogue instead of showing a next text")]
    public void Advanced_NeedsAnotherShownText(string speaker, string text, bool visible, string? expected) =>
        Assert.Equal(expected, E2eTalkClickChecks.Advanced(Baseline, Shown(speaker, text, visible)));

    [Theory]
    [InlineData("Shift is held", "not judged, Shift is held")]
    [InlineData("not judged, Shift is held", "not judged, Shift is held")]
    public void NotJudged_IsSaidOnce(string problem, string expected) => Assert.Equal(expected, E2eTalkClickChecks.NotJudged(problem));

    [Fact]
    public void Baseline_LongText_IsShortenedInTheReportOnly()
    {
        var a = new E2eTalkClickBaseline("T", new string('a', 41));

        Assert.Equal($"T: \"{new string('a', 40)}...\"", a.ToString());
        Assert.NotEqual(a, new E2eTalkClickBaseline("T", new string('a', 40) + "b"));
    }
}
