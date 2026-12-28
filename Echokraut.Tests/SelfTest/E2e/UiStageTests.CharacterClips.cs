using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Echokraut.Enums;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Parts <c>character-clips</c> and <c>character-volume</c> in the stage; their checks: <see cref="E2eCharacterClipsPartTests"/>.</summary>
public partial class UiStageTests
{
    private CharacterClipsRig ClipsRig(bool engineRuns = true)
    {
        var rig = new CharacterClipsRig(_windows, MainWindow());
        _characterClips = rig.Seams;
        _partTime = rig.Time;
        _ek.Setup(e => e.InstanceRunning).Returns(engineRuns);
        return rig;
    }

    [Fact]
    public async Task CharacterParts_RunAfterTheListSeedIsGone_AndBeforeTheVoicePack()
    {
        var state = Selecting("ui:nope");

        var detail = (await RunSelected(state)).Detail;

        Assert.Contains(", search, character-clips, character-volume, voice-pack, ", detail);
    }

    [Fact]
    public async Task Selection_CharacterClipsOnly_RunsJustThatPart_AndPasses()
    {
        using var rig = ClipsRig();
        var state = Selecting("ui:character-clips");

        var r = await RunSelected(state);

        Assert.Equal(new[] { "ui:character-clips" }, UiResults(state));
        Assert.Contains("Cancel and X keep 8, Delete leaves A 0, B 2", state.ResultOf("ui:character-clips")!.Detail);
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Empty(rig.SeededNames());
    }

    [Fact]
    public async Task Selection_CharacterVolumeOnly_NeedsNoEngine_AndPasses()
    {
        using var rig = ClipsRig(engineRuns: false);
        var state = Selecting("ui:character-volume");

        var r = await RunSelected(state);

        Assert.Equal(new[] { "ui:character-volume" }, UiResults(state));
        Assert.Contains("A stores 37%, B 100%", state.ResultOf("ui:character-volume")!.Detail);
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
    }

    [Fact]
    public async Task CharacterClips_EngineNotRunning_IsSkippedWithItsName_WithoutASeed()
    {
        using var rig = ClipsRig(engineRuns: false);
        var state = OnlyPart("character-clips");

        var r = await RunPart("character-clips", state);

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Equal($"The engine {_config.EchokrauTts.TtsBackendArg} is not running: not started", r.Detail);
        Assert.Empty(rig.Asked);
        Assert.Empty(state.CreatedIds);
    }

    [Fact]
    public async Task CharacterClips_WithoutLiveGeneration_IsSkipped()
    {
        using var rig = ClipsRig();
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;

        var r = await RunPart("character-clips");

        Assert.Equal((SelfTestOutcome.Skipped, "No live generation: no clip can be generated."), (r.Outcome, r.Detail));
        Assert.Empty(rig.Asked);
    }

    // The sweep clicks every listed step: these would generate, delete and overwrite the volume of real characters.
    [Theory]
    [InlineData(nameof(OwnedWindowActions.CharactersGenerateAll), "GuardedAction")]
    [InlineData(nameof(OwnedWindowActions.CharactersGenerateStop), "GuardedAction")]
    [InlineData(nameof(OwnedWindowActions.CharacterGenerateMissing), "GuardedAction")]
    [InlineData(nameof(OwnedWindowActions.CharacterDeleteSaved), "GuardedAction")]
    [InlineData(nameof(OwnedWindowActions.CharacterDeleteConfirm), "GuardedAction")]
    [InlineData(nameof(OwnedWindowActions.CharacterDeleteCancel), "GuardedAction")]
    [InlineData(nameof(OwnedWindowActions.CharacterDragVolumeNextPrefix), "GuardedCommand")]
    public void CharacterActions_AreRegisteredOnce_InTheCharactersSweep_NeverAsASweepStep(string action, string registration)
    {
        var use = new Regex($@"(\w+)\(\s*[\w.]*OwnedWindowActions\.{action}\b");
        var sources = Directory.GetFiles(Path.Combine(TestPaths.RepoRoot, "Echokraut", "Windows"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText).ToList();
        var body = SourceBody(sources.Single(s => s.Contains("void AddCharactersSweep(", StringComparison.Ordinal)), "void AddCharactersSweep(");

        Assert.Equal(1, sources.Sum(s => Regex.Count(s, $@"OwnedWindowActions\.{action}\b")));
        Assert.Equal([registration], use.Matches(body).Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void DragAndNext_NeverFlushesTheVolumeItself()
    {
        var source = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "Echokraut", "Windows", "Native", "NativeConfigWindow.CharactersE2e.cs"));
        var body = SourceBody(source, "bool DragVolumeAndNextForStage(");

        Assert.DoesNotContain("FlushPageVolume", body + SourceBody(source, "bool DragPageVolume("));
        Assert.Contains("DragPageVolume(arg)", body);
        Assert.Contains("OnPageNextClick();", body);
    }

    private static string SourceBody(string source, string signature)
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
}
