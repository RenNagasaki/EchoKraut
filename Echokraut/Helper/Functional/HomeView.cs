using System;
using System.Collections.Generic;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Localization;
using Echotools.Logging.Enums;

namespace Echokraut.Helper.Functional;

/// <summary>
/// The rules of the main window's Home page: which played line becomes the "last spoken line" and how it reads,
/// plus the English text keys of Home (<c>Loc.S</c> at the call site).
/// </summary>
public static class HomeView
{
    public const string EngineSettingsLabel = "Engine settings";
    public const string PlaybackLabel = "Playback";
    public const string WhatIsVoicedLabel = "What is voiced";
    public const string BattleDialogueLabel = "Battle dialogue";
    public const string DetailsInSettingsLabel = "Details in Settings";
    public const string LastLineLabel = "Last spoken line";
    public const string EditCharacterLabel = "Edit this character";
    public const string WhatsNewLabel = "What's new";
    public const string DiscordLabel = "Discord";
    public const string VersionFormat = "Version {0}";
    public const string EmptyText = "No line has been spoken yet. The last voiced line shows up here.";
    public const string CommandHint = "/ek opens this window - /ekt toggles voicing";

    private const string BubblePrefix = "BB";

    /// <summary>
    /// True only for a live game line with a named speaker: replays and regenerations from the character page,
    /// voice previews and self-test lines never replace the last line.
    /// </summary>
    public static bool ShouldReplaceLastLine(VoiceMessage? message) =>
        message != null
        && !message.FromClipManager
        && !message.IsSelfTest
        && message.Source != TextSource.VoiceTest
        && message.Speaker != null
        && !string.IsNullOrWhiteSpace(DisplayName(message));

    /// <summary>The speaker name without the internal bubble prefix ("BB", "BB-") of bubble speakers.</summary>
    public static string DisplayName(VoiceMessage message)
    {
        var name = message.Speaker?.Name?.Trim() ?? "";
        if (message.Source != TextSource.AddonBubble || !name.StartsWith(BubblePrefix, StringComparison.Ordinal))
            return name;
        return name[BubblePrefix.Length..].TrimStart('-').Trim();
    }

    /// <summary>"name - race - gender - voice"; unknown parts are left out.</summary>
    public static string LastLineTitle(VoiceMessage message)
    {
        var speaker = message.Speaker;
        var parts = new List<string> { DisplayName(message) };
        if (speaker != null)
        {
            var race = speaker.EffectiveRace == NpcRaces.Unknown ? speaker.RaceStr : Loc.S(speaker.EffectiveRace.ToString());
            if (!string.IsNullOrWhiteSpace(race)) parts.Add(race);
            if (speaker.EffectiveGender != Genders.None) parts.Add(Loc.S(speaker.EffectiveGender.ToString()));
            var voice = speaker.Voice?.VoiceName;
            if (string.IsNullOrWhiteSpace(voice)) voice = speaker.voice;
            if (!string.IsNullOrWhiteSpace(voice)) parts.Add(voice);
        }
        return string.Join(" - ", parts);
    }

    public static string LastLineText(VoiceMessage message) => OneLineText.Of(message.Text);
}
