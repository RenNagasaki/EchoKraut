using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

/// <summary>
/// The rules of the config window's Settings tab: the overview with one row per section, the section pages with
/// wrapping previous/next, which page nodes are shown, the overview summaries, the 3D range slider's enable rule,
/// the reset targets and the chat channel grid. Labels and formats are English <c>Loc</c> keys.
/// </summary>
public static class SettingsPageView
{
    public const string Dialogue = "dialogue";
    public const string Bubbles = "bubbles";
    public const string Chat = "chat";
    public const string ThreeD = "3d";
    public const string Text = "text";
    public const string Storage = "storage";
    public const string Reset = "reset";
    public const string Developer = "developer";
    public const string Help = "help";

    public const int ChatChannelCount = 11;
    public const int MaxFolderChars = 40;
    private const string FolderCut = "...";

    private static readonly (string Id, string LabelKey)[] AllSections =
    [
        (Dialogue, "Dialogue"),
        (Bubbles, "NPC Bubbles"),
        (Chat, "Chat"),
        (ThreeD, "3D audio"),
        (Text, "Text"),
        (Storage, "Storage and sharing"),
        (Reset, "Reset Data"),
        (Developer, "Developer"),
        (Help, "Help"),
    ];

    public enum NodeKind { Always, DevOnly, LiveGenOnly }

    public enum ResetTarget { Npcs = 0, Players = 1, Bubbles = 2 }

    /// <summary>Dropdown labels of the reset targets, index = <see cref="ResetTarget"/> value.</summary>
    public static readonly string[] ResetTargetLabelKeys = ["Mapped NPCs", "Mapped players", "Mapped bubbles"];

    /// <summary>The sections in display order; chat only with live generation.</summary>
    public static IReadOnlyList<(string Id, string LabelKey)> Sections(bool liveGen) =>
        AllSections.Where(s => liveGen || s.Id != Chat).ToList();

    public static string LabelKeyOf(string id) => AllSections.First(s => s.Id == id).LabelKey;

    /// <summary>
    /// The next (+1) or previous (-1) section, wrapping around. A page that is not present opens the first (next)
    /// or the last (previous) section.
    /// </summary>
    public static string Neighbor(string? current, int direction, bool liveGen)
    {
        var sections = Sections(liveGen);
        var index = -1;
        for (var i = 0; i < sections.Count; i++)
            if (sections[i].Id == current) index = i;
        if (index < 0) return direction >= 0 ? sections[0].Id : sections[^1].Id;
        var step = direction >= 0 ? 1 : -1;
        return sections[(index + step + sections.Count) % sections.Count].Id;
    }

    /// <summary>The page to show after live generation changed: null (overview) when the page is gone.</summary>
    public static string? PageAfterChange(string? page, bool liveGen) =>
        page != null && Sections(liveGen).Any(s => s.Id == page) ? page : null;

    public static bool NodeShown(NodeKind kind, bool dev, bool liveGen) => kind switch
    {
        NodeKind.DevOnly => dev,
        NodeKind.LiveGenOnly => liveGen,
        _ => true,
    };

    /// <summary>The value the 3D range slider shows for a stored range.</summary>
    public static int RangePercent(float range) => (int)Math.Round(range * 100, MidpointRounding.AwayFromZero);

    /// <summary>True when at least one 3D source plays; bubbles always play in 3D.</summary>
    public static bool ThreeDRangeEnabled(Configuration config, bool liveGen) =>
        (config.VoiceDialogue && config.VoiceDialogueIn3D)
        || (liveGen && config.VoiceChat && config.VoiceChatIn3D)
        || config.VoiceBubble;

    public static int ChatChannelsOn(Configuration config) =>
        new[]
        {
            config.VoiceChatPlayer, config.VoiceChatSay, config.VoiceChatYell, config.VoiceChatShout,
            config.VoiceChatFreeCompany, config.VoiceChatTell, config.VoiceChatParty, config.VoiceChatAlliance,
            config.VoiceChatNoviceNetwork, config.VoiceChatLinkshell, config.VoiceChatCrossLinkshell,
        }.Count(on => on);

    /// <summary>The overview summary of a section, localized.</summary>
    public static string Summary(string id, Configuration config, bool liveGen) => id switch
    {
        Dialogue => Format("Dialogue {0}, battle {1}, auto-advance {2}",
            OnOff(config.VoiceDialogue), OnOff(config.VoiceBattleDialogue), OnOff(config.AutoAdvanceTextAfterSpeechCompleted)),
        Bubbles => Format("Bubbles {0}, in cities {1}", OnOff(config.VoiceBubble), OnOff(config.VoiceBubblesInCity)),
        Chat => Format("Chat {0}, {1} of {2} channels", OnOff(config.VoiceChat), ChatChannelsOn(config), ChatChannelCount),
        ThreeD => liveGen
            ? Format("Dialogue {0}, chat {1}, range {2}",
                OnOff(config.VoiceDialogueIn3D), OnOff(config.VoiceChatIn3D), RangePercent(config.Voice3DAudibleRange))
            : Format("Dialogue {0}, range {1}", OnOff(config.VoiceDialogueIn3D), RangePercent(config.Voice3DAudibleRange)),
        Text => Format("Remove stutters {0}, remove punctuation {1}", OnOff(config.RemoveStutters), OnOff(config.RemovePunctuation)),
        Storage => Format("{0}, Google Drive {1}",
            string.IsNullOrWhiteSpace(config.LocalSaveLocation) ? Loc.S("No audio folder") : ShortFolder(config.LocalSaveLocation),
            OnOff(config.GoogleDriveUpload || config.GoogleDriveDownload)),
        Reset => Loc.S("Mappings, voices, wipe"),
        Developer => Format("Developer mode {0}", OnOff(config.DeveloperMode)),
        Help => Loc.S("Commands, Discord"),
        _ => "",
    };

    /// <summary>The folder as the summary shows it: a long path keeps its tail, which names the folder.</summary>
    public static string ShortFolder(string? folder)
    {
        var text = folder?.Trim() ?? "";
        return text.Length <= MaxFolderChars ? text : FolderCut + text[^(MaxFolderChars - FolderCut.Length)..];
    }

    /// <summary>The mapped characters a reset target clears, as a new list.</summary>
    public static List<NpcMapData> EntriesFor(ResetTarget target, IReadOnlyList<NpcMapData> npcs, IReadOnlyList<NpcMapData> players) =>
        target switch
        {
            ResetTarget.Players => players.ToList(),
            ResetTarget.Bubbles => npcs.Where(IsBubble).ToList(),
            _ => npcs.Where(n => !IsBubble(n)).ToList(),
        };

    /// <summary>
    /// How many chat channel checkboxes fit side by side (3, 2 or 1): the largest count where every label plus the
    /// checkbox chrome fits the column width.
    /// </summary>
    public static int ChannelColumns(IReadOnlyList<float> labelWidths, float rowWidth, float checkboxChrome, float spacing)
    {
        var widest = labelWidths.Count == 0 ? 0f : labelWidths.Max();
        for (var columns = 3; columns > 1; columns--)
        {
            var columnWidth = (rowWidth - spacing * (columns - 1)) / columns;
            if (widest + checkboxChrome <= columnWidth) return columns;
        }
        return 1;
    }

    private static bool IsBubble(NpcMapData entry) => entry.Name.StartsWith("BB", StringComparison.Ordinal);

    private static string OnOff(bool on) => Loc.S(on ? "on" : "off");

    private static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Loc.S(key), args);
}
