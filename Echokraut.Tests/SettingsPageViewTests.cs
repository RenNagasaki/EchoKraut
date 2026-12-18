using System.Collections.Generic;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Xunit;
using static Echokraut.Helper.Functional.SettingsPageView;

namespace Echokraut.Tests;

[Collection(LocOverrideCollection.Name)]
public class SettingsPageViewTests
{
    [Fact]
    public void OverviewSections_CarryTheirTitleKeys_DeveloperReadsDeveloperMode()
    {
        Assert.Equal(
            ["Dialogue", "NPC Bubbles", "Chat", "3D audio", "Text", "Storage and sharing", "Reset Data", "Developer mode"],
            OverviewSections(true).Select(s => s.LabelKey));
    }

    [Fact]
    public void OverviewSections_WithLiveGeneration_HaveNoHelpAndNoPronunciation()
    {
        Assert.Equal(
            ["dialogue", "bubbles", "chat", "3d", "text", "storage", "reset", "developer"],
            OverviewSections(true).Select(s => s.Id));
    }

    [Fact]
    public void OverviewSections_WithoutLiveGeneration_HaveNoChatAndNoHelp()
    {
        Assert.Equal(
            ["dialogue", "bubbles", "3d", "text", "storage", "reset", "developer"],
            OverviewSections(false).Select(s => s.Id));
    }

    [Theory]
    [InlineData("text", 1, true, "storage")]
    [InlineData("storage", -1, true, "text")]
    [InlineData("developer", 1, true, "dialogue")]
    [InlineData("dialogue", -1, true, "developer")]
    [InlineData("bubbles", 1, false, "3d")]
    [InlineData("pronunciation", 1, true, "dialogue")]
    [InlineData("help", -1, true, "developer")]
    [InlineData(null, 1, false, "dialogue")]
    public void OverviewNeighbor_WrapsOverTheOverviewSectionsOnly(string? current, int direction, bool liveGen, string expected)
    {
        Assert.Equal(expected, OverviewNeighbor(current, direction, liveGen));
    }

    [Fact]
    public void OverviewNeighbor_FromTextNeverOpensThePronunciationList()
    {
        var visited = new List<string>();
        var page = Text;
        for (var i = 0; i < OverviewSections(true).Count; i++)
        {
            page = OverviewNeighbor(page, 1, liveGen: true);
            visited.Add(page);
        }

        Assert.DoesNotContain(Pronunciation, visited);
        Assert.Equal(Text, visited[^1]);
    }

    [Theory]
    [InlineData("pronunciation", "text")]
    [InlineData("text", null)]
    [InlineData("dialogue", null)]
    [InlineData(null, null)]
    public void ParentOf_IsTheSectionOfADrillDownOnly(string? id, string? expected)
    {
        Assert.Equal(expected, ParentOf(id));
    }

    [Theory]
    [InlineData("pronunciation", true)]
    [InlineData("text", false)]
    [InlineData(null, false)]
    public void IsDrillDown_IsTrueOnlyForThePronunciationList(string? id, bool expected)
    {
        Assert.Equal(expected, IsDrillDown(id));
    }

    [Theory]
    [InlineData("pronunciation", "text")]
    [InlineData("text", null)]
    [InlineData("storage", null)]
    public void BackTarget_DrillDownGoesToItsSection_SectionPageGoesToTheOverview(string page, string? expected)
    {
        Assert.Equal(expected, BackTarget(page));
    }

    [Theory]
    [InlineData("pronunciation", "Pronunciation list")]
    [InlineData("text", "Text")]
    [InlineData("bubbles", "NPC Bubbles")]
    [InlineData("3d", "3D audio")]
    [InlineData("developer", "Developer mode")]
    public void TitleKeyOf_CoversSectionsAndDrillDowns(string id, string expected)
    {
        Assert.Equal(expected, TitleKeyOf(id));
    }

    [Theory]
    [InlineData("pronunciation", true, "pronunciation")]
    [InlineData("pronunciation", false, null)]
    [InlineData("chat", false, null)]
    [InlineData("chat", true, "chat")]
    [InlineData("text", false, "text")]
    [InlineData("help", true, null)]
    [InlineData(null, true, null)]
    public void PageAfterModeChange_KeepsThePronunciationListOnlyWithLiveGeneration(string? page, bool liveGen, string? expected)
    {
        Assert.Equal(expected, PageAfterModeChange(page, liveGen));
    }

    [Theory]
    [InlineData(NodeKind.DevOnly, false, true, false)]
    [InlineData(NodeKind.DevOnly, true, false, true)]
    [InlineData(NodeKind.LiveGenOnly, true, false, false)]
    [InlineData(NodeKind.LiveGenOnly, false, true, true)]
    [InlineData(NodeKind.Always, false, false, true)]
    public void NodeShown_FollowsItsCondition(NodeKind kind, bool dev, bool liveGen, bool expected)
    {
        Assert.Equal(expected, NodeShown(kind, dev, liveGen));
    }

    private static Configuration FixedConfig() => new()
    {
        VoiceDialogue = true,
        VoiceBattleDialogue = false,
        AutoAdvanceTextAfterSpeechCompleted = true,
        VoiceBubble = true,
        VoiceBubblesInCity = false,
        VoiceChat = true,
        VoiceChatSay = true,
        VoiceChatParty = true,
        VoiceChatCrossLinkshell = true,
        VoiceChatPlayer = false,
        VoiceChatYell = false,
        VoiceChatShout = false,
        VoiceChatFreeCompany = false,
        VoiceChatTell = false,
        VoiceChatAlliance = false,
        VoiceChatNoviceNetwork = false,
        VoiceChatLinkshell = false,
        VoiceDialogueIn3D = true,
        VoiceChatIn3D = false,
        Voice3DAudibleRange = 0.29f,
        RemoveStutters = false,
        RemovePunctuation = true,
        LocalSaveLocation = @"C:\Audio",
        GoogleDriveUpload = false,
        GoogleDriveDownload = false,
        DeveloperMode = true,
    };

    [Theory]
    [InlineData("dialogue", "Dialogue on, battle off, auto-advance on")]
    [InlineData("bubbles", "Bubbles on, in cities off")]
    [InlineData("chat", "Chat on, 3 of 11 channels")]
    [InlineData("3d", "Dialogue on, chat off, range 29")]
    [InlineData("text", "Remove stutters off, remove punctuation on")]
    [InlineData("storage", @"C:\Audio, Google Drive off")]
    [InlineData("reset", "Mappings, voices, wipe")]
    [InlineData("developer", "Developer mode on")]
    [InlineData("help", "")]
    public void Summary_InEnglish_IsTheExactText(string id, string expected)
    {
        using (Loc.Override(ClientLanguage.English))
            Assert.Equal(expected, Summary(id, FixedConfig(), liveGen: true));
    }

    [Fact]
    public void Summary_InGerman_UsesTheTranslatedFormatAndWords()
    {
        using (Loc.Override(ClientLanguage.German))
            Assert.Equal("Sprechblasen an, in Städten aus", Summary(Bubbles, FixedConfig(), liveGen: true));
    }

    [Fact]
    public void Summary_3dWithoutLiveGeneration_HasNoChatPart()
    {
        using (Loc.Override(ClientLanguage.English))
            Assert.Equal("Dialogue on, range 29", Summary(ThreeD, FixedConfig(), liveGen: false));
    }

    [Fact]
    public void Summary_Chat_CountsExactlyTheChannelsThatAreOn()
    {
        var config = FixedConfig();
        config.VoiceChatSay = false;
        config.VoiceChatLinkshell = true;
        config.VoiceChatTell = true;

        using (Loc.Override(ClientLanguage.English))
            Assert.Equal("Chat on, 4 of 11 channels", Summary(Chat, config, liveGen: true));
    }

    [Fact]
    public void Summary_StorageWithDriveUploadOnly_SaysGoogleDriveOn()
    {
        var config = FixedConfig();
        config.GoogleDriveUpload = true;

        using (Loc.Override(ClientLanguage.English))
            Assert.Equal(@"C:\Audio, Google Drive on", Summary(Storage, config, liveGen: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Summary_StorageWithoutAFolder_SaysNoAudioFolder(string folder)
    {
        var config = FixedConfig();
        config.LocalSaveLocation = folder;

        using (Loc.Override(ClientLanguage.English))
            Assert.Equal("No audio folder, Google Drive off", Summary(Storage, config, liveGen: true));
    }

    [Fact]
    public void Summary_StorageWithALongFolder_KeepsTheFolderTail()
    {
        var config = FixedConfig();
        config.LocalSaveLocation = @"C:\Users\Someone\Documents\Games\Final Fantasy XIV\Echokraut\LocalSaves";

        string summary;
        using (Loc.Override(ClientLanguage.English))
            summary = Summary(Storage, config, liveGen: true);

        Assert.Equal(@"...inal Fantasy XIV\Echokraut\LocalSaves, Google Drive off", summary);
        Assert.Equal(MaxFolderChars, summary.IndexOf(','));
    }

    [Fact]
    public void ShortFolder_AtTheLimit_StaysWhole()
    {
        var folder = new string('a', MaxFolderChars);
        Assert.Equal(folder, ShortFolder(folder));
    }

    [Theory]
    [InlineData(0.29f, 29)]
    [InlineData(0.3f, 30)]
    [InlineData(0.57f, 57)]
    [InlineData(1f, 100)]
    [InlineData(0f, 0)]
    public void RangePercent_IsWhatTheSliderShows(float range, int expected)
    {
        Assert.Equal(expected, RangePercent(range));
    }

    private static Configuration NoSources() => new()
    {
        VoiceDialogue = false, VoiceDialogueIn3D = false,
        VoiceChat = false, VoiceChatIn3D = false,
        VoiceBubble = false,
    };

    [Fact]
    public void ThreeDRangeEnabled_NoSource_IsOff() => Assert.False(ThreeDRangeEnabled(NoSources(), liveGen: true));

    [Fact]
    public void ThreeDRangeEnabled_DialogueIn3D_IsOn()
    {
        var config = NoSources();
        config.VoiceDialogue = true;
        config.VoiceDialogueIn3D = true;
        Assert.True(ThreeDRangeEnabled(config, liveGen: false));
    }

    [Fact]
    public void ThreeDRangeEnabled_DialogueIn3DWithoutVoiceDialogue_IsOff()
    {
        var config = NoSources();
        config.VoiceDialogueIn3D = true;
        Assert.False(ThreeDRangeEnabled(config, liveGen: true));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ThreeDRangeEnabled_ChatIn3D_NeedsLiveGeneration(bool liveGen, bool expected)
    {
        var config = NoSources();
        config.VoiceChat = true;
        config.VoiceChatIn3D = true;
        Assert.Equal(expected, ThreeDRangeEnabled(config, liveGen));
    }

    [Fact]
    public void ThreeDRangeEnabled_BubblesAlone_IsOn()
    {
        var config = NoSources();
        config.VoiceBubble = true;
        Assert.True(ThreeDRangeEnabled(config, liveGen: false));
    }

    private static NpcMapData Npc(string name) => new(ObjectKind.EventNpc) { Name = name };

    private static readonly List<NpcMapData> Npcs = [Npc("A"), Npc("BB1"), Npc("B"), Npc("bb2")];
    private static readonly List<NpcMapData> Players = [Npc("P1"), Npc("BBx")];

    [Theory]
    [InlineData(ResetTarget.Npcs, "A|B|bb2")]
    [InlineData(ResetTarget.Bubbles, "BB1")]
    [InlineData(ResetTarget.Players, "P1|BBx")]
    public void EntriesFor_PicksExactlyTheTargetEntries(ResetTarget target, string expected)
    {
        Assert.Equal(expected, string.Join("|", EntriesFor(target, Npcs, Players).Select(n => n.Name)));
    }

    [Fact]
    public void EntriesFor_ReturnsANewList()
    {
        var result = EntriesFor(ResetTarget.Players, Npcs, Players);
        result.RemoveAt(0);
        Assert.Equal(["P1", "BBx"], Players.Select(p => p.Name));
    }

    [Fact]
    public void ResetTargetLabels_MatchTheEnumOrder()
    {
        Assert.Equal(
            [(int)ResetTarget.Npcs, (int)ResetTarget.Players, (int)ResetTarget.Bubbles],
            new[] { "Mapped NPCs", "Mapped players", "Mapped bubbles" }.Select(l => System.Array.IndexOf(ResetTargetLabelKeys, l)));
    }

    [Fact]
    public void ChannelColumns_AllFitAThird_IsThree()
    {
        Assert.Equal(3, ChannelColumns([80, 90, 100], rowWidth: 400, checkboxChrome: 28, spacing: 4));
    }

    [Fact]
    public void ChannelColumns_OneTooWideForAThirdButFitsAHalf_IsTwo()
    {
        Assert.Equal(2, ChannelColumns([80, 150, 100], rowWidth: 400, checkboxChrome: 28, spacing: 4));
    }

    [Fact]
    public void ChannelColumns_OneWiderThanAHalf_IsOne()
    {
        Assert.Equal(1, ChannelColumns([80, 190, 100], rowWidth: 400, checkboxChrome: 28, spacing: 4));
    }

    [Fact]
    public void NewTexts_AreTranslated()
    {
        var keys = OverviewSections(true).Select(s => s.LabelKey).Concat(ResetTargetLabelKeys).Concat(
        [
            "on", "off", "Back", "Previous", "Next", "Audible range", "Reset mapping", "Confirm reset!",
            "Dialogue {0}, battle {1}, auto-advance {2}", "Bubbles {0}, in cities {1}", "Chat {0}, {1} of {2} channels",
            "Dialogue {0}, chat {1}, range {2}", "Dialogue {0}, range {1}", "Remove stutters {0}, remove punctuation {1}",
            "{0}, Google Drive {1}", "Mappings, voices, wipe", "Developer mode {0}",
            "No live generation. Echokraut plays the audio files from the folder set in Settings > Storage and sharing.",
        ]);
        LocAssert.Translated(keys);
    }

    [Fact]
    public void DrillDownTitles_AreTranslated()
    {
        LocAssert.Translated([TitleKeyOf(Pronunciation)]);
    }
}
