using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Enums;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Parts <c>character-clips</c>, <c>character-volume</c> and <c>batch-voiceless</c> in the stage; their checks: <see cref="E2eCharacterClipsPartTests"/>.</summary>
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

        Assert.Contains(", search, character-clips, character-volume, batch-voiceless, voice-pack, ", detail);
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

    /// <summary>The stage as it is when every voice is disabled: no key for a seeded character.</summary>
    private async Task<E2eStageReport> RunVoicelessWithoutAVoiceKey(E2eCharacterClipsSeams seams)
    {
        var state = OnlyPart("batch-voiceless");
        var stage = new UiStage(
            new E2eUiDriver(_windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(200)),
            Process, () => _registered, _config, _wizard, _changelog, _ek.Object,
            new E2eSelfReload(_ek.Object, _at.Object, _config, "unused.dll", (_, _) => Task.FromResult(false)),
            null, a => { a(); return Task.CompletedTask; }, () => _language, Version, _platform,
            poll: TimeSpan.FromMilliseconds(1), time: _partTime, voiceKey: () => null, characterClips: seams);
        await stage.RunAsync(new E2eContext(state, () => { }, _ => { }), CancellationToken.None);
        return state.ResultOf("ui:batch-voiceless")!;
    }

    [Fact]
    public async Task BatchVoiceless_EveryVoiceDisabledAlready_StillRuns_AndPasses()
    {
        using var rig = ClipsRig();
        VoiceRows.Add(rig.Db, "off.wav", enabled: false);

        var r = await RunVoicelessWithoutAVoiceKey(rig.Seams);

        Assert.StartsWith("Generate all missing without a usable voice: A 0, B 0, C 0, ", r.Detail);
        Assert.DoesNotContain("enabled again", r.Detail);
        Assert.False(Assert.Single(rig.Db.GetVoices()).IsEnabled);
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Empty(rig.SeededNames());
    }

    [Fact]
    public async Task BatchVoiceless_NotWired_IsSkipped()
    {
        using var rig = ClipsRig();

        var r = await RunVoicelessWithoutAVoiceKey(rig.Seams with { Voiceless = null });

        Assert.Equal((SelfTestOutcome.Skipped, "No voiceless seams wired."), (r.Outcome, r.Detail));
        Assert.Empty(rig.Asked);
    }

    [Fact]
    public async Task BatchVoiceless_EngineNotRunning_IsSkippedWithItsName_WithoutASeed()
    {
        using var rig = ClipsRig(engineRuns: false);
        VoiceRows.Seed(rig.Db);
        var state = OnlyPart("batch-voiceless");

        var r = await RunPart("batch-voiceless", state);

        Assert.Equal((SelfTestOutcome.Skipped, $"The engine {_config.EchokrauTts.TtsBackendArg} is not running: not started."), (r.Outcome, r.Detail));
        Assert.Empty(rig.Asked);
        Assert.Empty(state.CreatedIds);
    }

    [Fact]
    public async Task BatchVoiceless_WithoutLiveGeneration_IsSkipped()
    {
        using var rig = ClipsRig();
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;

        var r = await RunPart("batch-voiceless");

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
