
using Dalamud.Game;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Xunit;

namespace Echokraut.Tests;

[Collection(LocOverrideCollection.Name)]
public class EngineStatusViewTests
{
    private static EngineStatusInput LocalEk(bool? reachable = true, bool installed = true) => new(
        HasLiveGeneration: true,
        Engine: TTSBackends.EchokrauTTS,
        InstanceType: AlltalkInstanceType.Local,
        Reachable: reachable,
        LocalInstalled: installed,
        Installing: false,
        Starting: false,
        Running: false,
        Stopping: false,
        BatchActive: false,
        ModelName: null,
        WrapperVersionLabel: null);

    private static EngineStatus English(EngineStatusInput input)
    {
        using (Loc.Override(ClientLanguage.English))
            return EngineStatusView.For(input);
    }

    [Theory]
    [InlineData(true, "Backend: online", EngineStatusColor.Online)]
    [InlineData(false, "Backend: offline", EngineStatusColor.Offline)]
    [InlineData(null, "Backend: checking...", EngineStatusColor.Online)]
    public void StateTextAndColor_FollowReachability(bool? reachable, string text, EngineStatusColor color)
    {
        var status = English(LocalEk(reachable));

        Assert.Equal((text, color), (status.StateText, status.Color));
    }

    [Fact]
    public void NoLiveGeneration_IsAudioFilesOnly_NeutralWithoutStartStop()
    {
        var status = English(LocalEk(reachable: false) with { HasLiveGeneration = false, InstanceType = AlltalkInstanceType.None });

        Assert.Equal(("Audio Files Only", EngineStatusColor.Neutral, "Audio Files Only", "", false),
            (status.StateText, status.Color, status.TitleLine, status.DetailLine, status.ShowsStartStop));
    }

    [Fact]
    public void Colors_AreTheVoiceClipManagerFooterColors()
    {
        Assert.Equal((0.6f, 0.85f, 0.6f, 1f), Rgba4(EngineStatusView.Rgba(EngineStatusColor.Online)));
        Assert.Equal((1.0f, 0.4f, 0.4f, 1f), Rgba4(EngineStatusView.Rgba(EngineStatusColor.Offline)));
        Assert.Equal((0.75f, 0.75f, 0.75f, 1f), Rgba4(EngineStatusView.Rgba(EngineStatusColor.Neutral)));
    }

    private static (float, float, float, float) Rgba4(System.Numerics.Vector4 v) => (v.X, v.Y, v.Z, v.W);

    [Fact]
    public void LocalNotInstalled_HasNoStartStop()
    {
        var status = English(LocalEk(installed: false));

        Assert.Equal((false, false, false), (status.ShowsStartStop, status.StartStopEnabled, status.StartEnabled));
    }

    [Fact]
    public void LocalInstalledNotRunning_ShowsEnabledStart()
    {
        var status = English(LocalEk());

        Assert.Equal((true, true, "Start", false), (status.ShowsStartStop, status.StartStopEnabled, status.StartStopLabel, status.StartStopStops));
    }

    [Fact]
    public void Installing_DisablesStart()
    {
        var status = English(LocalEk() with { Installing = true });

        Assert.Equal((true, false, "Start"), (status.ShowsStartStop, status.StartStopEnabled, status.StartStopLabel));
    }

    [Fact]
    public void BatchActive_DisablesStart()
    {
        var status = English(LocalEk() with { BatchActive = true });

        Assert.Equal((true, false, "Start"), (status.ShowsStartStop, status.StartStopEnabled, status.StartStopLabel));
    }

    [Fact]
    public void BatchActive_KeepsStopUsable_LikeTheEngineTab()
    {
        var status = English(LocalEk() with { Running = true, BatchActive = true });

        Assert.Equal((true, "Stop"), (status.StartStopEnabled, status.StartStopLabel));
    }

    [Fact]
    public void Starting_ShowsEnabledStop()
    {
        var status = English(LocalEk() with { Starting = true });

        Assert.Equal((true, "Stop", true, false), (status.StartStopEnabled, status.StartStopLabel, status.StopEnabled, status.StartEnabled));
    }

    [Fact]
    public void Running_ShowsEnabledStop()
    {
        var status = English(LocalEk() with { Running = true });

        Assert.Equal((true, "Stop", true), (status.StartStopEnabled, status.StartStopLabel, status.StartStopStops));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Stopping_ShowsDisabledStop(bool stillRunning)
    {
        var status = English(LocalEk() with { Running = stillRunning, Stopping = true });

        Assert.Equal((true, false, "Stop"), (status.ShowsStartStop, status.StartStopEnabled, status.StartStopLabel));
    }

    [Fact]
    public void InvalidPathOrBlockedLanguage_DisablesStart()
    {
        Assert.Equal((false, false),
            (English(LocalEk() with { PathValid = false }).StartStopEnabled,
             English(LocalEk() with { LanguageBlocked = true }).StartStopEnabled));
    }

    [Theory]
    [InlineData(TTSBackends.EchokrauTTS)]
    [InlineData(TTSBackends.Alltalk)]
    public void Remote_NeverShowsStartStop(TTSBackends engine)
    {
        var status = English(LocalEk() with { Engine = engine, InstanceType = AlltalkInstanceType.Remote, Running = true });

        Assert.Equal((false, false), (status.ShowsStartStop, status.StartStopEnabled));
    }

    [Fact]
    public void AlltalkLocalInstall_ShowsStartStop()
    {
        var status = English(LocalEk() with { Engine = TTSBackends.Alltalk });

        Assert.Equal((true, true, "Start"), (status.ShowsStartStop, status.StartStopEnabled, status.StartStopLabel));
    }

    [Theory]
    [InlineData(TTSBackends.EchokrauTTS, AlltalkInstanceType.Local, true, "EchokrauTTS - Local - online")]
    [InlineData(TTSBackends.EchokrauTTS, AlltalkInstanceType.Remote, false, "EchokrauTTS - Remote - offline")]
    [InlineData(TTSBackends.Alltalk, AlltalkInstanceType.Remote, null, "AllTalk - Remote - checking...")]
    public void TitleLine_IsEngineModeAndState(TTSBackends engine, AlltalkInstanceType type, bool? reachable, string expected)
    {
        Assert.Equal(expected, English(LocalEk(reachable) with { Engine = engine, InstanceType = type }).TitleLine);
    }

    [Fact]
    public void TitleLine_LocalLifecycleStateWinsOverReachability()
    {
        Assert.Equal(
            ("EchokrauTTS - Local - Starting...", "EchokrauTTS - Local - Stopping...", "EchokrauTTS - Local - Installing..."),
            (English(LocalEk(false) with { Starting = true }).TitleLine,
             English(LocalEk(true) with { Running = true, Stopping = true }).TitleLine,
             English(LocalEk(false) with { Installing = true }).TitleLine));
    }

    [Fact]
    public void DetailLine_LocalEchokrauTts_HasModelAndWrapperLabel()
    {
        var status = English(LocalEk() with { ModelName = "omnivoice", WrapperVersionLabel = "Wrapper: 0.0.0.2 (latest: 0.0.0.3)" });

        Assert.Equal("TTS model: omnivoice - Wrapper: 0.0.0.2 (latest: 0.0.0.3)", status.DetailLine);
    }

    [Fact]
    public void DetailLine_RemoteOrAlltalk_HasNoWrapperLabel()
    {
        var remote = LocalEk() with { InstanceType = AlltalkInstanceType.Remote, ModelName = "omnivoice", WrapperVersionLabel = "Wrapper: 1" };
        var alltalk = LocalEk() with { Engine = TTSBackends.Alltalk, WrapperVersionLabel = "Wrapper: 1" };

        Assert.Equal(("TTS model: omnivoice", ""), (English(remote).DetailLine, English(alltalk).DetailLine));
    }

    [Fact]
    public void Texts_AreTranslated()
    {
        LocAssert.Translated(["Local", "Remote", "online", "offline", "checking...", "TTS model: {0}", "Start", "Stop",
            "Audio Files Only", "Installing...", "Starting...", "Stopping..."]);
    }

    [Fact]
    public void German_UsesTranslatedTitleAndLabel()
    {
        using (Loc.Override(ClientLanguage.German))
        {
            var status = EngineStatusView.For(LocalEk(false));
            Assert.Equal(("EchokrauTTS - Lokal - offline", "Starten"), (status.TitleLine, status.StartStopLabel));
        }
    }

    [Fact]
    public void LocalHostingUnsupported_InLocalMode_SaysWhy_AndBlocksStart()
    {
        var status = English(LocalEk() with { LocalHostingUnsupported = true });

        Assert.Equal("Local hosting is not available on macOS", status.StateText);
        Assert.Equal(EngineStatusColor.Offline, status.Color);
        Assert.Equal("EchokrauTTS - Local - Local hosting is not available on macOS", status.TitleLine);
        Assert.False(status.StartEnabled);
        Assert.False(status.StartStopEnabled);
    }

    [Fact]
    public void LocalHostingUnsupported_InRemoteMode_KeepsTheTexts_ButStillNeverStartsLocally()
    {
        var remote = LocalEk() with { InstanceType = AlltalkInstanceType.Remote };

        var before = English(remote);
        var after = English(remote with { LocalHostingUnsupported = true });

        Assert.Equal(before with { StartEnabled = false }, after);
        Assert.True(before.StartEnabled);
    }
}
