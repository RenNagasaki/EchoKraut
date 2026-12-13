using System.Collections.Generic;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Xunit;

namespace Echokraut.Tests;

[Collection(LocOverrideCollection.Name)]
public class CharacterPageViewTests
{
    private static VoiceClipEntity Clip(int id) => new() { Id = id, OriginalText = $"Line {id}" };

    private static ClipGroup Group(QuestType questType, int saved, params int[] clipIds)
    {
        var clips = clipIds.Select(Clip).ToList();
        var facts = clipIds.ToDictionary(id => id, id => new ClipFacts(HasAudio: id % 2 == 0, IsGameVoice: id == 4));
        return new ClipGroup((int)questType, clips, facts, saved);
    }

    private static readonly List<ClipGroup> Groups =
    [
        Group(QuestType.MSQ, 1, 1, 2),
        Group(QuestType.SideQuest, 0, 3),
        Group(QuestType.None, 1, 4),
    ];

    private static string Describe(PageRow row)
        => row.IsHeader ? $"H{row.QuestType}{(row.Collapsed ? "+" : "-")}{row.Saved}/{row.Total}" : $"C{row.Clip!.Id}";

    [Fact]
    public void Flatten_NothingCollapsed_HeaderThenItsClipsInGroupOrder()
    {
        var rows = CharacterPageView.Flatten(Groups, new HashSet<int>());

        Assert.Equal(new[] { "H1-1/2", "C1", "C2", "H2-0/1", "C3", "H0-1/1", "C4" }, rows.Select(Describe));
    }

    [Fact]
    public void Flatten_CollapsedGroup_KeepsOnlyItsHeader()
    {
        var rows = CharacterPageView.Flatten(Groups, new HashSet<int> { (int)QuestType.MSQ, (int)QuestType.None });

        Assert.Equal(new[] { "H1+1/2", "H2-0/1", "C3", "H0+1/1" }, rows.Select(Describe));
    }

    [Fact]
    public void Flatten_ClipRowsCarryTheirFactsAndGroup()
    {
        var clip4 = CharacterPageView.Flatten(Groups, new HashSet<int>()).Single(r => r.Clip?.Id == 4);

        Assert.Equal(new ClipFacts(true, true), clip4.Facts);
        Assert.Equal((int)QuestType.None, clip4.QuestType);
    }

    [Fact]
    public void Flatten_HeaderCarriesTheQuestIcon()
    {
        var headers = CharacterPageView.Flatten(Groups, new HashSet<int>()).Where(r => r.IsHeader).Select(r => r.IconId);

        Assert.Equal(new[] { 71201u, 71221u, 61502u }, headers);
    }

    [Fact]
    public void Flatten_NoGroups_IsEmpty() => Assert.Empty(CharacterPageView.Flatten([], new HashSet<int>()));

    [Fact]
    public void DefaultCollapsed_AllButTheFirstGroup()
    {
        Assert.Equal(new HashSet<int> { (int)QuestType.SideQuest, (int)QuestType.None }, CharacterPageView.DefaultCollapsed(Groups));
        Assert.Empty(CharacterPageView.DefaultCollapsed([]));
    }

    [Theory]
    [InlineData(QuestType.MSQ, false, "Main Scenario")]
    [InlineData(QuestType.SideQuest, false, "Side Quest")]
    [InlineData(QuestType.Unlock, false, "Unlock / Class Quest")]
    [InlineData(QuestType.BeastTribe, false, "Beast Tribe")]
    [InlineData(QuestType.Repeatable, false, "Repeatable")]
    [InlineData(QuestType.Event, false, "Seasonal Event")]
    [InlineData(QuestType.None, false, "Non-Quest Dialog")]
    [InlineData(QuestType.MSQ, true, "Chat")]
    [InlineData(QuestType.None, true, "Chat")]
    public void GroupLabelKey_QuestTypeOrChatForPlayers(QuestType questType, bool isPlayer, string expected)
        => Assert.Equal(expected, CharacterPageView.GroupLabelKey((int)questType, isPlayer));

    [Fact]
    public void GroupLabelKeys_AreTranslated()
        => LocAssert.Translated(Enumerable.Range(0, 7).Select(q => CharacterPageView.GroupLabelKey(q, false)));

    [Theory]
    [InlineData(QuestType.None, 61502u)]
    [InlineData(QuestType.MSQ, 71201u)]
    [InlineData(QuestType.SideQuest, 71221u)]
    [InlineData(QuestType.Unlock, 71341u)]
    [InlineData(QuestType.BeastTribe, 71221u)]
    [InlineData(QuestType.Repeatable, 71261u)]
    [InlineData(QuestType.Event, 71221u)]
    [InlineData((QuestType)42, 61502u)]
    public void GroupIconId_MatchesTheQuestType(QuestType questType, uint expected)
        => Assert.Equal(expected, CharacterPageView.GroupIconId((int)questType));

    [Fact]
    public void GroupText_ShowsCollapseMarkLabelAndCount()
    {
        Assert.Equal("[-] Main Scenario  180 / 200",
            CharacterPageView.GroupText(PageRow.Header((int)QuestType.MSQ, false, 180, 200), isPlayer: false));
        Assert.Equal("[+] Chat  3 / 9",
            CharacterPageView.GroupText(PageRow.Header((int)QuestType.None, true, 3, 9), isPlayer: true));
    }

    [Fact]
    public void HeaderText_NameRaceGenderKind()
    {
        Assert.Equal("Alphinaud - Elezen - Male - NPC", CharacterPageView.HeaderText(
            new CharacterRow(1, "Alphinaud", Genders.Male, NpcRaces.Elezen, ClientLanguage.English, "", 0, 0, false),
            Npc()));
        Assert.Equal("Some Player - Player", CharacterPageView.HeaderText(
            new CharacterRow(2, "Some Player", Genders.None, NpcRaces.Unknown, ClientLanguage.English, "", 0, 0, true),
            Npc("Some Player", gender: Genders.None, race: NpcRaces.Unknown)));
    }

    [Fact]
    public void HeaderText_ShowsTheEffectiveRaceAndGender()
        => Assert.Equal("Alphinaud - Hyur - Female - NPC", CharacterPageView.HeaderText(
            new CharacterRow(1, "Alphinaud", Genders.Male, NpcRaces.Elezen, ClientLanguage.English, "", 0, 0, false),
            Npc(genderOverride: Genders.Female, raceOverride: NpcRaces.Hyur)));

    [Theory]
    [InlineData(1f, 100, "100%")]
    [InlineData(0f, 0, "0%")]
    [InlineData(1.234f, 123, "123%")]
    [InlineData(2.5f, 200, "200%")]
    [InlineData(-1f, 0, "0%")]
    public void VolumePercentAndText(float volume, int percent, string text)
    {
        Assert.Equal(percent, CharacterPageView.VolumePercent(volume));
        Assert.Equal(text, CharacterPageView.VolumeText(percent));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void CanUseGenerateButton_LiveGenerationOrOwnRunningBatch(bool liveGeneration, bool ownBatch, bool expected)
        => Assert.Equal(expected, CharacterPageView.CanUseGenerateButton(liveGeneration, ownBatch));

    [Theory]
    [InlineData(false, 3, true)]
    [InlineData(false, 0, false)]
    [InlineData(true, 3, false)]
    public void CanDeleteSaved_NeedsSavedClipsAndNoBatch(bool batchRunning, int saved, bool expected)
        => Assert.Equal(expected, CharacterPageView.CanDeleteSaved(batchRunning, saved));

    [Fact]
    public void PendingPick_AppliesTheLastStoredPickOnce()
    {
        var pick = new PendingPick();
        Assert.Null(pick.Take());

        pick.Store("Bob");
        pick.Store("Zed");

        Assert.True(pick.HasValue);
        Assert.Equal("Zed", pick.Take());
        Assert.False(pick.HasValue);
        Assert.Null(pick.Take());
    }

    [Fact]
    public void PendingPick_ClearDropsAStoredPick()
    {
        var pick = new PendingPick();
        pick.Store("Bob");
        pick.Clear();

        Assert.Null(pick.Take());
    }

    [Fact]
    public void CountText_VoiceClipsSavedOverTotal()
        => Assert.Equal("Voice clips - 212 / 240", CharacterPageView.CountText(212, 240));

    private static EchokrautVoice Voice(string file, Genders? gender = null, NpcRaces? race = null, bool isDefault = false)
        => new()
        {
            BackendVoice = file,
            voiceName = System.IO.Path.GetFileNameWithoutExtension(file),
            IsDefault = isDefault,
            AllowedGenders = gender is { } g ? [g] : [],
            AllowedRaces = race is { } r ? [r] : [],
        };

    private static NpcMapData Npc(string name = "Alphinaud", string assigned = "", Genders gender = Genders.Male,
        NpcRaces race = NpcRaces.Elezen, Genders? genderOverride = null, NpcRaces? raceOverride = null)
    {
        var npc = new NpcMapData(ObjectKind.EventNpc)
        {
            Name = name, Gender = gender, Race = race, GenderOverride = genderOverride, RaceOverride = raceOverride,
        };
        npc.voice = assigned;
        return npc;
    }

    [Fact]
    public void VoiceOptions_NoneFirst_ThenSelectableVoicesSortedByName()
    {
        var voices = new List<EchokrautVoice>
        {
            Voice("Male_Elezen_Zed.wav", Genders.Male, NpcRaces.Elezen),
            Voice("Female_Elezen_Ann.wav", Genders.Female, NpcRaces.Elezen),
            Voice("Male_Elezen_Bob.wav", Genders.Male, NpcRaces.Elezen),
            Voice("Narrator.wav", isDefault: true),
        };

        var options = CharacterPageView.VoiceOptions(voices, Npc());

        Assert.Equal(new[] { "(none)", "Bob", "Narrator", "Zed" }, options.Labels);
        Assert.Equal("(none)", options.Selected);
    }

    [Fact]
    public void VoiceOptions_FilterUsesTheEffectiveGenderAndRace()
    {
        var voices = new List<EchokrautVoice>
        {
            Voice("Male_Elezen_Bob.wav", Genders.Male, NpcRaces.Elezen),
            Voice("Female_Hyur_Ann.wav", Genders.Female, NpcRaces.Hyur),
        };

        var options = CharacterPageView.VoiceOptions(voices,
            Npc(genderOverride: Genders.Female, raceOverride: NpcRaces.Hyur));

        Assert.Equal(new[] { "(none)", "Ann" }, options.Labels);
    }

    [Fact]
    public void VoiceOptions_AssignedVoiceKeptEvenWhenTheFilterRejectsIt()
    {
        var voices = new List<EchokrautVoice>
        {
            Voice("Male_Elezen_Bob.wav", Genders.Male, NpcRaces.Elezen),
            Voice("Female_Hyur_Ann.wav", Genders.Female, NpcRaces.Hyur),
        };

        var options = CharacterPageView.VoiceOptions(voices, Npc(assigned: "female_hyur_ann.WAV"));

        Assert.Equal(new[] { "(none)", "Ann", "Bob" }, options.Labels);
        Assert.Equal("Ann", options.Selected);
    }

    [Fact]
    public void VoiceOptions_DuplicateNamesGetUniqueLabelsThatMapToTheirKeys()
    {
        var voices = new List<EchokrautVoice>
        {
            Voice("Male_All_NPC001.wav", Genders.Male, NpcRaces.Elezen),
            Voice("Male_All-Elder_NPC001.wav", Genders.Male, NpcRaces.Elezen),
        };

        var options = CharacterPageView.VoiceOptions(voices, Npc(assigned: "Male_All-Elder_NPC001.wav"));

        Assert.Equal(new[] { "(none)", "NPC001 (Male_All_NPC001)", "NPC001 (Male_All-Elder_NPC001)" }, options.Labels);
        Assert.Equal("NPC001 (Male_All-Elder_NPC001)", options.Selected);
        Assert.Equal("Male_All_NPC001.wav", options.KeyFor(options.Labels[1]));
        Assert.Equal("Male_All-Elder_NPC001.wav", options.KeyFor(options.Labels[2]));
    }

    [Fact]
    public void VoiceOptions_KeyForNoneIsEmpty_UnknownLabelIsNull_UnknownKeyShowsNone()
    {
        var options = CharacterPageView.VoiceOptions([Voice("Male_Elezen_Bob.wav", Genders.Male, NpcRaces.Elezen)],
            Npc(assigned: "Gone.wav"));

        Assert.Equal("", options.KeyFor("(none)"));
        Assert.Null(options.KeyFor("Nobody"));
        Assert.Null(options.KeyFor(null));
        Assert.Equal("(none)", options.Selected);
        Assert.Equal("Bob", options.LabelFor("Male_Elezen_Bob.wav"));
    }

    [Fact]
    public void IdentityOptions_MarksTheGameValueAndMapsLabelsBack()
    {
        var races = CharacterPageView.IdentityOptions(NpcRaces.Hyur);

        Assert.Equal("Unknown", races.Labels[0]);
        Assert.Equal("Hyur (game)", races.Labels[1]);
        Assert.Equal("Elezen", races.Labels[2]);
        Assert.Equal(System.Enum.GetValues<NpcRaces>().Length, races.Labels.Count);
        Assert.Equal(NpcRaces.Hyur, races.ValueFor("Hyur (game)"));
        Assert.Equal(NpcRaces.Elezen, races.ValueFor("Elezen"));
        Assert.Null(races.ValueFor("Hyur"));
        Assert.Null(races.ValueFor(null));
        Assert.Equal("Hyur (game)", races.LabelFor(NpcRaces.Hyur));
    }

    [Fact]
    public void IdentityOptions_Genders()
    {
        var genders = CharacterPageView.IdentityOptions(Genders.Female);

        Assert.Equal(new[] { "None", "Male", "Female (game)" }, genders.Labels);
        Assert.Equal(Genders.Male, genders.ValueFor("Male"));
    }

    [Fact]
    public void IdentityOptions_GermanClient_LabelsAreTranslatedAndMapBack()
    {
        using (Loc.Override(ClientLanguage.German))
        {
            var races = CharacterPageView.IdentityOptions(NpcRaces.Miqote);
            var genders = CharacterPageView.IdentityOptions(Genders.Male);

            Assert.Equal("Unbekannt", races.Labels[0]);
            Assert.Contains("Au Ra", races.Labels);
            Assert.Equal("Miqo'te " + Loc.S(CharacterPageView.GameMarkLabel), races.LabelFor(NpcRaces.Miqote));
            Assert.Equal(NpcRaces.AuRa, races.ValueFor("Au Ra"));
            Assert.Equal(new[] { "Keine", "M\u00e4nnlich " + Loc.S(CharacterPageView.GameMarkLabel), "Weiblich" }, genders.Labels);
            Assert.Equal(Genders.Female, genders.ValueFor("Weiblich"));
        }
    }

    [Fact]
    public void IdentityOptions_EveryRaceAndGenderHasATranslation()
    {
        LocAssert.Translated(System.Enum.GetNames<NpcRaces>());
        LocAssert.Translated(System.Enum.GetNames<Genders>());
    }

    [Fact]
    public void OverrideFor_GameValueIsNull_OtherValueIsTheOverride()
    {
        Assert.Null(CharacterPageView.OverrideFor(NpcRaces.Hyur, NpcRaces.Hyur));
        Assert.Equal(NpcRaces.Elezen, CharacterPageView.OverrideFor(NpcRaces.Hyur, NpcRaces.Elezen));
        Assert.Equal(Genders.Female, CharacterPageView.OverrideFor(Genders.Male, Genders.Female));
    }
}
