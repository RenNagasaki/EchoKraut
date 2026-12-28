using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Part <c>update-config</c>; the config swap itself: <see cref="E2eStartupResetTests"/>.</summary>
public partial class UiStageTests
{
    private E2eUpdateConfigSeams? _updateConfig;

    private sealed class UpdateRig : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "ek-e2e-update-" + Guid.NewGuid().ToString("N"));
        public string InstallRoot => Path.Combine(_root, "install");
        public string E2eDirectory => Path.Combine(_root, "Echokraut-e2e");
        public string ConfigFile => Path.Combine(_root, "Echokraut.json");
        public string Prepared => Path.Combine(E2eDirectory, E2eStartupReset.PreparedConfigFileName);
        public string Folder = "";
        public bool UnsavedLineMakesTheFolder;
        public bool SavedLineMakesTheFolder = true;
        public string Hint = Loc.S(DeveloperModeView.GameDataToolsChatLine);
        public string SavedNextTo = "";
        public float? AppliedRange;

        public UpdateRig()
        {
            Directory.CreateDirectory(InstallRoot);
            Directory.CreateDirectory(E2eDirectory);
            File.WriteAllText(ConfigFile, """{"$type":"x","DeveloperMode":true,"Voice3DAudibleRange":0.47}""");
        }

        public E2eUpdateConfigSeams Seams(Configuration config) => new(ConfigFile, E2eDirectory,
            (_, _) =>
            {
                Assert.False(config.VoiceChatFreeCompany);
                if (UnsavedLineMakesTheFolder) Directory.CreateDirectory(Folder);
                return Task.FromResult<string?>(null);
            },
            (_, _) =>
            {
                Assert.True(config is { VoiceChat: true, VoiceChatPlayer: true, VoiceChatFreeCompany: true });
                if (SavedLineMakesTheFolder) Directory.CreateDirectory(Folder);
                return Task.FromResult<(string?, string?)>(($"{Folder}{SavedNextTo}/Me//a.wav", null));
            },
            async (action, _, _) => { await action(); return [Hint]; },
            range => AppliedRange = range);

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private (UpdateRig Rig, E2eState State) UpdateSetup()
    {
        var rig = new UpdateRig();
        _updateConfig = rig.Seams(_config);
        _ek.Setup(e => e.InstanceRunning).Returns(true);
        _config.Voice3DAudibleRange = 0.3f;
        _config.LocalSaveLocation = "saves";
        var state = OnlyPart("update-config");
        state.Request = state.Request with { InstallRoot = rig.InstallRoot };
        rig.Folder = UiStage.UpdateSaveFolder(state);
        return (rig, state);
    }

    /// <summary>The plugin as it loads on the applied config: options of the arming half recorded, developer mode not stored.</summary>
    private (UpdateRig Rig, E2eState State) AfterUpdateReload(bool applied = true)
    {
        var (rig, state) = UpdateSetup();
        E2eOptions.Set(state, _config, nameof(Configuration.DeveloperMode), true);
        E2eOptions.Set(state, _config, nameof(Configuration.Voice3DAudibleRange), 0.47f);
        E2eOptions.Set(state, _config, nameof(Configuration.LocalSaveLocation), rig.Folder);
        _config.DeveloperMode = false;
        state.Marks[UiStage.UpdateConfigMark] = UiStage.UpdateArmed;
        if (applied) state.Marks[E2eStartupReset.ConfigAppliedMark] = "true";
        ControlsWindow();
        return (rig, state);
    }

    private void AssertPutBack(UpdateRig rig, E2eState state)
    {
        Assert.Equal((false, 0.3f, "saves", false),
            (_config.DeveloperMode, _config.Voice3DAudibleRange, _config.LocalSaveLocation, _config.VoiceChatFreeCompany));
        Assert.Equal(0.3f, rig.AppliedRange);
        Assert.False(Directory.Exists(rig.Folder));
        Assert.False(File.Exists(rig.Prepared));
        Assert.Empty(state.Marks);
        Assert.Empty(state.TouchedOptions);
    }

    [Fact]
    public async Task UpdateConfig_NoReload_Fails_AndPutsEverythingBack()
    {
        var (rig, state) = UpdateSetup();
        using var _ = rig;

        var r = await RunPart("update-config", state);

        Assert.True(_touched);
        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("No reload", r.Detail);
        AssertPutBack(rig, state);
    }

    [Fact]
    public async Task UpdateConfig_TheWantedReload_LeavesPreparedConfigMarksAndOptions()
    {
        var (rig, state) = UpdateSetup();
        using var _ = rig;
        using var unload = new CancellationTokenSource();
        var ctx = new E2eContext(state, () => { }, text => { if (text == "reload-requested") unload.Cancel(); }, unloading: unload.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Stage("x.dll").RunAsync(ctx, unload.Token));

        Assert.Equal(["$type", "Voice3DAudibleRange"], JObject.Parse(File.ReadAllText(rig.Prepared)).Properties().Select(p => p.Name));
        Assert.Equal((state.Id, UiStage.UpdateArmed, E2eStartupReset.Sha256(rig.Prepared)),
            (state.Marks[E2eStartupReset.ConfigRequestedMark], state.Marks[UiStage.UpdateConfigMark], state.Marks[E2eStartupReset.ConfigHashMark]));
        Assert.Equal((true, 0.47f, rig.Folder), (_config.DeveloperMode, _config.Voice3DAudibleRange, _config.LocalSaveLocation));
        Assert.Null(rig.AppliedRange);
    }

    [Fact]
    public async Task UpdateConfig_StageTimeoutWhileWaiting_PutsEverythingBack()
    {
        var (rig, state) = UpdateSetup();
        using var _ = rig;
        using var timeout = new CancellationTokenSource();
        var ctx = new E2eContext(state, () => { }, text => { if (text == "reload-requested") timeout.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Stage("x.dll").RunAsync(ctx, timeout.Token));

        AssertPutBack(rig, state);
    }

    [Fact]
    public async Task UpdateConfig_AfterTheReload_Passes_AndPutsEverythingBack()
    {
        var (rig, state) = AfterUpdateReload();
        using var _ = rig;

        var r = await RunPart("update-config", state);

        Assert.Equal((SelfTestOutcome.Pass, false), (r.Outcome, _touched));
        Assert.Contains("/ekdata", _commandsRun);
        AssertPutBack(rig, state);
    }

    [Theory]
    [InlineData("developer", "developer mode is on after the update")]
    [InlineData("range", "3d-range after the update: shows 30 instead of 47, option holds 30 instead of 47")]
    [InlineData("folder-early", "the audio folder exists right after the update")]
    [InlineData("folder-unsaved", "the audio folder appeared without a saved clip")]
    [InlineData("folder-missing", "no audio folder after the first saved clip")]
    [InlineData("other-folder", "-old/Me//a.wav', not into the audio folder")]
    [InlineData("hint", "/ekdata did not print the developer mode hint")]
    public async Task UpdateConfig_OneThingWrong_FailsWithExactlyThat(string wrong, string expected)
    {
        var (rig, state) = AfterUpdateReload();
        using var _ = rig;
        switch (wrong)
        {
            case "developer": _config.DeveloperMode = true; break;
            case "range": _config.Voice3DAudibleRange = 0.3f; break;
            case "folder-early": Directory.CreateDirectory(rig.Folder); break;
            case "folder-unsaved": rig.UnsavedLineMakesTheFolder = true; break;
            case "folder-missing": rig.SavedLineMakesTheFolder = false; break;
            case "other-folder": rig.SavedNextTo = "-old"; break;
            case "hint": rig.Hint = "something else"; break;
        }

        var r = await RunPart("update-config", state);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains(expected, r.Detail);
        AssertPutBack(rig, state);
    }

    [Theory]
    [InlineData("error", "Not judged, the 0.20.0.0 config was not applied: IOException: broken")]
    [InlineData("not-applied", "Not judged, the plugin reloaded without the 0.20.0.0 config.")]
    [InlineData("again", "Not judged, the plugin reloaded again during the checks.")]
    public async Task UpdateConfig_HarnessProblem_FailsWithoutJudging(string problem, string expected)
    {
        var (rig, state) = AfterUpdateReload(applied: problem == "again");
        using var _ = rig;
        if (problem == "error") state.Marks[E2eStartupReset.ConfigErrorMark] = "IOException: broken";
        if (problem == "again") state.Marks[UiStage.UpdateConfigMark] = UiStage.UpdateChecking;

        var r = await RunPart("update-config", state);

        Assert.Equal((SelfTestOutcome.Fail, expected), (r.Outcome, r.Detail));
        Assert.Empty(_commandsRun);
        AssertPutBack(rig, state);
    }
}
