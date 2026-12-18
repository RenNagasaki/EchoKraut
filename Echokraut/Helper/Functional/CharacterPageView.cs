using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

/// <summary>
/// One row of the character page's clip list: a quest-type group header (<see cref="Clip"/> null) or a clip of
/// that group with its facts.
/// </summary>
public sealed record PageRow(int QuestType, uint IconId, bool Collapsed, int Saved, int Total, VoiceClipEntity? Clip, ClipFacts Facts)
{
    public bool IsHeader => Clip == null;

    public static PageRow Header(int questType, bool collapsed, int saved, int total)
        => new(questType, CharacterPageView.GroupIconId(questType), collapsed, saved, total, null, default);

    public static PageRow ForClip(int questType, VoiceClipEntity clip, ClipFacts facts)
        => new(questType, 0, false, 0, 0, clip, facts);
}

/// <summary>
/// The voice dropdown of the character page. <see cref="Labels"/> starts with "(none)"; the rest is positionally
/// aligned with <see cref="Voices"/> (unique labels from <see cref="VoiceOptionList"/>).
/// </summary>
public sealed record CharacterVoiceOptions(List<EchokrautVoice> Voices, List<string> Labels, string Selected)
{
    public string NoneLabel => Labels[0];

    /// <summary>The backend key of a label: "" for "(none)", null for a label not in this list (no change).</summary>
    public string? KeyFor(string? label)
    {
        if (label == null) return null;
        if (label == NoneLabel) return "";
        return VoiceOptionList.Resolve(Voices, label)?.BackendVoice;
    }

    /// <summary>The label of a backend key; "(none)" for an empty or unknown key.</summary>
    public string LabelFor(string? key)
    {
        var label = VoiceOptionList.LabelForKey(Voices, key);
        return label.Length == 0 ? NoneLabel : label;
    }
}

/// <summary>A race or gender dropdown: every enum value, the game's value marked "(game)".</summary>
public sealed record IdentityOptions<TEnum>(List<TEnum> Values, List<string> Labels) where TEnum : struct, Enum
{
    public string LabelFor(TEnum value)
    {
        var index = Values.IndexOf(value);
        return index < 0 ? value.ToString() : Labels[index];
    }

    public TEnum? ValueFor(string? label)
    {
        var index = label == null ? -1 : Labels.IndexOf(label);
        return index < 0 ? null : Values[index];
    }
}

/// <summary>
/// Rules of the character page (level 2 of the Characters tab): the flat group/clip list with collapsible groups,
/// group labels and icons, header and count texts, and the voice, race and gender dropdowns.
/// </summary>
public static class CharacterPageView
{
    public const string ChatLabel = "Chat";
    public const string NoneVoiceLabel = "(none)";
    public const string GameMarkLabel = "(game)";
    public const string VoiceClipsLabel = "Voice clips";
    public const string NpcLabel = "NPC";
    public const string PlayerLabel = "Player";

    private static readonly Dictionary<int, uint> QuestTypeIcons = new()
    {
        { (int)QuestType.None, 61502 },
        { (int)QuestType.MSQ, 71201 },
        { (int)QuestType.SideQuest, 71221 },
        { (int)QuestType.Unlock, 71341 },
        { (int)QuestType.BeastTribe, 71221 },
        { (int)QuestType.Repeatable, 71261 },
        { (int)QuestType.Event, 71221 },
    };

    /// <summary>Header rows in group order, each followed by its clips unless its quest type is collapsed.</summary>
    public static List<PageRow> Flatten(IReadOnlyList<ClipGroup> groups, IReadOnlySet<int> collapsed)
    {
        var rows = new List<PageRow>();
        foreach (var group in groups)
        {
            var isCollapsed = collapsed.Contains(group.QuestType);
            rows.Add(PageRow.Header(group.QuestType, isCollapsed, group.Saved, group.Clips.Count));
            if (isCollapsed) continue;
            foreach (var clip in group.Clips)
                rows.Add(PageRow.ForClip(group.QuestType, clip,
                    group.Facts.TryGetValue(clip.Id, out var facts) ? facts : default));
        }
        return rows;
    }

    /// <summary>Every group collapsed except the first.</summary>
    public static HashSet<int> DefaultCollapsed(IReadOnlyList<ClipGroup> groups)
        => groups.Skip(1).Select(g => g.QuestType).ToHashSet();

    /// <summary>The Loc key of a group header; a player's one group is "Chat".</summary>
    public static string GroupLabelKey(int questType, bool isPlayer)
    {
        if (isPlayer) return ChatLabel;
        return questType switch
        {
            (int)QuestType.MSQ => "Main Scenario",
            (int)QuestType.SideQuest => "Side Quest",
            (int)QuestType.Unlock => "Unlock / Class Quest",
            (int)QuestType.BeastTribe => "Beast Tribe",
            (int)QuestType.Repeatable => "Repeatable",
            (int)QuestType.Event => "Seasonal Event",
            _ => "Non-Quest Dialog",
        };
    }

    public static uint GroupIconId(int questType)
        => QuestTypeIcons.TryGetValue(questType, out var id) ? id : QuestTypeIcons[(int)QuestType.None];

    /// <summary>"[-] Main Scenario  180 / 200" ("[+]" when collapsed).</summary>
    public static string GroupText(PageRow header, bool isPlayer)
        => string.Create(CultureInfo.InvariantCulture,
            $"[{(header.Collapsed ? "+" : "-")}] {Loc.S(GroupLabelKey(header.QuestType, isPlayer))}  {header.Saved} / {header.Total}");

    /// <summary>
    /// "Alphinaud - Elezen - Male - NPC" with the EFFECTIVE race and gender of the canonical entry; an unknown race or
    /// gender is left out.
    /// </summary>
    public static string HeaderText(CharacterRow row, NpcMapData npc)
    {
        var parts = new List<string> { row.Name };
        parts.AddRange(CharacterListView.RaceGenderParts(npc.EffectiveGender, npc.EffectiveRace));
        parts.Add(Loc.S(row.IsPlayer ? PlayerLabel : NpcLabel));
        return string.Join(" - ", parts);
    }

    /// <summary>The percent next to the volume slider, e.g. "120%".</summary>
    public static string VolumeText(int percent) => string.Create(CultureInfo.InvariantCulture, $"{percent}%");

    /// <summary>The slider position of a stored volume (0..2 = 0..200 %).</summary>
    public static int VolumePercent(float volume) => Math.Clamp((int)MathF.Round(volume * 100f), 0, 200);

    /// <summary>
    /// "Generate all missing" / "Generate missing" take clicks with live generation, and always while the window's own
    /// batch runs (they read "Stop" then).
    /// </summary>
    public static bool CanUseGenerateButton(bool liveGeneration, bool ownBatchRunning) => ownBatchRunning || liveGeneration;

    /// <summary>"Delete saved" needs saved clips and no batch running; live generation is not needed.</summary>
    public static bool CanDeleteSaved(bool batchRunning, int saved) => !batchRunning && saved > 0;

    /// <summary>"Voice clips - 212 / 240".</summary>
    public static string CountText(int saved, int total)
        => string.Create(CultureInfo.InvariantCulture, $"{Loc.S(VoiceClipsLabel)} - {saved} / {total}");

    /// <summary>
    /// The voices NPC Edit offered: selectable for the character's EFFECTIVE gender and race and its body type, plus
    /// the assigned voice even when the filter rejects it, sorted by display name; "(none)" first.
    /// </summary>
    public static CharacterVoiceOptions VoiceOptions(IReadOnlyList<EchokrautVoice> allVoices, NpcMapData npc)
    {
        var assigned = npc.voice ?? "";
        var voices = allVoices
            .Where(v => v.IsSelectable(npc.Name, npc.EffectiveGender, npc.EffectiveRace, npc.BodyType))
            .ToList();
        if (assigned.Length > 0 && !voices.Exists(v => IsKey(v, assigned))
            && allVoices.FirstOrDefault(v => IsKey(v, assigned)) is { } current)
            voices.Add(current);
        voices = voices.OrderBy(v => v.VoiceName, StringComparer.OrdinalIgnoreCase).ToList();

        var labels = new List<string> { Loc.S(NoneVoiceLabel) };
        labels.AddRange(VoiceOptionList.BuildLabels(voices));
        var options = new CharacterVoiceOptions(voices, labels, "");
        return options with { Selected = options.LabelFor(assigned) };
    }

    /// <summary>All values of <typeparamref name="TEnum"/> by numeric value; the game's value carries "(game)".</summary>
    public static IdentityOptions<TEnum> IdentityOptions<TEnum>(TEnum gameValue) where TEnum : struct, Enum
    {
        // Enum.GetValues sorts by the unsigned bits, which would put Genders.None (-1) last.
        var values = Enum.GetValues<TEnum>().OrderBy(v => Convert.ToInt64(v, CultureInfo.InvariantCulture)).ToList();
        var mark = Loc.S(GameMarkLabel);
        var labels = values
            .Select(v => EqualityComparer<TEnum>.Default.Equals(v, gameValue) ? $"{Loc.S(v.ToString())} {mark}" : Loc.S(v.ToString()))
            .ToList();
        return new IdentityOptions<TEnum>(values, labels);
    }

    /// <summary>The override to store for a pick: null when it is the game's own value.</summary>
    public static TEnum? OverrideFor<TEnum>(TEnum gameValue, TEnum picked) where TEnum : struct, Enum
        => EqualityComparer<TEnum>.Default.Equals(gameValue, picked) ? null : picked;

    private static bool IsKey(EchokrautVoice voice, string key)
        => string.Equals(voice.BackendVoice, key, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A dropdown pick stored by the dropdown's callback and applied once in the window's <c>OnUpdate</c> (the KamiToolKit
/// dropdown must not be changed from inside its own event): the last stored pick wins, <see cref="Take"/> hands it out
/// once.
/// </summary>
public sealed class PendingPick
{
    private string? _label;

    public bool HasValue => _label != null;

    public void Store(string? label) => _label = label;

    public string? Take()
    {
        var label = _label;
        _label = null;
        return label;
    }

    public void Clear() => _label = null;
}
