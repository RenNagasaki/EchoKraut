using System.Collections.Generic;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echotools.Logging.Enums;
using Xunit;

namespace Echokraut.Tests;

public class HomeViewTests
{
    private static NpcMapData Speaker(string name) => new(ObjectKind.EventNpc)
    {
        Name = name,
        Race = NpcRaces.Elezen,
        RaceStr = "Elezen",
        Gender = Genders.Female,
    };

    private static VoiceMessage Line(string name = "Alphinaud", TextSource source = TextSource.AddonTalk, string text = "Hello there.") =>
        new() { Speaker = Speaker(name), Source = source, Text = text };

    [Fact]
    public void LiveGameLine_ReplacesTheLastLine()
    {
        Assert.True(HomeView.ShouldReplaceLastLine(Line()));
    }

    [Fact]
    public void NullMessage_IsIgnored()
    {
        Assert.False(HomeView.ShouldReplaceLastLine(null));
    }

    [Fact]
    public void SelfTestLine_IsIgnored()
    {
        var line = Line();
        line.IsSelfTest = true;

        Assert.False(HomeView.ShouldReplaceLastLine(line));
    }

    [Fact]
    public void VoicePreview_IsIgnored()
    {
        Assert.False(HomeView.ShouldReplaceLastLine(Line(source: TextSource.VoiceTest)));
    }

    [Fact]
    public void ClipManagerReplay_IsIgnored()
    {
        var line = Line();
        line.FromClipManager = true;

        Assert.False(HomeView.ShouldReplaceLastLine(line));
    }

    [Fact]
    public void MissingSpeaker_IsIgnored()
    {
        var line = Line();
        line.Speaker = null!;

        Assert.False(HomeView.ShouldReplaceLastLine(line));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankSpeakerName_IsIgnored(string name)
    {
        Assert.False(HomeView.ShouldReplaceLastLine(Line(name)));
    }

    [Fact]
    public void BubbleWithOnlyThePrefixAsName_IsIgnored()
    {
        Assert.False(HomeView.ShouldReplaceLastLine(Line("BB", TextSource.AddonBubble)));
    }

    [Theory]
    [InlineData("BBLyse", "Lyse")]
    [InlineData("BB-Limsa Lominsa (10.2, 11.3)", "Limsa Lominsa (10.2, 11.3)")]
    [InlineData("Lyse", "Lyse")]
    public void DisplayName_StripsTheBubblePrefixForBubbles(string stored, string expected)
    {
        Assert.Equal(expected, HomeView.DisplayName(Line(stored, TextSource.AddonBubble)));
    }

    [Theory]
    [InlineData(TextSource.AddonTalk)]
    [InlineData(TextSource.Chat)]
    public void DisplayName_KeepsALeadingBBOutsideBubbles(TextSource source)
    {
        Assert.Equal("BBob", HomeView.DisplayName(Line("BBob", source)));
    }

    [Fact]
    public void LastLineTitle_IsNameRaceGenderVoice()
    {
        var line = Line("BBLyse", TextSource.AddonBubble);
        var voice = new EchokrautVoice { BackendVoice = "Female_Elezen_Aria.wav", voiceName = "Female_Elezen_Aria" };
        line.Speaker.Voices = new List<EchokrautVoice> { voice };
        line.Speaker.voice = voice.BackendVoice;

        Assert.Equal("Lyse - Elezen - Female - Aria", HomeView.LastLineTitle(line));
    }

    [Fact]
    public void LastLineTitle_UsesTheOverriddenIdentity_AndSkipsUnknownParts()
    {
        var line = Line();
        line.Speaker.RaceOverride = NpcRaces.Hyur;
        line.Speaker.GenderOverride = Genders.None;

        Assert.Equal("Alphinaud - Hyur", HomeView.LastLineTitle(line));
    }

    [Fact]
    public void LastLineText_IsTheFirstLineMarkedWhenMoreFollows()
    {
        Assert.Equal(("Hello there.", "First line ..."),
            (HomeView.LastLineText(Line()), HomeView.LastLineText(Line(text: "First line\nSecond line"))));
    }

    [Fact]
    public void FixedTexts_AreExact()
    {
        Assert.Equal(("/ek opens this window - /ekt toggles voicing", "No line has been spoken yet. The last voiced line shows up here."),
            (HomeView.CommandHint, HomeView.EmptyText));
    }

    [Fact]
    public void Texts_AreTranslated()
    {
        LocAssert.Translated(
        [
            HomeView.EngineSettingsLabel, HomeView.PlaybackLabel, HomeView.WhatIsVoicedLabel, HomeView.BattleDialogueLabel,
            HomeView.DetailsInSettingsLabel, HomeView.LastLineLabel, HomeView.EditCharacterLabel, HomeView.WhatsNewLabel,
            HomeView.DiscordLabel, HomeView.VersionFormat, HomeView.EmptyText, HomeView.CommandHint,
            HomeView.CharactersHint, HomeView.OpenVoiceClipManagerLabel,
            "Use /ek in chat to open the Echokraut window.", "Game Data Tools", "Game voice characters",
            "Dialogue", "NPC Bubbles", "Chat", "Enabled",
        ]);
    }
    private static NpcMapData Mapped(string name, ObjectKind kind = ObjectKind.EventNpc,
        ClientLanguage language = ClientLanguage.English) => new(kind) { Name = name, Language = language };

    [Fact]
    public void ResolveCharacter_FindsTheStoredNpcByNameAndLanguage()
    {
        var stored = Mapped("Alphinaud");
        var npcs = new List<NpcMapData> { Mapped("Alphinaud", language: ClientLanguage.German), stored };

        Assert.Same(stored, HomeView.ResolveCharacter(Line(), npcs, []));
    }

    [Fact]
    public void ResolveCharacter_PlayerSpeaker_LooksOnlyAtMappedPlayers()
    {
        var line = Line("Some Player");
        line.Speaker = Mapped("Some Player", ObjectKind.Pc);
        var player = Mapped("Some Player", ObjectKind.Pc);

        Assert.Same(player, HomeView.ResolveCharacter(line, [Mapped("Some Player")], [player]));
        Assert.Null(HomeView.ResolveCharacter(line, [Mapped("Some Player")], []));
    }

    [Fact]
    public void ResolveCharacter_WithoutLine_IsNull()
    {
        Assert.Null(HomeView.ResolveCharacter(null, [Mapped("Alphinaud")], []));
    }

    [Fact]
    public void ResolveCharacter_AfterTheCharacterWasRemoved_IsNull()
    {
        Assert.Null(HomeView.ResolveCharacter(Line(), [Mapped("Thancred")], []));
    }
}
