using Echokraut.Helper.Functional;
using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests;

/// <summary>Strings and step ids of the main window shell (title, Home, Characters, Developer tab, status texts).</summary>
public class NativeConfigWindowMainShellTests
{
    [Fact]
    public void NewStrings_HaveEveryTranslation()
        => LocAssert.Translated(
        [
            "Echokraut", "Backend: online", "Backend: offline", "Backend: checking...", "Audio Files Only",
            "Home", "Characters", "Engine", "Developer", "Voices", "Settings",
            HomeView.EngineSettingsLabel, HomeView.PlaybackLabel, HomeView.WhatIsVoicedLabel,
            HomeView.BattleDialogueLabel, HomeView.DetailsInSettingsLabel, HomeView.LastLineLabel,
            HomeView.EditCharacterLabel, HomeView.WhatsNewLabel, HomeView.DiscordLabel, HomeView.VersionFormat,
            HomeView.EmptyText, HomeView.CommandHint, HomeView.CharactersHint, HomeView.OpenVoiceClipManagerLabel,
            "Enabled", "Dialogue", "NPC Bubbles", "Chat", "Start", "Stop", "Game Data Tools", "Game voice characters",
            SettingsPageView.TitleKeyOf(SettingsPageView.Pronunciation),
            "Use /ek in chat to open the Echokraut window.",
        ]);

    [Fact]
    public void StepIds_FollowTheNewTabNames()
    {
        Assert.Equal(
            new[] { "tab:home", "tab:characters", "tab:voices", "tab:engine", "tab:settings", "tab:developer" },
            new[]
            {
                NativeConfigWindow.HomeTabStep, NativeConfigWindow.CharactersTabStep, NativeConfigWindow.VoicesTabStep,
                NativeConfigWindow.EngineTabStep, NativeConfigWindow.SettingsTabStep, NativeConfigWindow.DeveloperTabStep,
            });
        Assert.Equal(("scroll:engine:end", "scroll:engine:start"),
            (NativeConfigWindow.EngineScrollEndStep, NativeConfigWindow.EngineScrollStartStep));
        Assert.Equal("tab:developer/AddonTalk",
            NativeConfigWindow.DeveloperSourceTabStep(Echotools.Logging.Enums.TextSource.AddonTalk));
        Assert.Equal("page:settings/pronunciation", NativeConfigWindow.PronunciationPageStep);
        Assert.Equal(("list:home:end", "list:home:start"),
            (NativeConfigWindow.HomeScrollEndStep, NativeConfigWindow.HomeScrollStartStep));
        Assert.Equal("text:developer:open-first", NativeConfigWindow.OpenFirstLogStep);
    }
}
