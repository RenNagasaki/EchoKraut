using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Part <c>ui:host-platform</c>: the macOS local-hosting gate on the Engine tab and Home.</summary>
public partial class UiStageTests
{
    private sealed class HostRig
    {
        public int LocalEnabled;
        public int RemoteEnabled = 1;
        public bool LocalTakesClick;
        public int StartStopEnabled;
        public bool HintOnEngine = true;
        public bool StatusOnHome = true;
        public bool StatusStaysOnHome;
        public bool StartSetsFailure = true;
        public bool Listening;
        public int LocalClicks;
        public int StartStopClicks;
    }

    private static string Hint => Loc.S(HostPlatformRules.LocalUnsupportedHint);
    private static string Status => Loc.S(HostPlatformRules.LocalUnsupportedStatus);

    private HostRig HostWindow(IHostPlatformService platform)
    {
        _platform = platform;
        var rig = new HostRig();
        var cfg = MainWindow();
        var window = _windows[OwnedWindowIds.Config];
        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.EngineModeLocalControl, OwnedWindowControlKind.Button, [],
            "Local TTS", 0, 1, rig.LocalEnabled));
        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.EngineModeRemoteControl, OwnedWindowControlKind.Button, [],
            "Remote Server", 0, 1, rig.RemoteEnabled));
        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.HomeStartStopControl, OwnedWindowControlKind.Button, [],
            "Start", 0, 1, rig.StartStopEnabled));
        window.Actions[NativeConfigWindow.EngineModeLocalControl] = () =>
        {
            rig.LocalClicks++;
            if (!rig.LocalTakesClick) return false;
            _config.EchokrauTts.InstanceType = AlltalkInstanceType.Local;
            return true;
        };
        window.Actions[NativeConfigWindow.HomeStartStopControl] = () => { rig.StartStopClicks++; return false; };
        var items = window.Items!;
        window.Items = () =>
        {
            var texts = items();
            if (cfg.Tab == FakeConfigWindow.EngineTab && rig.HintOnEngine) texts.Add(new OwnedWindowText(Hint, 300, 50, false, 0, 900));
            if (cfg.Tab == FakeConfigWindow.HomeTab && rig.StatusOnHome && (rig.StatusStaysOnHome || _config.EchokrauTts.InstanceType == AlltalkInstanceType.Local))
                texts.Add(new OwnedWindowText($"EchokrauTTS - {Loc.S("Local")} - {Status}", 300, 50, false, 0, 900));
            return texts;
        };
        var failure = "";
        _ek.SetupGet(e => e.LaunchFailure).Returns(() => failure);
        _ek.Setup(e => e.StartInstance()).Callback(() => { if (rig.StartSetsFailure) failure = Status; });
        _portOpen = _ =>
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            return rig.Listening;
        };
        _config.BackendSelection = TTSBackends.EchokrauTTS;
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;
        return rig;
    }

    [Fact]
    public async Task HostPlatform_Windows_LocalUsableNoHint_NothingClickedOrWritten()
    {
        var rig = HostWindow(TestHost.Windows);
        rig.LocalEnabled = 1;
        rig.HintOnEngine = false;

        var r = await RunPart("host-platform");

        Assert.Equal(new E2eStageReport(UiStage.PartId("host-platform"), SelfTestOutcome.Pass,
            "Host WINDOWS, LocalHostingSupported True: Local usable, no hint, nothing written.", r.DurationMs), r);
        Assert.Equal(0, rig.LocalClicks);
        Assert.Equal(AlltalkInstanceType.Remote, _config.EchokrauTts.InstanceType);
        _ek.Verify(e => e.StartInstance(), Times.Never);
    }

    [Fact]
    public async Task HostPlatform_Windows_HintShown_Fails()
    {
        var rig = HostWindow(TestHost.Windows);
        rig.LocalEnabled = 1;

        var r = await RunPart("host-platform");

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith($"hint '{Hint}' shown although local hosting is supported | Host WINDOWS", r.Detail);
    }

    [Fact]
    public async Task HostPlatform_NoLocalHosting_AllRefused_Pass_ModeBack()
    {
        var rig = HostWindow(TestHost.MacOs);
        var state = OnlyPart("host-platform");

        var r = await RunPart("host-platform", state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal("Host OSX, LocalHostingSupported False: Local dimmed, refused, hint shown; a stored Local shows the status on Home, " +
                     "start refused, nothing on the engine port; mode put back.", r.Detail);
        Assert.Equal((1, 1), (rig.LocalClicks, rig.StartStopClicks));
        _ek.Verify(e => e.StartInstance(), Times.Once);
        Assert.Equal(AlltalkInstanceType.Remote, _config.EchokrauTts.InstanceType);
        Assert.DoesNotContain(UiStage.HostPlatformMark, state.Marks.Keys);
    }

    public static TheoryData<string, string> NoLocalHostingFaults => new()
    {
        { "local-enabled", "Local button enabled" },
        { "local-click", "the Local button took a click" },
        { "hint", $"hint '{Hint}' not shown (no text starts with 'Local hosting')" },
        { "home-status", $"Home with a stored Local does not show '{Status}'" },
        { "start-stop", "Home's start/stop button enabled with a stored Local" },
        { "status-stays", $"Home still shows '{Status}' in Remote mode" },
        { "launch-failure", $"StartInstance left LaunchFailure '', expected '{Status}'" },
        { "listener", "something answers on port 8765 after the refused start" },
    };

    [Theory]
    [MemberData(nameof(NoLocalHostingFaults))]
    public async Task HostPlatform_NoLocalHosting_EachFault_Fails_AndTheModeIsBack(string fault, string expected)
    {
        var rig = HostWindow(TestHost.MacOs);
        switch (fault)
        {
            case "local-enabled": rig.LocalEnabled = 1; break;
            case "local-click": rig.LocalTakesClick = true; break;
            case "hint": rig.HintOnEngine = false; break;
            case "home-status": rig.StatusOnHome = false; break;
            case "start-stop": rig.StartStopEnabled = 1; break;
            case "status-stays": rig.StatusStaysOnHome = true; break;
            case "launch-failure": rig.StartSetsFailure = false; break;
            case "listener": rig.Listening = true; break;
        }
        var state = OnlyPart("host-platform");

        var r = await RunPart("host-platform", state);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.Contains(expected, r.Detail.Split(" | ")[0].Split("; "));
        Assert.Equal(AlltalkInstanceType.Remote, _config.EchokrauTts.InstanceType);
        Assert.DoesNotContain(UiStage.HostPlatformMark, state.Marks.Keys);
    }

    [Fact]
    public async Task HostPlatform_LeftoverMark_RestoresTheOriginalFirst()
    {
        HostWindow(TestHost.MacOs);
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Local;
        var state = OnlyPart("host-platform");
        state.Marks[UiStage.HostPlatformMark] = nameof(AlltalkInstanceType.Remote);

        var r = await RunPart("host-platform", state);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(AlltalkInstanceType.Remote, _config.EchokrauTts.InstanceType);
        Assert.DoesNotContain(UiStage.HostPlatformMark, state.Marks.Keys);
    }

    [Fact]
    public async Task HostPlatform_ModeLocked_FailsWithoutReadingTheLocalButton()
    {
        var rig = HostWindow(TestHost.MacOs);
        rig.RemoteEnabled = 0;

        var r = await RunPart("host-platform");

        Assert.Equal("mode locked by a running batch | Host OSX, LocalHostingSupported False", r.Detail);
        Assert.Equal(0, rig.LocalClicks);
        _ek.Verify(e => e.StartInstance(), Times.Never);
    }

    [Fact]
    public void HostPlatform_ComesRightAfterDevOff()
    {
        var ids = Stage("x.dll").PartIds.ToList();

        Assert.Equal(["dev-off", "host-platform"], ids.Take(2));
    }
}
