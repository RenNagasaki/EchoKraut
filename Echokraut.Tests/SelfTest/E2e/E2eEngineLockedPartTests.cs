using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Real storage service and view rules on a fake wrapper, whose uninstall and start follow the fake locks.</summary>
public sealed class E2eEngineLockedPartTests : IDisposable
{
    private const string Victim = "pocket";
    private const string Active = "xtts";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ek-locked-" + Guid.NewGuid().ToString("N"));
    private readonly Configuration _config = new();
    private readonly Mock<IEchokrauTtsInstanceService> _engine = new();
    private readonly E2eState _state = E2eStateStoreTests.State();
    private readonly CancellationTokenSource _unloading = new();
    private readonly FakeEngineLocks _locks = new();
    private readonly UninstallWrapper _wrapper;
    private readonly FakeWindows _windows;
    private readonly E2eEngineLockedPart _part;
    private string? _backendAfterRestart;
    private int _restarts;
    private Task _windowRefreshHold = Task.CompletedTask;

    public E2eEngineLockedPartTests()
    {
        Directory.CreateDirectory(Path.Combine(Models, Victim));
        _config.TtsInstallRoot = _root;
        _config.EchokrauTts.InstanceType = Echokraut.Enums.AlltalkInstanceType.Local;
        _config.EchokrauTts.TtsEngine = Active;
        _state.ConfigIsE2e = true;
        _state.Request = _state.Request with { InstallRoot = _root };
        _state.Marks[E2eEngineUninstallPart.RemovedMark] = Victim;
        _state.Marks[EngineStage.ActiveEngineMark] = Active;

        _wrapper = new UninstallWrapper(() => Active) { Locks = _locks };
        _wrapper.Row(Victim, 700, 100);
        _wrapper.Row(Active, 2_000, 0);
        _engine.SetupGet(e => e.InstanceRunning).Returns(true);
        _engine.SetupGet(e => e.LaunchFailure).Returns("");
        _engine.SetupGet(e => e.LocalApiBaseUrl).Returns("http://127.0.0.1:7851/");
        _engine.Setup(e => e.RestartInstanceAsync()).Returns(() =>
        {
            _restarts++;
            _wrapper.PurgeTrash();
            _engine.Raise(e => e.OnInstanceReady += null);
            return Task.FromResult(true);
        });
        var storage = new EchokrauTtsEngineStorageService(_config, _engine.Object, new Mock<ILogService>().Object, new HttpClient(_wrapper));
        _windows = EngineStorageWindows.Create(storage, _wrapper, () => _engine.Object.RestartInstanceAsync(),
            () => _windowRefreshHold);
        var poll = TimeSpan.FromMilliseconds(1);
        var ui = new E2eUiDriver(_windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, poll, TimeSpan.FromMilliseconds(300));
        _part = new E2eEngineLockedPart(storage, _engine.Object, TestHost.Windows, _config,
            new E2eEngineStorageUi(storage, _config, ui, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), poll),
            _ => Task.FromResult<EchokrauTtsHealthResponse?>(new EchokrauTtsHealthResponse
            {
                backend = _restarts > 0 ? _backendAfterRestart ?? Active : Active,
            }), () => _locks, TimeSpan.FromMinutes(1), poll);
    }

    private string Models => Path.Combine(TtsPaths.EchokrauTtsRoot(_root), "models");
    private FakeWindows.Window Storage => _windows[OwnedWindowIds.EngineStorage];

    public void Dispose()
    {
        _unloading.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Task<SelfTestResult> RunAsync(CancellationToken ct = default) =>
        _part.RunAsync(new E2eContext(_state, () => { }, _ => { }, unloading: _unloading.Token), ct);

    private async Task AssertFailsAsync(string detail)
    {
        var r = await RunAsync();

        Assert.StartsWith(detail, r.Detail);
        Assert.Equal(SelfTestOutcome.Fail, r.Outcome);
        Assert.False(_locks.FilesHeld);
        Assert.False(_locks.DllLoaded);
        Assert.False(Storage.Open);
    }

    private static OwnedWindowControl Restart => new("restart", OwnedWindowControlKind.Button, [], null, 0, 1, 1);

    [Fact]
    public async Task BothLocks_Pass_WithTheMeasuredBytes()
    {
        var r = await RunAsync();

        Assert.Equal("pocket: 7 files held -> rename_failed, close hint, no restart; DLL loaded -> 700 bytes in the trash, "
                     + "700 after a restart, 0 after the release.", r.Detail);
        Assert.Equal(SelfTestOutcome.Pass, r.Outcome);
        Assert.Equal(Models, _locks.HeldFolder);
        Assert.Equal(Path.Combine(Models, Victim), _locks.DllFolder);
        Assert.Equal(new[] { Victim, Victim }, _wrapper.Posts);
        Assert.Equal(2, _restarts);
        Assert.Equal(Active, _state.Marks[EngineStage.ActiveEngineMark]);
        Assert.True(_locks.Disposed);
    }

    [Fact]
    public async Task WindowRefreshStartsLate_ThePartWaitsForItBeforeItsOwn_AndPasses()
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _windowRefreshHold = hold.Task;

        var run = Task.Run(() => RunAsync());
        var askedEarly = SpinWait.SpinUntil(() => _wrapper.Asked, TimeSpan.FromMilliseconds(200));
        hold.SetResult();

        Assert.False(askedEarly);
        Assert.Equal(SelfTestOutcome.Pass, (await run).Outcome);
    }

    [Fact]
    public async Task RestartOfferedWithFilesHeld_Fails()
    {
        var controls = Storage.Controls!;
        Storage.Controls = () => [.. controls(), Restart];

        await AssertFailsAsync("files held: restart offered");
    }

    [Fact]
    public async Task CloseHintMissing_Fails()
    {
        var items = Storage.Items!;
        Storage.Items = () => items().Where(t => !t.Text.StartsWith("A file is in use", StringComparison.Ordinal)).ToList();

        await AssertFailsAsync("files held: the window does not show 'A file is in use.");
    }

    [Fact]
    public async Task CloseHintOutsideTheVisibleArea_Fails()
    {
        var items = Storage.Items!;
        Storage.Items = () => items().Select(t => t with { InClip = false }).ToList();

        await AssertFailsAsync("files held: 'A file is in use. Close the program that uses it, then remove pocket again.' is cut off");
    }

    [Fact]
    public async Task RestartNotOfferedWithBytesInTheTrash_Fails()
    {
        var controls = Storage.Controls!;
        Storage.Controls = () => controls().Where(c => c.Name != "restart").ToList();

        await AssertFailsAsync("DLL loaded: restart not offered");
        Assert.Equal(0, _restarts);
    }

    [Fact]
    public async Task TrashEmptiedAlthoughTheDllIsLoaded_Fails_AndTheActiveEngineMustBeSwitchedOnAgain()
    {
        _wrapper.PurgesLoadedDll = true;

        await AssertFailsAsync("restart with the DLL loaded: 700 bytes in the trash before, 0 after it");
        Assert.False(_state.Marks.ContainsKey(EngineStage.ActiveEngineMark));
    }

    [Fact]
    public async Task TrashLeftAfterTheRelease_Fails()
    {
        _wrapper.NeverPurges = true;

        await AssertFailsAsync("restart after the release: 700 bytes still in the trash");
    }

    [Fact]
    public async Task BackendChanged_Fails()
    {
        _backendAfterRestart = "f5";

        await AssertFailsAsync("restart after the release: /health backend xtts -> f5");
    }

    [Theory]
    [InlineData("../elsewhere")]
    [InlineData(".")]
    [InlineData("missing")]
    public async Task LeftPathIsNoFolderBelowTheModels_Fails_WithoutADll(string path)
    {
        Directory.CreateDirectory(Path.Combine(Models, "..", "elsewhere"));
        _wrapper.LeftPath = path;

        await AssertFailsAsync($"'{path}' is no folder below the models folder");
        Assert.Null(_locks.DllFolder);
    }

    [Theory]
    [InlineData(1)] // files held
    [InlineData(2)] // DLL loaded
    public async Task Unload_ReleasesTheLocksAtOnce_WithoutWaitingForThePart(int request)
    {
        (bool Before, bool After)? inUse = null;
        _wrapper.OnPost = _ =>
        {
            if (_wrapper.Posts.Count != request) return;
            var before = _locks.FilesHeld || _locks.DllLoaded;
            _unloading.Cancel();
            inUse = (before, _locks.FilesHeld || _locks.DllLoaded);
        };

        await RunAsync();

        Assert.Equal((true, false), inUse);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Timeout_ReleasesTheLocks_AndClosesTheWindow(int request)
    {
        using var timeout = new CancellationTokenSource();
        _wrapper.OnPost = _ =>
        {
            if (_wrapper.Posts.Count == request) timeout.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(timeout.Token));

        Assert.Equal(request, _wrapper.Posts.Count);
        Assert.False(_locks.FilesHeld);
        Assert.False(_locks.DllLoaded);
        Assert.False(Storage.Open);
    }

    [Fact]
    public async Task NoEngineListAfterTheRestart_Fails_InsteadOfSkipping()
    {
        _engine.Object.OnInstanceReady += () => _wrapper.Managed = false;

        await AssertFailsAsync("engine list after the restart: The wrapper does not manage its install");
    }

    [Fact]
    public async Task StartedInAnEarlierLoad_IsSkipped_WithoutARequest()
    {
        _state.Marks[E2eEngineLockedPart.StartedMark] = Victim;

        var r = await RunAsync();

        Assert.Equal(SelfTestOutcome.Skipped, r.Outcome);
        Assert.Empty(_wrapper.Posts);
        Assert.Null(_locks.HeldFolder);
    }

    [Fact]
    public async Task StartedMark_IsSavedBeforeTheFirstRequest()
    {
        string? mark = null;
        _wrapper.OnPost = _ => mark ??= _state.Marks.GetValueOrDefault(E2eEngineLockedPart.StartedMark, "(none)");

        await RunAsync();

        Assert.Equal(Victim, mark);
    }
}
