using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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
            HomeView.EmptyText, HomeView.CommandHint,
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

    [Fact]
    public void HostPlatformControls_HaveTheFixedNames_AndAreRegisteredAsClickableButtons()
    {
        Assert.Equal(("button:engine:mode-local", "button:engine:mode-remote"),
            (NativeConfigWindow.EngineModeLocalControl, NativeConfigWindow.EngineModeRemoteControl));
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "Echokraut", "Windows", "Native", "NativeConfigWindow.E2eSweep.cs"));
        Assert.Contains("AddClickableButton(steps, EngineModeLocalControl, _modeLocalBtn,", source);
        Assert.Contains("AddClickableButton(steps, EngineModeRemoteControl, _modeRemoteBtn,", source);
        Assert.Equal(("button:first-time:mode-local", "wizard-remote-url"),
            (NativeFirstTimeWindow.ModeLocalControl, NativeFirstTimeWindow.RemoteUrlControl));
        var wizard = File.ReadAllText(Path.Combine(RepoRoot(), "Echokraut", "Windows", "Native", "NativeFirstTimeWindow.cs"));
        Assert.Contains("steps.Button(ModeLocalControl, _choiceLocalBtn);", wizard);
        Assert.Contains("steps.Type(RemoteUrlControl, _ekRemoteNodes?.BaseUrlInput);", wizard);
    }

    [Fact]
    public void VoicesStepIds_MatchTheFixedNames()
    {
        Assert.Equal(
            new[]
            {
                "voices", "voice-search", "page:voices/page", "button:voices:back", "button:voices:previous", "button:voices:next",
                "button:voices:sources", "button:voice-sources:back", "scroll:voice-sources:end", "scroll:voice-sources:start",
                "button:voices:sample", "button:characters:sample",
            },
            new[]
            {
                NativeConfigWindow.VoicesListName, NativeConfigWindow.VoiceSearchControl, NativeConfigWindow.VoicePageStep,
                NativeConfigWindow.VoiceBackStep, NativeConfigWindow.VoicePreviousStep, NativeConfigWindow.VoiceNextStep,
                NativeConfigWindow.VoiceSourcesStep, NativeConfigWindow.VoiceSourcesBackStep,
                NativeConfigWindow.VoiceSourcesScrollEndStep, NativeConfigWindow.VoiceSourcesScrollStartStep,
                NativeConfigWindow.VoiceSampleControl, NativeConfigWindow.CharacterSampleControl,
            });
        Assert.Equal("action:voice-page-open:Voice01", Echokraut.Services.OwnedWindowActions.VoicePageOpen("Voice01"));
        Assert.Equal("action:voice-page-set:volume=150", Echokraut.Services.OwnedWindowActions.VoicePageSet("volume", "150"));
    }

    [Fact]
    public void VoicesSweep_RegistersTheStepsInTheFixedOrder()
    {
        var body = MethodBody(File.ReadAllText(Path.Combine(RepoRoot(), "Echokraut", "Windows", "Native",
            "NativeConfigWindow.VoicesE2e.cs")), "private void AddVoicesSweep(");
        string[] order =
        [
            nameof(NativeConfigWindow.VoicesTabStep), nameof(NativeConfigWindow.VoicesListName),
            nameof(NativeConfigWindow.VoiceSearchControl), nameof(NativeConfigWindow.VoicePageStep),
            nameof(NativeConfigWindow.VoiceBackStep), nameof(NativeConfigWindow.VoicePreviousStep),
            nameof(NativeConfigWindow.VoiceNextStep), nameof(NativeConfigWindow.VoiceSourcesStep),
            nameof(NativeConfigWindow.VoiceSourcesBackStep), nameof(NativeConfigWindow.VoiceSourcesScrollEndStep),
            nameof(NativeConfigWindow.VoiceSourcesScrollStartStep),
        ];
        var positions = order.Select(name => body.IndexOf(name + ",", StringComparison.Ordinal)).ToArray();

        Assert.All(positions.Zip(order), p => Assert.True(p.First >= 0, $"{p.Second} is not registered"));
        Assert.Equal(positions.OrderBy(p => p), positions);
    }

    [Fact]
    public void RemovedVoicesSteps_AreGone()
    {
        var ids = typeof(NativeConfigWindow).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet();

        // Joined at run time: the plan's leftover grep over the code must not find the old ids in this test either.
        string[][] removed =
            [["section", "game-voice", "toggle"], ["section", "voice-pack", "toggle"], ["scroll", "voices-panel", "end"], ["scroll", "voices-panel", "start"]];
        foreach (var id in removed.Select(parts => string.Join(':', parts)))
            Assert.DoesNotContain(id, ids);
        Assert.Contains("button:voices:sources", ids);
    }

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) return source[open..(i + 1)];
        }
        return source[open..];
    }

    private static string RepoRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, ".."));
}
