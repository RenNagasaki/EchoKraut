using System.Collections.Generic;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Windows.E2eUi;
using Echokraut.Windows.Native;
using Xunit;
using Nodes = Echokraut.Windows.Native.NativeEchokrauTtsBuilder.LocalInstanceNodes;
using Role = Echokraut.Windows.Native.NativeEchokrauTtsBuilder.LocalNodeRole;

namespace Echokraut.Tests;

public class NativeEchokrauTtsBuilderTests
{
    [Fact]
    public void StatusLine_ShowsWhyTheLaunchEnded()
        => Assert.Equal("EchokrauTTS stopped: no model",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusLine(true, "bad path", "EchokrauTTS stopped: no model"));

    [Fact]
    public void StatusLine_BadPathComesFirst()
        => Assert.Equal("bad path",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusLine(false, "bad path", "EchokrauTTS stopped: no model"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void StatusLine_NothingToSay_IsHidden(string? launchFailure)
        => Assert.Null(NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusLine(true, "bad path", launchFailure));

    [Theory]
    [InlineData("Running with 16 diffusion steps", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OmniVoiceStatusShown_OnlyForANonEmptyText(string? status, bool expected)
        => Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.StatusShown(status!));

    [Fact]
    public void LayoutKey_ChangesWhenTheStatusAppearsOrVanishes()
    {
        Assert.Equal("omnivoice|False|True|True|False|True", NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", false, true, true, false, true));
        Assert.Equal("omnivoice|True|True|True|False|True", NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", true, true, true, false, true));
    }

    [Fact]
    public void LayoutKey_ChangesWhenTheVersionLineAppearsOrVanishes()
        => Assert.NotEqual(
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", true, false, true, false, true),
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", true, true, true, false, true));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void VersionRowShown_FollowsTheLocalInstall(bool localInstall, bool expected)
    {
        var config = new Configuration();
        config.EchokrauTts.LocalInstall = localInstall;
        Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.VersionRowShown(config));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void EngineStorageButtonShown_OnlyWithALocalInstall(bool localInstall, bool expected)
    {
        var config = new Configuration();
        config.EchokrauTts.LocalInstall = localInstall;
        Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.EngineStorageButtonShown(config));
    }

    [Fact]
    public void LayoutKey_ChangesWithTheEngine()
        => Assert.NotEqual(
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, true, false, true),
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", false, true, true, false, true));

    // Frame order in both windows: IsShownFor (BeginFrame) -> Update (Stage) -> LayoutKey (Applied).
    [Fact]
    public void FrameLatch_StatusStagedInFrameN_IsVisibleAndKeyedTogetherInFrameNPlus1()
    {
        var latch = new NativeEchokrauTtsBuilder.FrameLatch();

        var visibleN = latch.BeginFrame();
        latch.Stage(true);
        var keyN = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false, true);

        var visibleN1 = latch.BeginFrame();
        latch.Stage(true);
        var keyN1 = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false, true);

        Assert.False(visibleN);
        Assert.Equal("omnivoice|False|True|True|False|True", keyN);
        Assert.True(visibleN1);
        Assert.Equal("omnivoice|True|True|True|False|True", keyN1);
    }

    [Fact]
    public void FrameLatch_StatusClearedInFrameN_HidesAndRekeysTogetherInFrameNPlus1()
    {
        var latch = new NativeEchokrauTtsBuilder.FrameLatch();
        latch.Stage(true);
        latch.BeginFrame();

        var visibleN = latch.BeginFrame();
        latch.Stage(false);
        var keyN = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false, true);

        var visibleN1 = latch.BeginFrame();
        var keyN1 = NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("omnivoice", latch.Applied, true, true, false, true);

        Assert.True(visibleN);
        Assert.Equal("omnivoice|True|True|True|False|True", keyN);
        Assert.False(visibleN1);
        Assert.Equal("omnivoice|False|True|True|False|True", keyN1);
    }

    private static Configuration Config(bool developerMode, string modelUrl = "", string voicesUrl = "")
    {
        var config = new Configuration { DeveloperMode = developerMode };
        config.EchokrauTts.CustomModelUrl = modelUrl;
        config.EchokrauTts.CustomVoicesUrl = voicesUrl;
        return config;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void CustomDataShown_FollowsDeveloperMode(bool developerMode, bool expected)
        => Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.CustomDataShown(Config(developerMode)));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void TestInstallShown_NeedsTheZipAndDeveloperMode(bool available, bool developerMode, bool expected)
        => Assert.Equal(expected,
            NativeEchokrauTtsBuilder.LocalInstanceNodes.TestInstallShown(available, Config(developerMode)));

    [Theory]
    [InlineData(false, "https://example.org/model.zip", "", true)]
    [InlineData(false, "", "https://example.org/voices.zip", true)]
    [InlineData(false, "", "", false)]
    [InlineData(false, "   ", "", false)]
    [InlineData(true, "https://example.org/model.zip", "https://example.org/voices.zip", false)]
    public void CustomDataHintShown_OnlyWithDeveloperModeOffAndAStoredUrl(bool developerMode, string modelUrl,
                                                                          string voicesUrl, bool expected)
        => Assert.Equal(expected, NativeEchokrauTtsBuilder.LocalInstanceNodes.CustomDataHintShown(
            Config(developerMode, modelUrl, voicesUrl)));

    [Fact]
    public void LayoutKey_ChangesWithDeveloperMode()
    {
        Assert.Equal("pocket|False|True|True|False|True",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, true, false, true));
        Assert.Equal("pocket|False|True|False|False|True",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, false, false, true));
    }

    [Fact]
    public void LayoutKey_ChangesWhenTheCustomDataHintAppears()
        => Assert.Equal("pocket|False|True|False|True|True",
            NativeEchokrauTtsBuilder.LocalInstanceNodes.ComposeLayoutKey("pocket", false, true, false, true, true));

    [Fact]
    public void LayoutKey_DiffersForTheOpenAndTheClosedFold()
    {
        Assert.Equal("pocket|False|True|False|False|True", Nodes.ComposeLayoutKey("pocket", false, true, false, false, true));
        Assert.Equal("pocket|False|True|False|False|False", Nodes.ComposeLayoutKey("pocket", false, true, false, false, false));
    }

    [Fact]
    public void LayoutKey_MasksTheOmniVoiceStatusWhileTheFoldIsClosed()
    {
        Assert.Equal("omnivoice|False|True|True|False|False", Nodes.ComposeLayoutKey("omnivoice", true, true, true, false, false));
        Assert.Equal(Nodes.ComposeLayoutKey("omnivoice", false, true, true, false, false),
            Nodes.ComposeLayoutKey("omnivoice", true, true, true, false, false));
    }

    // An engine change and a fold close in one frame: the key still changes, so the panel re-flows.
    [Fact]
    public void LayoutKey_ChangesWhenEngineAndFoldChangeTogether()
        => Assert.NotEqual(Nodes.ComposeLayoutKey("pocket", false, true, false, false, true),
            Nodes.ComposeLayoutKey("omnivoice", false, true, false, false, false));

    [Theory]
    [InlineData((int)Role.Advanced, true)]
    [InlineData((int)Role.CustomData, true)]
    [InlineData((int)Role.Plain, false)]
    [InlineData((int)Role.Version, false)]
    [InlineData((int)Role.CustomDataHint, false)]
    public void InFold_HoldsTheAdvancedOptionsAndTheCustomDataRows(int role, bool expected)
        => Assert.Equal(expected, Nodes.InFold((Role)role));

    private static Configuration EngineConfig(string engine, bool developerMode = false)
    {
        var config = new Configuration { DeveloperMode = developerMode, BackendSelection = TTSBackends.EchokrauTTS };
        config.EchokrauTts.TtsEngine = engine;
        config.EchokrauTts.InstanceType = AlltalkInstanceType.Local;
        return config;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ShownFor_AnInScopeFoldNodeFollowsTheFold(bool advancedExpanded, bool expected)
        => Assert.Equal(expected, Nodes.ShownFor(Role.Advanced, EngineOptionGroup.Pocket, EngineConfig("pocket"), advancedExpanded));

    [Fact]
    public void ShownFor_AnOutOfScopeFoldNodeStaysHiddenWithTheFoldOpen()
        => Assert.False(Nodes.ShownFor(Role.Advanced, EngineOptionGroup.Pocket, EngineConfig("xtts"), true));

    [Fact]
    public void ShownFor_TheResponseCacheNeedsOnlyTheOpenFold()
    {
        Assert.True(Nodes.ShownFor(Role.Advanced, EngineOptionGroup.None, EngineConfig("xtts"), true));
        Assert.False(Nodes.ShownFor(Role.Advanced, EngineOptionGroup.None, EngineConfig("xtts"), false));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void ShownFor_DeveloperRowsNeedDeveloperModeAndTheOpenFold(bool developerMode, bool advancedExpanded, bool expected)
        => Assert.Equal(expected,
            Nodes.ShownFor(Role.CustomData, EngineOptionGroup.None, EngineConfig("xtts", developerMode), advancedExpanded));

    [Fact]
    public void ShownFor_TheCustomDataHintShowsWithTheFoldClosed()
    {
        var config = EngineConfig("xtts");
        config.EchokrauTts.CustomModelUrl = "https://example.org/model.zip";
        Assert.True(Nodes.ShownFor(Role.CustomDataHint, EngineOptionGroup.None, config, false));
    }

    [Fact]
    public void ShownFor_PlainNodesIgnoreTheFold()
        => Assert.True(Nodes.ShownFor(Role.Plain, EngineOptionGroup.None, EngineConfig("pocket"), false));

    [Fact]
    public void EngineScopeShown_IgnoresTheFold()
    {
        var config = EngineConfig("pocket");
        Assert.True(Nodes.EngineScopeShown(Role.Advanced, EngineOptionGroup.Pocket, config));
        Assert.False(Nodes.EngineScopeShown(Role.Advanced, EngineOptionGroup.OmniVoice, config));
    }

    private sealed class FakeDropDown : ISweepDropDown
    {
        public int Opened;
        public void Open() => Opened++;
        public void Close() { }
        public nint Node => 1;
        public nint FocusCollisionNode => 2;
    }

    private sealed record SweepRun(E2eSweepSteps Steps, Dictionary<string, FakeDropDown> DropDowns, List<string> Log);

    // The fold state is no input of the sweep: the case list is the same whether the fold is open or closed.
    private static SweepRun Sweep(Configuration config)
    {
        var dropDowns = new Dictionary<string, FakeDropDown>
        {
            [DropDownNames.Engine] = new(), [DropDownNames.PocketLayers] = new(),
            [DropDownNames.PocketSteps] = new(), [DropDownNames.OmniVoiceSteps] = new(),
        };
        var log = new List<string>();
        var entries = new[]
        {
            new Nodes.SweepDropDownEntry(DropDownNames.Engine, dropDowns[DropDownNames.Engine], false,
                Nodes.EngineScopeShown(Role.Plain, EngineOptionGroup.None, config)),
            new Nodes.SweepDropDownEntry(DropDownNames.PocketLayers, dropDowns[DropDownNames.PocketLayers], true,
                Nodes.EngineScopeShown(Role.Advanced, EngineOptionGroup.Pocket, config)),
            new Nodes.SweepDropDownEntry(DropDownNames.PocketSteps, dropDowns[DropDownNames.PocketSteps], true,
                Nodes.EngineScopeShown(Role.Advanced, EngineOptionGroup.Pocket, config)),
            new Nodes.SweepDropDownEntry(DropDownNames.OmniVoiceSteps, dropDowns[DropDownNames.OmniVoiceSteps], true,
                Nodes.EngineScopeShown(Role.Advanced, EngineOptionGroup.OmniVoice, config)),
        };
        var steps = new E2eSweepSteps();
        Nodes.AddSweepCases(steps, config, entries,
            () => { log.Add("navigate"); return true; },
            () => { log.Add("navigate+fold"); return true; },
            [DropDownSwitch.Of(DropDownSwitchIds.TopTab, () => log.Add("top-tab"))],
            DropDownSwitch.Of(DropDownSwitchIds.EkAdvancedCollapse, () => log.Add("fold-close")));
        return new SweepRun(steps, dropDowns, log);
    }

    [Fact]
    public void AddSweepCases_PocketDeclaresBothPocketDropDownsWithTheFoldSwitch()
    {
        var run = Sweep(EngineConfig("pocket"));

        Assert.Equal(["engine", "pocket-layers", "pocket-steps"], run.Steps.DropDownCases.Select(c => c.Name));
        Assert.Equal(["top-tab"], run.Steps.DropDownCases[0].Switches);
        Assert.Equal(["top-tab", "ek-advanced-collapse"], run.Steps.DropDownCases[1].Switches);
        Assert.Equal(["top-tab", "ek-advanced-collapse"], run.Steps.DropDownCases[2].Switches);
        Assert.Contains("dropdown:pocket-layers:open", run.Steps.Names);
        Assert.Contains("dropdown:pocket-steps:open", run.Steps.Names);
        Assert.Equal([new OwnedWindowDropDownSkip("omnivoice-steps", "engine pocket does not show it")], run.Steps.Skips);
    }

    [Fact]
    public void AddSweepCases_AFoldDropDownOpensTheFoldBeforeItOpens()
    {
        var run = Sweep(EngineConfig("pocket"));

        Assert.True(run.Steps.Run("dropdown:pocket-layers:open"));
        Assert.True(run.Steps.Run("switch:pocket-layers:ek-advanced-collapse"));

        Assert.Equal(["navigate+fold", "fold-close"], run.Log);
        Assert.Equal(1, run.DropDowns[DropDownNames.PocketLayers].Opened);
    }

    [Fact]
    public void AddSweepCases_TheTtsModelDropDownKeepsOnlyTheWindowNavigate()
    {
        var run = Sweep(EngineConfig("pocket"));

        Assert.True(run.Steps.Run("dropdown:engine:open"));

        Assert.Equal(["navigate"], run.Log);
        Assert.Equal(1, run.DropDowns[DropDownNames.Engine].Opened);
    }

    [Fact]
    public void AddSweepCases_SkipsAllWhileTheLocalSectionIsNotShown()
    {
        var config = EngineConfig("pocket");
        config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;

        var run = Sweep(config);

        Assert.Empty(run.Steps.DropDownCases);
        Assert.Equal(4, run.Steps.Skips.Count);
        Assert.All(run.Steps.Skips, s => Assert.Equal("EchokrauTTS local section not shown (EchokrauTTS, Remote)", s.Reason));
    }
}
