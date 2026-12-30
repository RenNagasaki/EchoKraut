using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.Backend;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Services;
using Echokraut.Services.Queue;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// The voice list load of <see cref="BackendService"/>: only the list of the current connection reaches the
/// database, also when it comes late or at a later try. Real in-memory database, the server is the fake.
/// </summary>
public sealed class BackendServiceVoiceListTests : IDisposable
{
    private const string UrlA = "http://a.example.org";
    private const string UrlB = "http://b.example.org";
    private const string OldVoice = "Male_Hyur_Old.wav";
    private const string VoiceA1 = "Male_Hyur_ServerA1.wav";
    private const string VoiceA2 = "Male_Hyur_ServerA2.wav";
    private const string VoiceB1 = "Male_Hyur_ServerB1.wav";
    private const string VoiceB2 = "Male_Hyur_ServerB2.wav";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);
    private static readonly EKEventId Event = new(0, TextSource.None);

    private readonly SqliteConnection _connection;
    private readonly DatabaseService _db;
    private readonly HookedDb _dbHook;
    private readonly IDatabaseService _serviceDb;
    private readonly RecordingTime _time = new();
    private readonly Mock<ILogService> _log = new();
    private readonly Mock<IAlltalkInstanceService> _alltalk = new();
    private readonly Mock<IEchokrauTtsInstanceService> _ek = new();
    private readonly Configuration _config = new() { BackendSelection = TTSBackends.EchokrauTTS };
    private readonly FakeServer _a;
    private readonly FakeServer _b;
    private BackendService? _svc;
    private int _mapped;

    public BackendServiceVoiceListTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _db = new DatabaseService(_log.Object, new EchokrautDbContext(
            new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options));
        _db.UpsertVoice(new VoiceEntity { BackendVoice = OldVoice, VoiceName = "Male_Hyur_Old", IsEnabled = true });
        _serviceDb = HookedDb.Wrap(_db, out _dbHook);
        _a = new FakeServer(_time);
        _b = new FakeServer(_time);
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.None;
        _config.Alltalk.InstanceType = AlltalkInstanceType.None;
    }

    public void Dispose()
    {
        _svc?.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    private async Task<BackendService> Create(IHostPlatformService? host = null, Func<ITTSBackend>? createBackend = null)
    {
        var json = new Mock<IJsonDataService>();
        json.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());
        _svc = new BackendService(
            new Mock<IVoiceMessageQueue>().Object, _log.Object, _config, _alltalk.Object, _ek.Object,
            new NpcDataService(_log.Object, _serviceDb, json.Object),
            new Mock<IAudioFileService>().Object, _serviceDb,
            new Mock<IAudioPlaybackService>().Object, new Mock<IGameVoiceReferenceService>().Object,
            host ?? TestHost.Windows, _time,
            createBackend ?? (() => _config.EchokrauTts.BaseUrl == UrlB ? _b : _a));
        _svc.VoicesMapped += () => Interlocked.Increment(ref _mapped);
        await _svc.VoiceLoadTask.WaitAsync(Deadline);
        return _svc;
    }

    private void UseRemote(string url)
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Remote;
        _config.EchokrauTts.BaseUrl = url;
    }

    private string[] Stored() => _db.GetVoices().Select(v => v.BackendVoice).Order().ToArray();

    private static List<string> List(params string[] voices) => voices.ToList();

    private int Logged(string level, string? method = null) => _log.Invocations.Count(i =>
        i.Method.Name == level && (method == null || (string)i.Arguments[0] == method));

    // ── Never the list of another server ──────────────────────────────────────

    [Fact]
    public async Task ListAfterFifteenSeconds_IsApplied()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var load = Task.Run(svc.RefreshBackend);
        var request = await _a.NextRequest();

        _time.Advance(TimeSpan.FromSeconds(15));
        request.Answer(List(VoiceA1, VoiceA2));
        await load.WaitAsync(Deadline);

        Assert.Equal(new[] { VoiceA1, VoiceA2 }, Stored());
        Assert.Equal(1, _mapped);
    }

    [Fact]
    public async Task LateListOfTheFormerServer_ChangesNothing()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var loadA = Task.Run(svc.RefreshBackend);
        var requestA = await _a.NextRequest();
        UseRemote(UrlB);
        var loadB = Task.Run(svc.RefreshBackend);
        (await _b.NextRequest()).Answer(List(VoiceB1, VoiceB2));
        await loadB.WaitAsync(Deadline);
        var idsOfB = _db.GetVoices().Select(v => (v.Id, v.BackendVoice)).ToList();

        requestA.Answer(List(VoiceA1));
        await loadA.WaitAsync(Deadline);

        Assert.Equal(new[] { VoiceB1, VoiceB2 }, Stored());
        Assert.Equal(idsOfB, _db.GetVoices().Select(v => (v.Id, v.BackendVoice)).ToList());
        Assert.Equal(1, _mapped);
    }

    [Fact]
    public async Task LateListOfAnOlderRefreshOfTheSameServer_ChangesNothing()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var older = Task.Run(svc.RefreshBackend);
        var olderRequest = await _a.NextRequest();
        var newer = Task.Run(svc.RefreshBackend);
        (await _a.NextRequest()).Answer(List(VoiceA1, VoiceA2));
        await newer.WaitAsync(Deadline);

        olderRequest.Answer(List(VoiceA1));
        await older.WaitAsync(Deadline);

        Assert.Equal(new[] { VoiceA1, VoiceA2 }, Stored());
        Assert.Equal(1, _mapped);
    }

    public enum Changed { BaseUrl, InstanceType, Engine }

    private void Change(Changed what)
    {
        switch (what)
        {
            case Changed.BaseUrl: _config.EchokrauTts.BaseUrl = UrlB; break;
            case Changed.InstanceType: _config.EchokrauTts.InstanceType = AlltalkInstanceType.Local; break;
            case Changed.Engine:
                _config.Alltalk.InstanceType = AlltalkInstanceType.Remote;
                _config.Alltalk.BaseUrl = _config.EchokrauTts.BaseUrl;
                _config.BackendSelection = TTSBackends.Alltalk;
                break;
        }
    }

    [Theory]
    [InlineData(Changed.BaseUrl)]
    [InlineData(Changed.InstanceType)]
    [InlineData(Changed.Engine)]
    public async Task ConnectionWrittenToTheConfigWhileTheRequestIsOpen_ListIsDropped(Changed what)
    {
        var svc = await Create();
        UseRemote(UrlA);
        var load = Task.Run(svc.RefreshBackend);
        var request = await _a.NextRequest();

        Change(what);
        request.Answer(List(VoiceA1));
        await load.WaitAsync(Deadline);

        Assert.Equal(new[] { OldVoice }, Stored());
        Assert.Equal(0, _mapped);
    }

    [Fact]
    public async Task ConnectionChangedDuringTheApply_RaisesNoVoicesMapped()
    {
        var svc = await Create();
        UseRemote(UrlA);
        _dbHook.BeforeWrite = _ => _config.EchokrauTts.BaseUrl = UrlB;
        var load = Task.Run(svc.RefreshBackend);
        (await _a.NextRequest()).Answer(List(VoiceA1));
        await load.WaitAsync(Deadline);

        Assert.Equal(0, _mapped);
    }

    [Fact]
    public async Task VoicesMapped_IsRaisedOutsideTheApplyLock()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var secondLoadDone = false;
        var first = true;
        svc.VoicesMapped += () =>
        {
            if (!first) return;
            first = false;
            var second = Task.Run(svc.RefreshBackend);
            _a.NextRequest().GetAwaiter().GetResult().Answer(List(VoiceA2));
            secondLoadDone = second.Wait(Deadline);
        };

        var load = Task.Run(svc.RefreshBackend);
        (await _a.NextRequest()).Answer(List(VoiceA1));
        await load.WaitAsync(Deadline * 2);

        Assert.True(secondLoadDone);
        Assert.Equal(new[] { VoiceA2 }, Stored());
    }

    [Fact]
    public async Task TwoListsAtOnce_TheSecondWritesOnlyAfterTheFirstLeftTheApply()
    {
        var svc = await Create();
        UseRemote(UrlA);
        using var hold = _dbHook.HoldFirstWrite();
        var first = Task.Run(svc.RefreshBackend);
        (await _a.NextRequest()).Answer(List(VoiceA1, VoiceA2));
        await hold.Reached.WaitAsync(Deadline);

        UseRemote(UrlB);
        var second = new Thread(svc.RefreshBackend) { IsBackground = true };
        second.Start();
        (await _b.NextRequest()).Answer(List(VoiceB1, VoiceB2));
        await _b.LastAnswerTaken.WaitAsync(Deadline);
        // Blocked on the apply lock, or (without the lock) finished with its writes.
        Assert.True(SpinWait.SpinUntil(() => (second.ThreadState & (ThreadState.WaitSleepJoin | ThreadState.Stopped)) != 0, Deadline));
        Assert.Equal(new[] { VoiceA1 }, _dbHook.Writes);

        hold.Release();
        await first.WaitAsync(Deadline);
        Assert.True(second.Join(Deadline));

        // A2 is missing: the superseded apply stops at its next voice.
        Assert.Equal(new[] { VoiceA1, VoiceB1, VoiceB2 }, _dbHook.Writes.Take(3));
        Assert.DoesNotContain(VoiceA2, _dbHook.Writes);
        Assert.Equal(new[] { VoiceB1, VoiceB2 }, Stored());
        Assert.Equal(1, _mapped);
    }

    [Fact]
    public async Task NewerRefresh_EndsTheWaitOfTheOlderCaller()
    {
        var svc = await Create();
        UseRemote(UrlA);
        _a.HonoursCancel = true;
        var older = Task.Run(svc.RefreshBackend);
        await _a.NextRequest();
        UseRemote(UrlB);
        var newer = Task.Run(svc.RefreshBackend);
        var request = await _b.NextRequest();

        await older.WaitAsync(Deadline);

        Assert.False(newer.IsCompleted);
        Assert.Equal(0, Logged(nameof(ILogService.Warning)));
        request.Answer(List(VoiceB1));
        await newer.WaitAsync(Deadline);
    }

    [Fact]
    public async Task LineWhileTheListRequestIsOpen_GoesToTheNewConnection()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var loadA = Task.Run(svc.RefreshBackend);
        (await _a.NextRequest()).Answer(List(VoiceA1));
        await loadA.WaitAsync(Deadline);
        UseRemote(UrlB);
        var loadB = Task.Run(svc.RefreshBackend);
        var request = await _b.NextRequest();

        var spoken = await svc.GenerateVoice(new VoiceMessage
        {
            Text = "Hello.",
            Speaker = new NpcMapData(ObjectKind.EventNpc) { Name = "Thancred", voice = VoiceB1 },
            Language = ClientLanguage.English,
            EventId = Event,
        });

        Assert.True(spoken);
        Assert.Equal(new[] { "Hello." }, _b.Lines);
        Assert.Empty(_a.Lines);
        request.Answer(List(VoiceB1));
        await loadB.WaitAsync(Deadline);
    }

    // ── Mode switch ───────────────────────────────────────────────────────────

    [Fact]
    public async Task LocalToRemote_LoadsTheRemoteList_AndReturnsWhileTheRequestIsOpen()
    {
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Local;
        var svc = await Create();

        await svc.SwitchInstanceTypeAsync(AlltalkInstanceType.Remote, UrlB, Event).WaitAsync(Deadline);
        var request = await _b.NextRequest();
        Assert.Equal(new[] { OldVoice }, Stored());

        request.Answer(List(VoiceB1, VoiceB2));
        await svc.VoiceLoadTask.WaitAsync(Deadline);

        Assert.Equal(new[] { VoiceB1, VoiceB2 }, Stored());
        Assert.Equal(1, _mapped);
        Assert.Equal(1, _b.Asked);
    }

    [Fact]
    public async Task ToAudioFilesOnly_EndsTheOpenLoad_AndStartsNone()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var load = Task.Run(svc.RefreshBackend);
        var request = await _a.NextRequest();

        await svc.SwitchInstanceTypeAsync(AlltalkInstanceType.None, null, Event).WaitAsync(Deadline);
        Assert.True(request.Cancelled);
        request.Answer(List(VoiceA1));
        await load.WaitAsync(Deadline);
        await svc.VoiceLoadTask.WaitAsync(Deadline);

        Assert.Equal(new[] { OldVoice }, Stored());
        Assert.Equal(1, _a.Asked);
    }

    [Fact]
    public async Task LocalSwitchWhileAnApplyRuns_DoesNotWaitForIt()
    {
        var svc = await Create();
        UseRemote(UrlA);
        using var hold = _dbHook.HoldFirstWrite();
        var load = Task.Run(svc.RefreshBackend);
        (await _a.NextRequest()).Answer(List(VoiceA1, VoiceA2));
        await hold.Reached.WaitAsync(Deadline);

        await Task.Run(() => svc.SwitchInstanceTypeAsync(AlltalkInstanceType.Local, null, Event)).WaitAsync(Deadline);

        Assert.Equal(AlltalkInstanceType.Local, _config.EchokrauTts.InstanceType);
        Assert.False(load.IsCompleted);
        hold.Release();
        await load.WaitAsync(Deadline);
        Assert.Equal(0, _mapped);
    }

    [Fact]
    public async Task RefusedLocalSwitch_LeavesTheRemoteLoadAlone()
    {
        var svc = await Create(TestHost.For(OSPlatform.OSX));
        UseRemote(UrlA);
        var load = Task.Run(svc.RefreshBackend);
        var request = await _a.NextRequest();

        await svc.SwitchInstanceTypeAsync(AlltalkInstanceType.Local, null, Event);
        request.Answer(List(VoiceA1));
        await load.WaitAsync(Deadline);

        Assert.Equal(new[] { VoiceA1 }, Stored());
    }

    // ── Retry ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task NoListTwice_TriesAfterFiveAndTwentySeconds_AndStopsWithTheList()
    {
        var svc = await Create();
        UseRemote(UrlA);
        _a.Instant = new Queue<List<string>?>(new[] { null, null, List(VoiceA1) });

        svc.RefreshBackend();
        Assert.Equal(TimeSpan.FromSeconds(5), await _time.NextWait());
        Assert.Equal(new[] { OldVoice }, Stored());
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(15), await _time.NextWait());
        Assert.Equal(new[] { OldVoice }, Stored());
        Assert.Equal(0, _mapped);
        _time.Advance(TimeSpan.FromSeconds(15));
        await svc.VoiceLoadTask.WaitAsync(Deadline);

        Assert.Equal(new[] { VoiceA1 }, Stored());
        Assert.Equal(1, _mapped);
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(new[] { 0d, 5d, 20d }, _a.AskedAt);
    }

    [Fact]
    public async Task RetryWaits_CountFromTheEndOfTheTry_AndStayAtSixtySeconds()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var load = Task.Run(svc.RefreshBackend);
        var waits = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            var request = await _a.NextRequest();
            _time.Advance(TimeSpan.FromSeconds(10));
            request.Answer(null);
            var wait = await _time.NextWait();
            waits.Add(wait.TotalSeconds);
            _time.Advance(wait);
        }
        await load.WaitAsync(Deadline);
        (await _a.NextRequest()).Answer(List(VoiceA1));
        await svc.VoiceLoadTask.WaitAsync(Deadline);

        Assert.Equal(new[] { 5d, 15d, 30d, 60d, 60d, 60d }, waits);
        Assert.Equal(new[] { 0d, 15d, 40d, 80d, 150d, 220d, 290d }, _a.AskedAt);
    }

    public enum RetryEnd { Dispose, NewerRefresh, ChangedUrl, AudioFilesOnly, SwitchToAudioFilesOnly }

    [Theory]
    [InlineData(RetryEnd.Dispose)]
    [InlineData(RetryEnd.NewerRefresh)]
    [InlineData(RetryEnd.ChangedUrl)]
    [InlineData(RetryEnd.AudioFilesOnly)]
    [InlineData(RetryEnd.SwitchToAudioFilesOnly)]
    public async Task Retry_Ends(RetryEnd end)
    {
        var svc = await Create();
        UseRemote(UrlA);
        _a.Instant = new Queue<List<string>?>(new[] { null, List(VoiceA1), List(VoiceA2) });
        svc.RefreshBackend();
        var wait = await _time.NextWait();
        var retry = svc.VoiceLoadTask;

        switch (end)
        {
            case RetryEnd.Dispose: svc.Dispose(); break;
            case RetryEnd.NewerRefresh: svc.RefreshBackend(); break;
            case RetryEnd.ChangedUrl: _config.EchokrauTts.BaseUrl = UrlB; break;
            case RetryEnd.AudioFilesOnly: _config.EchokrauTts.InstanceType = AlltalkInstanceType.None; break;
            case RetryEnd.SwitchToAudioFilesOnly: await svc.SwitchInstanceTypeAsync(AlltalkInstanceType.None, null, Event); break;
        }
        _time.Advance(wait);
        await retry.WaitAsync(Deadline);

        Assert.Equal(end == RetryEnd.NewerRefresh ? 2 : 1, _a.Asked);
        Assert.Equal(end == RetryEnd.NewerRefresh ? new[] { VoiceA1 } : new[] { OldVoice }, Stored());
        Assert.Equal(0, _b.Asked);
    }

    [Fact]
    public async Task Retry_EndsWhenTheLocalEngineStopped()
    {
        var svc = await Create();
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Local;
        _ek.Setup(e => e.InstanceRunning).Returns(true);
        _a.Instant = new Queue<List<string>?>(new[] { null, List(VoiceA1) });
        svc.RefreshBackend();
        var wait = await _time.NextWait();

        _ek.Setup(e => e.InstanceRunning).Returns(false);
        _time.Advance(wait);
        await svc.VoiceLoadTask.WaitAsync(Deadline);

        Assert.Equal(1, _a.Asked);
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }

    [Fact]
    public async Task ThreeFailures_AreOneWarning_OverServiceAndBackend()
    {
        var svc = await Create(createBackend: () =>
            new EchokrauTtsBackend(_config, _log.Object, listClient: new HttpClient(new FailingHandler())));
        UseRemote(UrlA);

        svc.RefreshBackend();
        _time.Advance(await _time.NextWait());
        _time.Advance(await _time.NextWait());
        Assert.Equal(TimeSpan.FromSeconds(30), await _time.NextWait());

        Assert.Equal(1, Logged(nameof(ILogService.Warning)));
        Assert.Equal(0, Logged(nameof(ILogService.Error)));
        Assert.Equal(3, Logged(nameof(ILogService.Debug), nameof(ITTSBackend.GetAvailableVoices)));
    }

    [Fact]
    public async Task ExceptionInTheApply_IsAFailedLoad_AndIsRetried()
    {
        var svc = await Create();
        UseRemote(UrlA);
        _a.Instant = new Queue<List<string>?>(new[] { List(VoiceA1), List(VoiceA1) });
        var broken = true;
        _dbHook.BeforeWrite = _ =>
        {
            if (!broken) return;
            broken = false;
            throw new InvalidOperationException("database is locked");
        };

        svc.RefreshBackend();
        Assert.Equal(1, Logged(nameof(ILogService.Warning)));
        Assert.Equal(new[] { OldVoice }, Stored());
        _time.Advance(await _time.NextWait());
        await svc.VoiceLoadTask.WaitAsync(Deadline);

        Assert.Equal(new[] { VoiceA1 }, Stored());
        Assert.Equal(1, _mapped);
    }

    // ── Callers that must not wait ────────────────────────────────────────────

    [Fact]
    public async Task DatabaseWiped_ReturnsWhileTheRequestIsOpen_AndReplacesARunningLoad()
    {
        var svc = await Create();
        UseRemote(UrlA);
        var running = Task.Run(svc.RefreshBackend);
        var runningRequest = await _a.NextRequest();

        await Task.Run(_db.WipeAll).WaitAsync(Deadline);
        var request = await _a.NextRequest();
        Assert.True(runningRequest.Cancelled);
        Assert.Empty(Stored());

        runningRequest.Answer(List(VoiceA1));
        await running.WaitAsync(Deadline);
        Assert.Empty(Stored());
        request.Answer(List(VoiceA1, VoiceA2));
        await svc.VoiceLoadTask.WaitAsync(Deadline);
        Assert.Equal(new[] { VoiceA1, VoiceA2 }, Stored());
    }

    [Theory]
    [InlineData(TTSBackends.EchokrauTTS)]
    [InlineData(TTSBackends.Alltalk)]
    public async Task InstanceReady_ReturnsWhileTheRequestIsOpen(TTSBackends engine)
    {
        var svc = await Create();
        _config.BackendSelection = engine;
        _config.EchokrauTts.InstanceType = AlltalkInstanceType.Local;
        _config.Alltalk.InstanceType = AlltalkInstanceType.Local;
        _ek.Setup(e => e.InstanceRunning).Returns(true);
        _alltalk.Setup(e => e.InstanceRunning).Returns(true);

        await Task.Run(() =>
        {
            if (engine == TTSBackends.EchokrauTTS) _ek.Raise(e => e.OnInstanceReady += null);
            else _alltalk.Raise(e => e.OnInstanceReady += null);
        }).WaitAsync(Deadline);
        var request = await _a.NextRequest();
        Assert.Equal(new[] { OldVoice }, Stored());

        request.Answer(List(VoiceA1));
        await svc.VoiceLoadTask.WaitAsync(Deadline);
        Assert.Equal(new[] { VoiceA1 }, Stored());
    }

    [Fact]
    public async Task Dispose_ReturnsWhileAnApplyIsHeld_AndTheRestIsNotWritten()
    {
        var svc = await Create();
        UseRemote(UrlA);
        using var hold = _dbHook.HoldFirstWrite();
        var load = Task.Run(svc.RefreshBackend);
        (await _a.NextRequest()).Answer(List(VoiceA1, VoiceA2));
        await hold.Reached.WaitAsync(Deadline);

        await Task.Run(svc.Dispose).WaitAsync(Deadline);
        Assert.False(load.IsCompleted);

        hold.Release();
        await load.WaitAsync(Deadline);
        Assert.Equal(new[] { VoiceA1 }, _dbHook.Writes);
        Assert.Equal(0, _mapped);
        Assert.Equal(0, Logged(nameof(ILogService.Warning)));
    }

    [Fact]
    public async Task RefreshAfterDispose_AsksNobody()
    {
        var svc = await Create();
        UseRemote(UrlA);
        svc.Dispose();

        await Task.Run(svc.RefreshBackend).WaitAsync(Deadline);

        Assert.Equal(0, _a.Asked);
    }

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class Request(CancellationToken ct)
    {
        private readonly TaskCompletionSource<List<string>?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Cancelled => ct.IsCancellationRequested;
        public void Answer(List<string>? voices) => _answer.TrySetResult(voices);

        public List<string>? Wait(bool honoursCancel)
        {
            try
            {
                return _answer.Task.WaitAsync(honoursCancel ? ct : CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }
    }

    /// <summary>A server whose list request stays open until the test answers it. By default it answers a cancelled
    /// request too: the worst case for the guard.</summary>
    private sealed class FakeServer(TimeProvider time) : ITTSBackend
    {
        private readonly Channel<Request> _requests = Channel.CreateUnbounded<Request>();
        private readonly DateTimeOffset _start = time.GetUtcNow();
        private readonly ConcurrentQueue<double> _askedAt = new();
        private readonly TaskCompletionSource _answerTaken = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool HonoursCancel { get; set; }
        public Queue<List<string>?>? Instant { get; set; }
        public ConcurrentQueue<string> Lines { get; } = new();
        public int Asked => _askedAt.Count;
        public double[] AskedAt => _askedAt.ToArray();
        public Task LastAnswerTaken => _answerTaken.Task;

        public Task<Request> NextRequest() => _requests.Reader.ReadAsync().AsTask().WaitAsync(Deadline);

        public List<string>? GetAvailableVoices(EKEventId eventId, CancellationToken ct)
        {
            _askedAt.Enqueue((time.GetUtcNow() - _start).TotalSeconds);
            if (Instant != null) return Instant.Dequeue();
            var request = new Request(ct);
            _requests.Writer.TryWrite(request);
            var voices = request.Wait(HonoursCancel);
            _answerTaken.TrySetResult();
            return voices;
        }

        public Task<Stream?> GenerateAudioStreamFromVoice(EKEventId eventId, VoiceMessage voiceLine, string voice,
            ClientLanguage language, Action<string>? onJobStarted = null, InlineVoiceReference? reference = null)
        {
            Lines.Enqueue(voiceLine.Text);
            return Task.FromResult<Stream?>(new MemoryStream(new byte[] { 1 }));
        }

        public Task<string> CheckReady(EKEventId eventId) => Task.FromResult("Ready");
        public Task StopGenerating(EKEventId eventId, string? jobId = null) => Task.CompletedTask;
    }

    /// <summary>Reports every started wait, so a test advances the clock only once the wait exists.</summary>
    private sealed class RecordingTime() : FakeTimeProvider(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero))
    {
        private readonly Channel<TimeSpan> _waits = Channel.CreateUnbounded<TimeSpan>();

        public Task<TimeSpan> NextWait() => _waits.Reader.ReadAsync().AsTask().WaitAsync(Deadline);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _waits.Writer.TryWrite(dueTime);
            return timer;
        }
    }

    internal sealed class Hold : IDisposable
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _used;
        public Task Reached => _reached.Task;
        public void Release() => _released.TrySetResult();
        public void Dispose() => Release();

        public void Pass()
        {
            if (Interlocked.Exchange(ref _used, 1) != 0) return;
            _reached.TrySetResult();
            _released.Task.Wait();
        }
    }

    /// <summary>The real database with a hook in front of every voice write.</summary>
    public class HookedDb : DispatchProxy
    {
        private readonly ConcurrentQueue<string> _writes = new();
        private IDatabaseService _target = null!;

        public Action<string>? BeforeWrite { get; set; }
        public string[] Writes => _writes.ToArray();

        public static IDatabaseService Wrap(IDatabaseService target, out HookedDb hook)
        {
            var proxy = Create<IDatabaseService, HookedDb>();
            hook = (HookedDb)(object)proxy;
            hook._target = target;
            return proxy;
        }

        internal Hold HoldFirstWrite()
        {
            var hold = new Hold();
            BeforeWrite = _ => hold.Pass();
            return hold;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IDatabaseService.UpsertVoice)) OnWrite(((VoiceEntity)args![0]!).BackendVoice);
            if (targetMethod.Name == nameof(IDatabaseService.DeleteVoice)) OnWrite((string)args![0]!);
            try
            {
                return targetMethod.Invoke(_target, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private void OnWrite(string voice)
        {
            _writes.Enqueue(voice);
            BeforeWrite?.Invoke(voice);
        }
    }
}
