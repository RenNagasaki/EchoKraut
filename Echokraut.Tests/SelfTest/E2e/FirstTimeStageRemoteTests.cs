using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Echotools.Logging.DataClasses;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Stage first-time on a host without local hosting (XIV on Mac): Local refused, Remote through the wizard's own input.</summary>
public class FirstTimeStageRemoteTests
{
    private const string Version = "v9.9.9.9";
    private const string RemoteUrl = "https://tts.example.net";
    private static readonly string E2eDir = Path.Combine(Path.GetTempPath(), "pluginConfigs", "Echokraut-e2e");

    private readonly Configuration _config = new();
    private readonly Mock<IEchokrauTtsInstanceService> _engine = new();
    private readonly Mock<IBackendService> _backend = new();
    private readonly Mock<INpcDataService> _npcData = new();
    private readonly Mock<IE2eInstallHost> _host = new();
    private readonly Mock<IFirstTimeWizardController> _spy = new();
    private readonly FirstTimeWizardController _wizard;
    private readonly FakeWindows _windows = new();
    private readonly List<string> _typed = [];
    private int _localEnabled;
    private bool _hintShown = true;

    public FirstTimeStageRemoteTests()
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        _wizard = new FirstTimeWizardController(_config, new Mock<IAlltalkInstanceService>().Object, _engine.Object, _backend.Object,
            new Mock<IBatchModeService>().Object, TestHost.MacOs);
        _wizard.Completed += () =>
        {
            _config.LastSeenChangelogVersion = Version;
            _wizard.ReportWindowOpen(false);
        };
        _wizard.ReportWindowOpen(true);
        _backend.Setup(b => b.CheckReady(It.IsAny<EKEventId>())).ReturnsAsync("Ready");
        _backend.Setup(b => b.RefreshBackend()).Raises(b => b.VoicesMapped += null);
        _npcData.Setup(n => n.GetEchokrautVoices()).Returns([new EchokrautVoice { IsEnabled = true }]);
        _host.Setup(h => h.BackedUpShareLines(It.IsAny<string>())).Returns(false);

        var window = _windows[OwnedWindowIds.FirstTime];
        window.Open = true;
        window.Extra.Add(() => new OwnedWindowControl(NativeFirstTimeWindow.ModeLocalControl, OwnedWindowControlKind.Button, [],
            "Local TTS", 0, 1, _localEnabled));
        window.Commands["type"] = arg =>
        {
            var (name, text) = (arg[..arg.IndexOf('=')], arg[(arg.IndexOf('=') + 1)..]);
            if (name != NativeFirstTimeWindow.RemoteUrlControl) return false;
            _typed.Add(text);
            _config.EchokrauTts.BaseUrl = text;
            return true;
        };
        window.Steps["test-connection"] = () =>
        {
            var result = _wizard.TestConnectionAsync().GetAwaiter().GetResult();
            window.Texts.Add(result.Message);
        };
        window.Texts.Add("Welcome to Echokraut!");
        window.OnOpen = null;
        _windows.Service.ProbeRequested += _ =>
        {
            window.Texts.RemoveAll(t => t == Loc.S(HostPlatformRules.LocalUnsupportedHint));
            if (_hintShown) window.Texts.Add(Loc.S(HostPlatformRules.LocalUnsupportedHint));
        };
    }

    private FirstTimeStage Stage(IFirstTimeWizardController? wizard = null, IHostPlatformService? platform = null) =>
        new(wizard ?? _wizard, _config, _engine.Object, _backend.Object, _npcData.Object, new Mock<ICommandService>().Object, null,
            _host.Object, a => { a(); return Task.CompletedTask; }, Version,
            new E2eUiDriver(_windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1),
                TimeSpan.FromMilliseconds(200)),
            platform ?? TestHost.MacOs, E2eDir,
            pollInterval: TimeSpan.FromMilliseconds(1), stepPause: TimeSpan.Zero, installWait: TimeSpan.FromSeconds(5),
            windowWait: TimeSpan.FromMilliseconds(30), voicesWait: TimeSpan.FromMilliseconds(50));

    private static E2eContext Ctx(string? remoteUrl = RemoteUrl)
    {
        var state = E2eStateStoreTests.State("mac-1");
        state.Request = state.Request with { InstallRoot = "", RemoteUrl = remoteUrl };
        state.BackupDir = Path.Combine(E2eDir, "backup-1");
        return new E2eContext(state, () => { }, _ => { });
    }

    [Fact]
    public async Task HappyPath_TypesTheUrl_TakesRemote_SavesInTheE2eFolder_InstallsNothing()
    {
        var rootBefore = _config.TtsInstallRoot;
        var r = await Stage().RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestResult.Pass("Wizard done on OSX: Local dimmed with the hint and refused, EchokrauTTS Remote, " +
                                         "1 voice(s), saves in the E2E folder, nothing installed."), r);
        Assert.Equal([RemoteUrl], _typed);
        Assert.Equal(AlltalkInstanceType.Remote, _config.EchokrauTts.InstanceType);
        Assert.Equal(TTSBackends.EchokrauTTS, _config.BackendSelection);
        Assert.Equal(Path.Combine(E2eDir, "saves-mac-1"), _config.LocalSaveLocation);
        Assert.False(_config.FirstTime);
        Assert.Equal(rootBefore, _config.TtsInstallRoot);
        _host.Verify(h => h.PrepareRoot(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        _engine.Verify(e => e.Install(), Times.Never);
        _engine.Verify(e => e.InstallTestWrapper(), Times.Never);
    }

    [Fact]
    public async Task HappyPath_NeverSetsARootOrStartsAnInstall()
    {
        _spy.SetupGet(w => w.IsWindowOpen).Returns(() => _wizard.IsWindowOpen);
        _spy.SetupGet(w => w.Step).Returns(() => _wizard.Step);
        _spy.SetupGet(w => w.CanAdvance).Returns(() => _wizard.CanAdvance);
        _spy.SetupGet(w => w.RemoteTestRunning).Returns(() => _wizard.RemoteTestRunning);
        _spy.SetupGet(w => w.RemoteTestSucceeded).Returns(() => _wizard.RemoteTestSucceeded);
        _spy.Setup(w => w.ChooseEngine(It.IsAny<TTSBackends>())).Callback<TTSBackends>(_wizard.ChooseEngine);
        _spy.Setup(w => w.ChooseMode(It.IsAny<AlltalkInstanceType>())).Callback<AlltalkInstanceType>(_wizard.ChooseMode);
        _spy.Setup(w => w.SetLocalSaveLocation(It.IsAny<string>())).Callback<string>(_wizard.SetLocalSaveLocation);
        _spy.Setup(w => w.SetShareLines(It.IsAny<bool>())).Callback<bool>(_wizard.SetShareLines);
        _spy.Setup(w => w.Next()).Returns(() => _wizard.Next());
        _spy.Setup(w => w.Finish()).Returns(() => _wizard.Finish());

        var r = await Stage(_spy.Object).RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        _spy.Verify(w => w.SetInstallRoot(It.IsAny<string>()), Times.Never);
        _spy.Verify(w => w.StartInstall(It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task NoRemoteUrl_FailsBeforeTheWizardIsTouched()
    {
        var r = await Stage(_spy.Object).RunAsync(Ctx(remoteUrl: null), CancellationToken.None);

        Assert.Equal(SelfTestResult.Fail("remoteUrl is required on OSX (local hosting not supported)."), r);
        Assert.Empty(_spy.Invocations);
        Assert.Empty(_typed);
    }

    [Fact]
    public async Task LocalButtonEnabled_Fails()
    {
        _localEnabled = 1;

        var r = await Stage().RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestResult.Fail("Local button enabled on OSX."), r);
        Assert.Empty(_typed);
    }

    [Fact]
    public async Task HintMissing_Fails()
    {
        _hintShown = false;

        var r = await Stage().RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestResult.Fail($"hint '{Loc.S(HostPlatformRules.LocalUnsupportedHint)}' not shown (no text starts with 'Local hosting')."), r);
    }

    [Fact]
    public async Task ChooseModeLocalNotRefused_Fails()
    {
        // A wizard that takes Local although the host cannot run it (the gate is missing).
        var open = new FirstTimeWizardController(_config, new Mock<IAlltalkInstanceService>().Object, _engine.Object, _backend.Object,
            new Mock<IBatchModeService>().Object, TestHost.Windows);
        open.ReportWindowOpen(true);

        var r = await Stage(open).RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestResult.Fail("ChooseMode(Local) was not refused (mode Local, step 1)."), r);
    }

    [Fact]
    public async Task ConnectionTestFails_FailsWithTheErrorAndScrubsTheUrl()
    {
        _backend.Setup(b => b.CheckReady(It.IsAny<EKEventId>())).ReturnsAsync($"down at {RemoteUrl}");

        var r = await Stage().RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.StartsWith("test connection: ", r.Detail);
        Assert.DoesNotContain("tts.example.net", r.Detail);
    }

    [Fact]
    public async Task ConnectionTestShowsNoResult_FailsAfterTheWait()
    {
        _windows[OwnedWindowIds.FirstTime].Steps["test-connection"] = () => { };

        var r = await Stage().RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestResult.Fail("no test result within 0 s"), r);
        Assert.True(_config.FirstTime);
    }

    [Fact]
    public async Task ConnectionTestShowsSuccess_ButTheWizardKeepsNextLocked_Fails()
    {
        _windows[OwnedWindowIds.FirstTime].Steps["test-connection"] = () =>
            _windows[OwnedWindowIds.FirstTime].Texts.Add(Loc.S("Connection successful"));

        var r = await Stage().RunAsync(Ctx(), CancellationToken.None);

        Assert.Equal(SelfTestResult.Fail("test succeeded but Next stays locked"), r);
        Assert.True(_config.FirstTime);
    }

    [Fact]
    public void VerifyRemote_SaveLocationOutsideTheE2eFolder_IsAProblem()
    {
        var stage = Stage();
        _config.FirstTime = false;
        _config.LastSeenChangelogVersion = Version;
        _config.BackendSelection = TTSBackends.EchokrauTTS;
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;
        _wizard.ReportWindowOpen(false);
        _config.LocalSaveLocation = Path.Combine(Path.GetTempPath(), "elsewhere");

        Assert.Equal([$"LocalSaveLocation {_config.LocalSaveLocation} not in the E2E folder"], stage.VerifyRemote());
    }
}
