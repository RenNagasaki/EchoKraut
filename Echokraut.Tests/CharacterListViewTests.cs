using System.Collections.Generic;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Xunit;

namespace Echokraut.Tests;

[Collection(LocOverrideCollection.Name)]
public class CharacterListViewTests
{
    private static CharacterRow Row(int id, string name, string voice = "NPC001", int saved = 0, int total = 0,
        NpcRaces race = NpcRaces.Elezen, Genders gender = Genders.Male, bool isPlayer = false)
        => new(id, name, gender, race, ClientLanguage.English, voice, saved, total, isPlayer);

    private static readonly List<CharacterRow> Rows =
    [
        Row(1, "Thancred", "Hero_Thancred"),
        Row(2, "alisaie", "NPC042"),
        Row(3, "Alphinaud", "NPC001"),
    ];

    private static int[] Ids(IEnumerable<CharacterRow> rows) => rows.Select(r => r.CharacterId).ToArray();

    [Fact]
    public void Filter_EmptySearch_ReturnsAllSortedByNameIgnoringCase()
    {
        Assert.Equal(new[] { 2, 3, 1 }, Ids(CharacterListView.Filter(Rows, "")));
        Assert.Equal(new[] { 2, 3, 1 }, Ids(CharacterListView.Filter(Rows, null)));
    }

    [Fact]
    public void Filter_ByName_TrimmedAndCaseInsensitive()
    {
        Assert.Equal(new[] { 2, 3 }, Ids(CharacterListView.Filter(Rows, "  AL ")));
    }

    [Fact]
    public void Filter_ByVoiceDisplayName()
    {
        Assert.Equal(new[] { 2 }, Ids(CharacterListView.Filter(Rows, "npc042")));
        Assert.Equal(new[] { 1 }, Ids(CharacterListView.Filter(Rows, "hero_")));
    }

    [Fact]
    public void Filter_NoMatch_IsEmpty()
    {
        Assert.Empty(CharacterListView.Filter(Rows, "Urianger"));
    }

    [Fact]
    public void FilterFor_MappedNpc_ClearsTheSearchAndShowsNpcs()
    {
        var target = new CharacterTarget(new NpcMapData(ObjectKind.EventNpc) { Name = "Alphinaud" }, false, "Alphinaud");

        Assert.Equal(new CharacterListFilter("", false, null), CharacterListView.FilterFor(target));
    }

    [Fact]
    public void FilterFor_UnresolvedPlayer_SearchesItsNameAmongPlayers()
    {
        Assert.Equal(new CharacterListFilter("Some Player", true, null),
            CharacterListView.FilterFor(new CharacterTarget(null, true, "Some Player")));
    }

    [Fact]
    public void FilterFor_NoSpeaker_EmptySearch()
    {
        Assert.Equal(new CharacterListFilter("", false, null), CharacterListView.FilterFor(CharacterTarget.None));
    }

    [Fact]
    public void Neighbor_StepsAndWrapsAtBothEnds()
    {
        Assert.Equal(2, CharacterListView.Neighbor(Rows, 1, 1)!.CharacterId);
        Assert.Equal(1, CharacterListView.Neighbor(Rows, 3, 1)!.CharacterId);
        Assert.Equal(3, CharacterListView.Neighbor(Rows, 1, -1)!.CharacterId);
        Assert.Equal(1, CharacterListView.Neighbor(Rows, 2, -1)!.CharacterId);
    }

    [Fact]
    public void Neighbor_IdNotInTheList_IsTheFirstRow()
    {
        Assert.Equal(1, CharacterListView.Neighbor(Rows, 99, 1)!.CharacterId);
        Assert.Equal(1, CharacterListView.Neighbor(Rows, 99, -1)!.CharacterId);
    }

    [Fact]
    public void Neighbor_EmptyList_IsNull_SingleRowIsItself()
    {
        Assert.Null(CharacterListView.Neighbor([], 1, 1));
        Assert.Equal(7, CharacterListView.Neighbor([Row(7, "Solo")], 7, 1)!.CharacterId);
    }

    [Fact]
    public void IndexOf_FindsThePositionOrMinusOne()
    {
        Assert.Equal(2, CharacterListView.IndexOf(Rows, 3));
        Assert.Equal(-1, CharacterListView.IndexOf(Rows, 99));
    }

    [Fact]
    public void PositionText_OneBasedOrDashWhenAbsent()
    {
        Assert.Equal("12 / 340", CharacterListView.PositionText(11, 340));
        Assert.Equal("1 / 1", CharacterListView.PositionText(0, 1));
        Assert.Equal("- / 340", CharacterListView.PositionText(-1, 340));
        Assert.Equal("- / 0", CharacterListView.PositionText(0, 0));
    }

    [Fact]
    public void Totals_SumsSavedAndTotal()
    {
        var rows = new[] { Row(1, "A", saved: 3, total: 10), Row(2, "B", saved: 0, total: 0), Row(3, "C", saved: 5, total: 7) };

        Assert.Equal((8, 17), CharacterListView.Totals(rows));
        Assert.Equal((0, 0), CharacterListView.Totals([]));
        Assert.Equal("8 / 17 clips", CharacterListView.TotalsText(rows));
    }

    [Fact]
    public void RaceGenderText_LeavesOutUnknownParts()
    {
        Assert.Equal("Elezen - Male", CharacterListView.RaceGenderText(Genders.Male, NpcRaces.Elezen));
        Assert.Equal("Female", CharacterListView.RaceGenderText(Genders.Female, NpcRaces.Unknown));
        Assert.Equal("Hyur", CharacterListView.RaceGenderText(Genders.None, NpcRaces.Hyur));
        Assert.Equal("", CharacterListView.RaceGenderText(Genders.None, NpcRaces.Unknown));
    }

    [Fact]
    public void RaceGenderText_IsShownInThePluginLanguage()
    {
        using (Loc.Override(ClientLanguage.German))
        {
            Assert.Equal("Hyuran - Männlich", CharacterListView.RaceGenderText(Genders.Male, NpcRaces.Hyur));
            Assert.Equal("Weiblich", CharacterListView.RaceGenderText(Genders.Female, NpcRaces.Unknown));
        }
    }

    private static NpcMapData Mapped(string name, Genders gender = Genders.Male, NpcRaces race = NpcRaces.Elezen,
        ClientLanguage language = ClientLanguage.English, Genders? genderOverride = null, NpcRaces? raceOverride = null)
        => new(ObjectKind.EventNpc)
        {
            Name = name, Gender = gender, Race = race, Language = language,
            GenderOverride = genderOverride, RaceOverride = raceOverride,
        };

    [Fact]
    public void RaceGenderTexts_UseTheEffectiveValuesOfTheCanonicalEntry()
    {
        var rows = new[] { Row(1, "Thancred"), Row(2, "Alisaie", gender: Genders.Female) };
        var mapped = new[]
        {
            Mapped("Thancred", raceOverride: NpcRaces.Hyur),
            Mapped("Alisaie", Genders.Female, genderOverride: Genders.Male),
        };

        var texts = CharacterListView.RaceGenderTexts(rows, mapped);

        Assert.Equal("Hyur - Male", texts[1]);
        Assert.Equal("Elezen - Male", texts[2]);
    }

    [Fact]
    public void RaceGenderTexts_WithoutCanonicalEntry_FallsBackToTheRowsGameValues()
    {
        var rows = new[] { Row(1, "Thancred", race: NpcRaces.Roegadyn) };
        var mapped = new[] { Mapped("Thancred", language: ClientLanguage.German, raceOverride: NpcRaces.Hyur) };

        Assert.Equal("Roegadyn - Male", CharacterListView.RaceGenderTexts(rows, mapped)[1]);
    }

    [Fact]
    public void Canonical_MatchesNameGameGenderGameRaceAndLanguage()
    {
        var row = Row(1, "Thancred");
        var other = Mapped("Thancred", Genders.Female);
        var match = Mapped("Thancred", raceOverride: NpcRaces.Hyur);

        Assert.Same(match, CharacterListView.Canonical(row, [other, Mapped("Thancred", language: ClientLanguage.French), match]));
        Assert.Null(CharacterListView.Canonical(row, [other]));
        Assert.Null(CharacterListView.Canonical(row, []));
    }

    [Fact]
    public void ClipsText_SavedOverTotal()
    {
        Assert.Equal("212 / 240", CharacterListView.ClipsText(Row(1, "A", saved: 212, total: 240)));
        Assert.Equal("0 / 0", CharacterListView.ClipsText(Row(1, "A")));
    }

    [Fact]
    public void CharactersTabTexts_AreTranslated()
    {
        LocAssert.Translated(
        [
            "Show", "Quests", "Search name or voice...", "Race - gender", "Clips", "Generate all missing",
            "Generate missing", "Delete saved", "Delete {0} saved clips of {1}?", "Voice this character", "Advanced",
            CharacterListView.TotalsFormat, "Previous character", "Next character", "Open character in Echokraut",
            "Open the Characters list", CharacterPageView.GameMarkLabel, CharacterPageView.VoiceClipsLabel,
            CharacterPageView.NpcLabel, CharacterPageView.PlayerLabel, CharacterPageView.ChatLabel,
            CharacterPageView.NoneVoiceLabel,
        ]);
    }

    [Fact]
    public void QuestFilters_AllFirstNonQuestLast()
    {
        Assert.Equal(new int?[] { null, 1, 2, 3, 4, 5, 6, 0 }, CharacterListView.QuestFilters.Select(f => f.QuestType).ToArray());
        Assert.Equal("Main Scenario", CharacterListView.QuestFilterKey(1));
        Assert.Equal("Non-Quest Dialog", CharacterListView.QuestFilterKey(0));
        Assert.Equal("All", CharacterListView.QuestFilterKey(null));
        Assert.Equal("All", CharacterListView.QuestFilterKey(42));
    }

    [Fact]
    public void RowFor_MatchesKindAndIdentity()
    {
        var npcRow = Row(1, "Thancred");
        var playerRow = Row(2, "Thancred", isPlayer: true);
        var rows = new[] { npcRow, playerRow };
        var npc = Mapped("Thancred");

        Assert.Same(npcRow, CharacterListView.RowFor(rows, new CharacterTarget(npc, false, "Thancred")));
        Assert.Same(playerRow, CharacterListView.RowFor(rows, new CharacterTarget(npc, true, "Thancred")));
        Assert.Null(CharacterListView.RowFor(rows, new CharacterTarget(Mapped("Thancred", Genders.Female), false, "Thancred")));
        Assert.Null(CharacterListView.RowFor(rows, new CharacterTarget(null, false, "Thancred")));
    }

    [Fact]
    public void ListTexts_AreTranslated()
        => LocAssert.Translated([CharacterListView.NpcsLabel, CharacterListView.PlayersLabel, CharacterListView.NoCharactersLabel]);
}
