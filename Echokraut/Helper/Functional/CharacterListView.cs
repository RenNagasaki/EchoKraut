using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

/// <summary>The list filter a character opened from outside needs: search text, Show (players or NPCs), Quests (null = all).</summary>
public readonly record struct CharacterListFilter(string Search, bool Players, int? QuestType);

/// <summary>
/// Rules of the Characters list (level 1 of the Characters tab): client-side search, the filter for a character
/// opened from outside, previous/next over the filtered list and the texts of its columns and footer.
/// </summary>
public static class CharacterListView
{
    public const string TotalsFormat = "{0} / {1} clips";
    public const string NpcsLabel = "NPCs";
    public const string PlayersLabel = "Players";
    public const string NoCharactersLabel = "No characters found.";

    /// <summary>The "Show" dropdown: index 0 = NPCs, 1 = players (Loc keys).</summary>
    public static readonly IReadOnlyList<string> ShowLabelKeys = [NpcsLabel, PlayersLabel];

    /// <summary>The "Quests" dropdown in display order: the quest type it loads (null = all) and its Loc key.</summary>
    public static readonly IReadOnlyList<(int? QuestType, string LabelKey)> QuestFilters =
    [
        (null, "All"),
        ((int)QuestType.MSQ, "Main Scenario"),
        ((int)QuestType.SideQuest, "Side Quest"),
        ((int)QuestType.Unlock, "Unlock / Class Quest"),
        ((int)QuestType.BeastTribe, "Beast Tribe"),
        ((int)QuestType.Repeatable, "Repeatable"),
        ((int)QuestType.Event, "Seasonal Event"),
        ((int)QuestType.None, "Non-Quest Dialog"),
    ];

    /// <summary>The Loc key the Quests dropdown shows for a quest filter.</summary>
    public static string QuestFilterKey(int? questType)
    {
        foreach (var (type, key) in QuestFilters)
            if (type == questType) return key;
        return QuestFilters[0].LabelKey;
    }

    /// <summary>
    /// The row of an outside target in freshly loaded rows: same kind and identity (name, game gender, game race,
    /// language); null when the target is not mapped or not in the rows.
    /// </summary>
    public static CharacterRow? RowFor(IEnumerable<CharacterRow> rows, CharacterTarget target)
    {
        if (target.Npc is not { } npc) return null;
        foreach (var row in rows)
            if (row.IsPlayer == target.IsPlayer && IsSameCharacter(row, npc)) return row;
        return null;
    }

    /// <summary>Rows whose name or voice display name contains the trimmed search (case-insensitive), sorted by name.</summary>
    public static List<CharacterRow> Filter(IEnumerable<CharacterRow> rows, string? search)
    {
        var filter = search?.Trim() ?? "";
        return rows
            .Where(r => filter.Length == 0
                || r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.Voice.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The filter that puts <paramref name="target"/> into the list: its kind, all quests, and the speaker's name as
    /// search only when the character is not mapped (a mapped one is opened directly, the search stays empty).
    /// </summary>
    public static CharacterListFilter FilterFor(CharacterTarget target)
        => new(target.Npc == null ? target.SpeakerName ?? "" : "", target.IsPlayer, null);

    /// <summary>
    /// The row <paramref name="delta"/> steps away from the character, wrapping at both ends; the first row when the
    /// character is not in the list, null for an empty list.
    /// </summary>
    public static CharacterRow? Neighbor(IReadOnlyList<CharacterRow> rows, int currentId, int delta)
        => WrapNavigation.Neighbor(rows, IndexOf(rows, currentId), delta);

    public static int IndexOf(IReadOnlyList<CharacterRow> rows, int characterId)
    {
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].CharacterId == characterId) return i;
        return -1;
    }

    /// <param name="index">Zero-based position in the list; negative when the character is not in it.</param>
    public static string PositionText(int index, int count) => WrapNavigation.PositionText(index, count);

    /// <summary>Two rows are the same character when their ids match (the row's counters may differ after a reload).</summary>
    public static readonly IEqualityComparer<CharacterRow> ByCharacterId = EqualityComparer<CharacterRow>.Create(
        (a, b) => a?.CharacterId == b?.CharacterId,
        row => row.CharacterId.GetHashCode());

    public static (int Saved, int Total) Totals(IEnumerable<CharacterRow> rows)
    {
        int saved = 0, total = 0;
        foreach (var row in rows)
        {
            saved += row.Saved;
            total += row.Total;
        }
        return (saved, total);
    }

    /// <summary>Footer counter over the filtered list, e.g. "1204 / 1530 clips".</summary>
    public static string TotalsText(IEnumerable<CharacterRow> rows)
    {
        var (saved, total) = Totals(rows);
        return string.Format(CultureInfo.InvariantCulture, Loc.S(TotalsFormat), saved, total);
    }

    /// <summary>"Elezen - Male" from the EFFECTIVE race and gender; an unknown race or gender is left out.</summary>
    public static string RaceGenderText(Genders gender, NpcRaces race) => string.Join(" - ", RaceGenderParts(gender, race));

    /// <summary>
    /// The canonical mapped entry of a row: same name, game gender, game race and language (the row's identity).
    /// Null when the character is gone.
    /// </summary>
    public static NpcMapData? Canonical(CharacterRow row, IReadOnlyList<NpcMapData> mapped)
    {
        foreach (var npc in mapped)
            if (IsSameCharacter(row, npc)) return npc;
        return null;
    }

    /// <summary>
    /// The Race - gender column per character id: the effective values of the row's canonical entry, the row's
    /// game values when it has none.
    /// </summary>
    public static Dictionary<int, string> RaceGenderTexts(IEnumerable<CharacterRow> rows, IReadOnlyList<NpcMapData> mapped)
    {
        var byIdentity = new Dictionary<(string, Genders, NpcRaces, ClientLanguage), NpcMapData>();
        foreach (var npc in mapped)
            byIdentity.TryAdd((npc.Name, npc.Gender, npc.Race, npc.Language), npc);

        var texts = new Dictionary<int, string>();
        foreach (var row in rows)
            texts[row.CharacterId] = byIdentity.TryGetValue((row.Name, row.Gender, row.Race, row.Language), out var npc)
                ? RaceGenderText(npc.EffectiveGender, npc.EffectiveRace)
                : RaceGenderText(row.Gender, row.Race);
        return texts;
    }

    public static bool IsSameCharacter(CharacterRow row, NpcMapData npc)
        => npc.Name == row.Name && npc.Gender == row.Gender && npc.Race == row.Race && npc.Language == row.Language;

    public static string ClipsText(CharacterRow row)
        => string.Create(CultureInfo.InvariantCulture, $"{row.Saved} / {row.Total}");

    internal static IEnumerable<string> RaceGenderParts(Genders gender, NpcRaces race)
    {
        if (race != NpcRaces.Unknown) yield return Loc.S(race.ToString());
        if (gender != Genders.None) yield return Loc.S(gender.ToString());
    }
}
