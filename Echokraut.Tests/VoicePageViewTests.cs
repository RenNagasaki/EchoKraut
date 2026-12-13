using System;
using System.Collections.Generic;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class VoicePageViewTests
{
    private static readonly string[] Keys = ["Female_Elezen_Ysayle", "Male_Hyur_Alphinaud", "Male_Roegadyn_Gerolt"];

    private static EchokrautVoice Voice(string key) => new() { BackendVoice = key, voiceName = key };

    [Fact]
    public void HeaderText_NarratorGetsTheMark_OtherVoicesOnlyTheName()
    {
        var narrator = Voice("Male_Hyur_Alphinaud");
        var other = Voice("Female_Elezen_Ysayle");

        Assert.Equal("Alphinaud (Narrator)", VoicePageView.HeaderText(narrator, "Male_Hyur_Alphinaud", "Narrator"));
        Assert.Equal("Ysayle", VoicePageView.HeaderText(other, "Male_Hyur_Alphinaud", "Narrator"));
        Assert.Equal("Alphinaud", VoicePageView.HeaderText(narrator, "", "Narrator"));
    }

    [Theory]
    [InlineData("Male_Roegadyn_Gerolt", 1, "Female_Elezen_Ysayle")]
    [InlineData("Female_Elezen_Ysayle", -1, "Male_Roegadyn_Gerolt")]
    [InlineData("male_hyur_alphinaud", 1, "Male_Roegadyn_Gerolt")]
    [InlineData("Male_Lalafell_Gone", 1, "Female_Elezen_Ysayle")]
    [InlineData(null, -1, "Female_Elezen_Ysayle")]
    public void NeighborKey_WrapsAndStartsAtTheFirstKeyForAnUnknownOne(string? key, int delta, string expected)
        => Assert.Equal(expected, VoicePageView.NeighborKey(Keys, key, delta));

    [Fact]
    public void NeighborKey_EmptySnapshot_IsNull() => Assert.Null(VoicePageView.NeighborKey([], "Male_Hyur_Alphinaud", 1));

    [Fact]
    public void IndexOf_IgnoresCase_MinusOneWhenMissing()
    {
        Assert.Equal(2, VoicePageView.IndexOf(Keys, "MALE_ROEGADYN_GEROLT"));
        Assert.Equal(-1, VoicePageView.IndexOf(Keys, "Male_Lalafell_Gone"));
        Assert.Equal(-1, VoicePageView.IndexOf(Keys, null));
    }

    [Fact]
    public void Resolve_FindsTheNewInstanceAfterAListReplace_IgnoringCase()
    {
        var before = new List<EchokrautVoice> { Voice("Male_Hyur_Alphinaud") };
        var after = new List<EchokrautVoice> { Voice("Female_Elezen_Ysayle"), Voice("Male_Hyur_Alphinaud") };

        var resolved = VoicePageView.Resolve(after, "male_hyur_alphinaud");

        Assert.Same(after[1], resolved);
        Assert.NotSame(before[0], resolved);
    }

    [Fact]
    public void Resolve_GoneOrEmptyKey_IsNull()
    {
        var voices = new List<EchokrautVoice> { Voice("Male_Hyur_Alphinaud") };

        Assert.Null(VoicePageView.Resolve(voices, "Male_Roegadyn_Gerolt"));
        Assert.Null(VoicePageView.Resolve(voices, ""));
        Assert.Null(VoicePageView.Resolve(voices, null));
    }

    [Fact]
    public void AllRaces_TrueOnlyWithEveryRaceOfTheList()
    {
        var outside = (NpcRaces)999;
        var every = Voice("a");
        every.AllowedRaces = Constants.RACELIST.ToList();
        var everyPlusOutside = Voice("b");
        everyPlusOutside.AllowedRaces = Constants.RACELIST.Append(outside).ToList();
        var oneMissing = Voice("c");
        oneMissing.AllowedRaces = Constants.RACELIST.Where(r => r != NpcRaces.Viera).ToList();

        Assert.True(VoicePageView.AllRaces(every));
        Assert.True(VoicePageView.AllRaces(everyPlusOutside));
        Assert.False(VoicePageView.AllRaces(oneMissing));
        Assert.False(VoicePageView.AllRaces(Voice("d")));
    }

    [Fact]
    public void GendersAndRacesText_InListOrderRegardlessOfInsertionOrder()
    {
        var voice = Voice("a");
        voice.AllowedGenders = [Genders.Female, Genders.None];
        voice.AllowedRaces = [NpcRaces.Viera, NpcRaces.Hyur, NpcRaces.Elezen];

        Assert.Equal("None,Female", VoicePageView.GendersText(voice));
        Assert.Equal("Hyur,Elezen,Viera", VoicePageView.RacesText(voice));
        Assert.Equal("", VoicePageView.GendersText(Voice("b")));
    }

    [Theory]
    [InlineData("Male_Hyur_Alphinaud", "male_hyur_alphinaud", true)]
    [InlineData("Male_Hyur_Alphinaud", "Female_Elezen_Ysayle", false)]
    [InlineData(null, "Male_Hyur_Alphinaud", false)]
    [InlineData("Male_Hyur_Alphinaud", null, false)]
    [InlineData("", "", false)]
    public void IsPlayingThis_ComparesKeysIgnoringCase(string? testingKey, string? key, bool expected)
        => Assert.Equal(expected, VoicePageView.IsPlayingThis(testingKey, key));

    [Fact]
    public void SampleLabelKey_StopWhilePlayingThis()
    {
        Assert.Equal("Stop", VoicePageView.SampleLabelKey(true));
        Assert.Equal("Play voice sample", VoicePageView.SampleLabelKey(false));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void CanPlaySample_NeedsLiveGenerationAndAVoice(bool liveGeneration, bool hasVoice, bool expected)
        => Assert.Equal(expected, VoicePageView.CanPlaySample(liveGeneration, hasVoice));
}
