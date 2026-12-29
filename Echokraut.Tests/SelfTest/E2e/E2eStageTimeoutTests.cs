using System;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echokraut.Services.Queue;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Scenarios;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Stage timeouts that cover a self-reload follow the request's <c>reloadWaitSeconds</c>.</summary>
public class E2eStageTimeoutTests
{
    private static readonly E2eRequest Wait60 = E2eStateStoreTests.State().Request;
    private static readonly E2eRequest Wait300 = Wait60 with { ReloadWaitSeconds = 300 };
    private static readonly TimeSpan Extra = TimeSpan.FromSeconds(240);

    private readonly Configuration _config = new();

    private E2eSelfReload Reload() => new(new Mock<IEchokrauTtsInstanceService>().Object, new Mock<IAlltalkInstanceService>().Object,
        _config, "x.dll", portWait: TimeSpan.FromSeconds(20), windowWait: TimeSpan.FromSeconds(10));

    private static E2eSelfTestSpeaker Speaker() => new(new Mock<IVoiceMessageProcessor>().Object, new Mock<IFramework>().Object,
        new Mock<IClientState>().Object, new Mock<IDatabaseService>().Object, new Mock<INpcDataService>().Object, new Mock<ILogService>().Object);

    [Fact]
    public void Backup_With60_IsTheOld150Seconds_With300_240More()
    {
        var stage = new BackupStage(Reload());

        Assert.Equal(TimeSpan.FromSeconds(150), stage.TimeoutFor(Wait60));
        Assert.Equal(stage.Timeout, stage.TimeoutFor(Wait60));
        Assert.Equal(TimeSpan.FromSeconds(390), stage.TimeoutFor(Wait300));
    }

    [Fact]
    public void Restore_With60_IsTheOld150Seconds_With300_240More()
    {
        var stage = new RestoreStage(Reload(), "cfg");

        Assert.Equal(TimeSpan.FromSeconds(150), stage.TimeoutFor(Wait60));
        Assert.Equal(TimeSpan.FromSeconds(390), stage.TimeoutFor(Wait300));
    }

    [Fact]
    public void Narrator_AndTheScenariosStage_AddTheRequestWait()
    {
        var narrator = new NarratorScenario(_config, new Mock<INpcDataService>().Object, new Mock<IDatabaseService>().Object,
            new Mock<IAudioPlaybackService>().Object, Speaker(), Reload(), null);
        var stage = new ScenariosStage([narrator], _config);

        // 10 min engine wait + 2 min + the reload's 150 s, as before the change.
        Assert.Equal(TimeSpan.FromMinutes(12) + TimeSpan.FromSeconds(150), narrator.TimeoutFor(Wait60));
        Assert.Equal(narrator.TimeoutFor(Wait60) + Extra, narrator.TimeoutFor(Wait300));
        Assert.Equal(stage.Timeout, stage.TimeoutFor(Wait60));
        Assert.Equal(TimeSpan.FromSeconds(30) + narrator.TimeoutFor(Wait300), stage.TimeoutFor(Wait300));
    }

    [Fact]
    public void GameVoice_AddsTheRequestWait()
    {
        var gameVoice = new Mock<IGameVoiceReferenceService>().Object;
        var lines = new E2eGameVoiceGeneration(gameVoice, new Mock<IDatabaseService>().Object, new Mock<INpcDataService>().Object,
            new Mock<IVoiceMessageQueue>().Object, new Mock<IAudioPlaybackService>().Object, Speaker());
        var stage = new GameVoiceStage(_config, gameVoice, new Mock<IGameVoiceCharacterService>().Object,
            new Mock<IGameVoiceCharacterLookup>().Object, new Mock<IStoryProgressService>().Object, lines,
            _ => Task.FromResult<EchokrauTtsHealthResponse?>(null), () => null, null, reload: Reload());
        var without = new GameVoiceStage(_config, gameVoice, new Mock<IGameVoiceCharacterService>().Object,
            new Mock<IGameVoiceCharacterLookup>().Object, new Mock<IStoryProgressService>().Object, lines,
            _ => Task.FromResult<EchokrauTtsHealthResponse?>(null), () => null, null);

        Assert.Equal(without.TimeoutFor(Wait60) + TimeSpan.FromSeconds(150), stage.TimeoutFor(Wait60));
        Assert.Equal(stage.Timeout, stage.TimeoutFor(Wait60));
        Assert.Equal(stage.TimeoutFor(Wait60) + Extra, stage.TimeoutFor(Wait300));
    }

    [Fact]
    public void TalkClick_CoversTheClip_TheLongestWait_EveryClickWithItsRetries_AndTheClosingWait()
    {
        using var rig = new TalkClickRig();

        // Per click: target 10 s, 5 tries of 4 s with 4 pauses of 2 s, effect 10 s, epoch 10 s.
        Assert.Equal(TimeSpan.FromSeconds(58), TalkClickStage.ClickBudget);
        // Setup 2 + clip 3 + dialogue 30 + text 0.5 + 23 clicks + way back 2 + closing 5 min.
        Assert.Equal(TimeSpan.FromMinutes(42.5) + 23 * TimeSpan.FromSeconds(58), rig.Stage().Timeout);
    }

    [Fact]
    public void Engine_CoversTheStorageParts_TheReinstallAndItsSwitchBack()
    {
        var engine = new Mock<IEchokrauTtsInstanceService>().Object;
        var ui = new E2eUiDriver(new Mock<IOwnedWindowsService>().Object, _ => Task.CompletedTask, wait: TimeSpan.FromSeconds(10));
        var part = new E2eEngineUninstallPart(new Mock<IEchokrauTtsEngineStorageService>().Object, _config, ui,
            _ => Task.FromResult<EchokrauTtsHealthResponse?>(null), loadWait: TimeSpan.FromMinutes(2), uninstallWait: TimeSpan.FromMinutes(10));
        var locked = new E2eEngineLockedPart(new Mock<IEchokrauTtsEngineStorageService>().Object, engine, TestHost.Windows, _config,
            new E2eEngineStorageUi(new Mock<IEchokrauTtsEngineStorageService>().Object, _config, ui, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)),
            _ => Task.FromResult<EchokrauTtsHealthResponse?>(null), readyWait: TimeSpan.FromMinutes(10));
        EngineStage Stage(E2eEngineUninstallPart? uninstall, E2eEngineLockedPart? lockedPart = null) => new(engine, _config,
            new E2eEngineWait(engine, new Mock<IBackendService>().Object, new Mock<INpcDataService>().Object), null, null, () => null,
            readyWait: TimeSpan.FromMinutes(30), voicesWait: TimeSpan.FromMinutes(2), uninstall: uninstall, locked: lockedPart);

        // Window 2 + 1 + 1 min; uninstall 4 + 10 + 1 min + 40 s; reinstall 33 + 4 min; switch back 33 min.
        Assert.Equal(TimeSpan.FromMinutes(4), part.WindowTimeout);
        Assert.Equal(TimeSpan.FromMinutes(4 + 15 + 37 + 33) + TimeSpan.FromSeconds(40), Stage(part).Timeout - Stage(null).Timeout);

        // Lists 6 + uninstalls 20 + restarts 20 + windows 2 + 1 min and twice /health; switch back 33 min.
        Assert.Equal(TimeSpan.FromMinutes(49 + 33) + EchokrauTtsEngineStorageService.HealthTimeout * 2,
            Stage(part, locked).Timeout - Stage(part).Timeout);
    }
}
