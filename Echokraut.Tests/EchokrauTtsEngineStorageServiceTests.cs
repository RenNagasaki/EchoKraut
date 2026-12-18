using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echotools.Logging.Services;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public class EchokrauTtsEngineStorageServiceTests
{
    private const string LocalBase = "http://127.0.0.1:8765/";
    private const string HealthWithEngines = """{"status":"ok","backend":"xtts","features":["engines"]}""";

    private const string Inventory = """
        {"managed":true,"active":"xtts","trash_bytes":0,"engines":[
          {"id":"xtts","name":"XTTS","group":"cuda","installed":true,"active":true,"model_bytes":100,"venv_bytes":200,
           "removable":false,"blocked_by":[],"problem":null},
          {"id":"qwen_1_7b","name":"Qwen 1.7B","group":"qwen","installed":true,"active":false,"model_bytes":3221225472,
           "venv_bytes":5,"removable":true,"blocked_by":["qwen",".venv-cuda"],"problem":"invalid_config"}]}
        """;

    private const string OkResult = """
        {"engine":"qwen_1_7b","status":"ok","freed_bytes":3221225472,
         "disk":[{"path":"C:\\","free_before":1000,"free_after":null}],
         "removed":[{"path":"qwen","root":"models","bytes":3221225472}],"left":[],"markers":["engine-qwen_1_7b"]}
        """;

    private const string PartialResult = """
        {"engine":"qwen_1_7b","status":"partial","freed_bytes":10,"disk":[],"removed":[],
         "left":[{"path":"qwen","root":"models","reason":"rename_failed","bytes":10,"error":"in use"}],"markers":[]}
        """;

    private sealed record Seen(HttpMethod Method, string Uri, string? Body, string? MediaType, string? Authorization, bool HasOrigin);

    /// <summary>The local wrapper: answers /health and /engines, hands the uninstall POST to <see cref="Uninstall"/>.</summary>
    private sealed class FakeWrapper : HttpMessageHandler
    {
        private readonly List<Seen> _seen = [];
        public string Health = HealthWithEngines;
        public Func<HttpResponseMessage> Engines = () => Json(HttpStatusCode.OK, Inventory);
        public Func<CancellationToken, Task<HttpResponseMessage>> Uninstall = _ => Task.FromResult(Json(HttpStatusCode.OK, OkResult));
        public string? HangOn;
        public readonly TaskCompletionSource Hanging = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<Seen> Seen { get { lock (_seen) return _seen.ToList(); } }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            var auth = request.Headers.TryGetValues("Authorization", out var values) ? values.Single() : null;
            lock (_seen)
                _seen.Add(new Seen(request.Method, request.RequestUri!.ToString(), body,
                    request.Content?.Headers.ContentType?.MediaType, auth, request.Headers.Contains("Origin")));
            var path = request.RequestUri!.AbsolutePath;
            if (path == HangOn)
            {
                Hanging.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            if (path == "/health") return Json(HttpStatusCode.OK, Health);
            if (path == "/engines") return Engines();
            if (path.EndsWith("/uninstall", StringComparison.Ordinal)) return await Uninstall(ct);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Text(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body) };

    private sealed class Harness
    {
        public readonly FakeWrapper Wrapper = new();
        public readonly FakeTimeProvider Time = new();
        public readonly Mock<IEchokrauTtsInstanceService> Instance = new();
        public readonly Configuration Config = new() { EchokrauTts = { BaseUrl = "http://192.0.2.10:7851" } };
        public readonly EchokrauTtsEngineStorageService Service;

        public Harness(bool running = true)
        {
            Instance.SetupGet(i => i.InstanceRunning).Returns(running);
            Instance.SetupGet(i => i.LocalApiBaseUrl).Returns(LocalBase);
            Service = new EchokrauTtsEngineStorageService(Config, Instance.Object, new Mock<ILogService>().Object,
                new HttpClient(Wrapper), Time);
        }

        public int Count(HttpMethod method, string path)
            => Wrapper.Seen.Count(s => s.Method == method && new Uri(s.Uri).AbsolutePath == path);
    }

    private static async Task<Harness> Loaded()
    {
        var h = new Harness();
        await h.Service.RefreshAsync();
        Assert.Equal(EngineStorageState.Loaded, h.Service.State);
        return h;
    }

    // ── Refresh ──

    [Theory]
    [InlineData("""{"status":"ok","backend":"xtts"}""")]
    [InlineData("""{"status":"ok","backend":"xtts","features":["x"]}""")]
    [InlineData("""{"status":"ok","backend":"xtts","features":null}""")]
    public async Task Refresh_WrapperWithoutTheEnginesFeature_IsUnsupported_AfterOnlyHealth(string health)
    {
        var h = new Harness();
        h.Wrapper.Health = health;

        await h.Service.RefreshAsync();

        Assert.Equal(EngineStorageState.Unsupported, h.Service.State);
        var seen = Assert.Single(h.Wrapper.Seen);
        Assert.Equal(LocalBase + "health", seen.Uri);
    }

    [Fact]
    public async Task Refresh_WrapperNotRunning_IsNotRunning_WithoutARequest()
    {
        var h = new Harness(running: false);

        await h.Service.RefreshAsync();

        Assert.Equal(EngineStorageState.NotRunning, h.Service.State);
        Assert.Empty(h.Wrapper.Seen);
    }

    [Fact]
    public async Task Refresh_ParsesTheFullRowShape()
    {
        var h = await Loaded();

        var inventory = h.Service.Inventory!;
        Assert.True(inventory.managed);
        Assert.Equal("xtts", inventory.active);
        Assert.Equal(2, inventory.engines.Count);
        var qwen = inventory.engines[1];
        Assert.Equal("qwen_1_7b", qwen.id);
        Assert.Equal("Qwen 1.7B", qwen.name);
        Assert.Equal("qwen", qwen.group);
        Assert.True(qwen.installed);
        Assert.False(qwen.active);
        Assert.Equal(3_221_225_472L, qwen.model_bytes);
        Assert.Equal(5L, qwen.venv_bytes);
        Assert.True(qwen.removable);
        Assert.Equal(["qwen", ".venv-cuda"], qwen.blocked_by);
        Assert.Equal("invalid_config", qwen.problem);
        Assert.Null(inventory.engines[0].problem);
    }

    [Fact]
    public async Task EveryRequest_GoesToTheLocalWrapper_NeverToBaseUrl()
    {
        var h = await Loaded();
        await h.Service.UninstallAsync("qwen_1_7b");

        Assert.Equal(5, h.Wrapper.Seen.Count); // health, engines, POST, health, engines
        Assert.All(h.Wrapper.Seen, s => Assert.StartsWith(LocalBase, s.Uri));
    }

    [Fact]
    public async Task Refresh_EnginesAnswers401_IsFailed_Unauthorized()
    {
        var h = new Harness();
        h.Wrapper.Engines = () => Json(HttpStatusCode.Unauthorized, """{"detail":"missing or invalid API key"}""");

        await h.Service.RefreshAsync();

        Assert.Equal(EngineStorageState.Failed, h.Service.State);
        Assert.Equal(EngineStorageRefusal.Unauthorized, h.Service.LastRefusal!.Reason);
    }

    [Fact]
    public async Task Refresh_NotManaged_KeepsTheRows_NoneRemovable()
    {
        var h = new Harness();
        h.Wrapper.Engines = () => Json(HttpStatusCode.OK, """
            {"managed":false,"active":"xtts","trash_bytes":0,"engines":[
              {"id":"f5","name":"F5","group":"cuda","installed":true,"active":false,"model_bytes":7,"venv_bytes":0,
               "removable":false,"blocked_by":[],"problem":null}]}
            """);

        await h.Service.RefreshAsync();

        Assert.Equal(EngineStorageState.NotManaged, h.Service.State);
        var row = Assert.Single(h.Service.Inventory!.engines);
        Assert.Equal("f5", row.id);
        Assert.False(row.removable);
        Assert.False(await h.Service.UninstallAsync("f5"));
        Assert.Equal(0, h.Count(HttpMethod.Post, "/engines/f5/uninstall"));
    }

    [Fact]
    public async Task Refresh_RaisesChangedTwice_LoadingThenLoaded()
    {
        var h = new Harness();
        var states = new List<EngineStorageState>();
        h.Service.Changed += () => states.Add(h.Service.State);

        await h.Service.RefreshAsync();

        Assert.Equal([EngineStorageState.Loading, EngineStorageState.Loaded], states);
    }

    [Fact]
    public async Task InstanceReady_RemembersTheTrashOfTheListBeforeIt()
    {
        var h = new Harness();
        h.Wrapper.Engines = () => Json(HttpStatusCode.OK, """{"managed":true,"active":"xtts","trash_bytes":4096,"engines":[]}""");
        await h.Service.RefreshAsync();
        Assert.Null(h.Service.TrashBytesBeforeRestart);

        h.Instance.Raise(i => i.OnInstanceReady += null);

        Assert.Equal(4096L, h.Service.TrashBytesBeforeRestart);
    }

    // ── Uninstall request ──

    [Fact]
    public async Task Uninstall_SendsTheExactRequest_WithTheApiKey()
    {
        var h = await Loaded();
        h.Config.EchokrauTts.ApiKey = "k";

        Assert.True(await h.Service.UninstallAsync("qwen_1_7b"));

        var post = Assert.Single(h.Wrapper.Seen, s => s.Method == HttpMethod.Post);
        Assert.Equal(LocalBase + "engines/qwen_1_7b/uninstall", post.Uri);
        Assert.Equal("application/json", post.MediaType);
        using var body = JsonDocument.Parse(post.Body!);
        var property = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("confirm", property.Name);
        Assert.Equal("qwen_1_7b", property.Value.GetString());
        Assert.Equal("Bearer k", post.Authorization);
        Assert.False(post.HasOrigin);
    }

    [Fact]
    public async Task Uninstall_WithoutApiKey_SendsNoAuthorization()
    {
        var h = await Loaded();

        await h.Service.UninstallAsync("qwen_1_7b");

        Assert.All(h.Wrapper.Seen, s => Assert.Null(s.Authorization));
    }

    [Fact]
    public async Task Uninstall_IdWithASpace_IsEscapedInThePath()
    {
        var h = await Loaded();

        await h.Service.UninstallAsync("a b");

        var post = Assert.Single(h.Wrapper.Seen, s => s.Method == HttpMethod.Post);
        Assert.Equal("/engines/a%20b/uninstall", new Uri(post.Uri).AbsolutePath);
    }

    [Fact]
    public async Task Uninstall_Ok_KeepsTheResult_WithNullDiskValues()
    {
        var h = await Loaded();

        await h.Service.UninstallAsync("qwen_1_7b");

        var result = h.Service.LastResult!;
        Assert.Equal("ok", result.status);
        Assert.Equal(3_221_225_472L, result.freed_bytes);
        Assert.Equal(1000L, result.disk[0].free_before);
        Assert.Null(result.disk[0].free_after);
        Assert.Equal(["engine-qwen_1_7b"], result.markers);
        Assert.Null(h.Service.LastRefusal);
        Assert.False(h.Service.Busy);
    }

    public static TheoryData<HttpStatusCode, string, string> Refusals => new()
    {
        { HttpStatusCode.Conflict, """{"detail":{"reason":"active_engine","message":"m"}}""", "active_engine" },
        { HttpStatusCode.NotFound, """{"detail":"Not Found"}""", EngineStorageRefusal.WrapperTooOld },
        { HttpStatusCode.NotFound, """{"detail":{"reason":"unknown_engine","message":"unknown engine 'x'"}}""", "unknown_engine" },
        { HttpStatusCode.Unauthorized, "", EngineStorageRefusal.Unauthorized },
        { HttpStatusCode.InternalServerError, "Internal Server Error", "http_500" },
        { HttpStatusCode.Forbidden, """{"detail":{"reason":"cross_origin","message":"m"}}""", "cross_origin" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Uninstall_Refused_MapsTheReason(HttpStatusCode status, string body, string reason)
    {
        var h = await Loaded();
        h.Wrapper.Uninstall = _ => Task.FromResult(Text(status, body));

        Assert.True(await h.Service.UninstallAsync("qwen_1_7b"));

        Assert.Equal(reason, h.Service.LastRefusal!.Reason);
        Assert.Null(h.Service.LastResult);
    }

    [Fact]
    public async Task Uninstall_Refused_KeepsTheWrapperMessage()
    {
        var h = await Loaded();
        h.Wrapper.Uninstall = _ => Task.FromResult(Json(HttpStatusCode.Conflict, """{"detail":{"reason":"busy","message":"another uninstall is running"}}"""));

        await h.Service.UninstallAsync("qwen_1_7b");

        Assert.Equal(new EngineStorageRefusal("busy", "another uninstall is running"), h.Service.LastRefusal);
    }

    [Fact]
    public async Task Uninstall_HandlerThrows_IsUnreachable()
    {
        var h = await Loaded();
        h.Wrapper.Uninstall = _ => throw new HttpRequestException("connection refused");

        await h.Service.UninstallAsync("qwen_1_7b");

        Assert.Equal(EngineStorageRefusal.Unreachable, h.Service.LastRefusal!.Reason);
    }

    [Fact]
    public async Task Uninstall_NoAnswerWithinTenMinutes_IsTimeout_ThenRefreshes()
    {
        var h = await Loaded();
        var posted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Wrapper.Uninstall = async ct =>
        {
            posted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("the delay never ends without cancellation");
        };

        var uninstall = h.Service.UninstallAsync("qwen_1_7b");
        await posted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        h.Time.Advance(EchokrauTtsEngineStorageService.UninstallTimeout - TimeSpan.FromSeconds(1));
        Assert.False(uninstall.IsCompleted);
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(await uninstall.WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal(EngineStorageRefusal.Timeout, h.Service.LastRefusal!.Reason);
        Assert.Equal(2, h.Count(HttpMethod.Get, "/engines"));
        Assert.Equal(EngineStorageState.Loaded, h.Service.State);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/engines")]
    public async Task Refresh_NoAnswerWithinItsBudget_FailsWithTimeout(string path)
    {
        var h = new Harness();
        h.Wrapper.HangOn = path;
        var budget = path == "/health"
            ? EchokrauTtsEngineStorageService.HealthTimeout
            : EchokrauTtsEngineStorageService.InventoryTimeout;

        var refresh = h.Service.RefreshAsync();
        await h.Wrapper.Hanging.Task.WaitAsync(TimeSpan.FromSeconds(30));
        h.Time.Advance(budget - TimeSpan.FromSeconds(1));
        Assert.False(refresh.IsCompleted);
        h.Time.Advance(TimeSpan.FromSeconds(2));
        await refresh.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(EngineStorageState.Failed, h.Service.State);
        Assert.Equal(EngineStorageRefusal.Timeout, h.Service.LastRefusal!.Reason);
    }

    [Fact]
    public async Task Uninstall_WhileAnotherRuns_IsRefusedWithoutARequest()
    {
        var h = await Loaded();
        var posted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Wrapper.Uninstall = _ =>
        {
            posted.TrySetResult();
            return release.Task;
        };

        var first = h.Service.UninstallAsync("qwen_1_7b");
        await posted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(h.Service.Busy);

        Assert.False(await h.Service.UninstallAsync("qwen_1_7b"));

        release.SetResult(Json(HttpStatusCode.OK, OkResult));
        Assert.True(await first.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(1, h.Count(HttpMethod.Post, "/engines/qwen_1_7b/uninstall"));
        Assert.False(h.Service.Busy);
    }

    [Fact]
    public async Task Uninstall_BeforeTheListIsLoaded_IsRefusedWithoutARequest()
    {
        var h = new Harness();

        Assert.False(await h.Service.UninstallAsync("qwen_1_7b"));

        Assert.Empty(h.Wrapper.Seen);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("partial")]
    [InlineData("refused")]
    public async Task Uninstall_AnyOutcome_ReloadsTheList(string outcome)
    {
        var h = await Loaded();
        h.Wrapper.Uninstall = _ => Task.FromResult(outcome switch
        {
            "ok" => Json(HttpStatusCode.OK, OkResult),
            "partial" => Json(HttpStatusCode.OK, PartialResult),
            _ => Json(HttpStatusCode.Conflict, """{"detail":{"reason":"active_engine","message":"m"}}"""),
        });

        await h.Service.UninstallAsync("qwen_1_7b");

        var seen = h.Wrapper.Seen.Select(s => $"{s.Method} {new Uri(s.Uri).AbsolutePath}").ToList();
        Assert.Equal(["GET /health", "GET /engines", "POST /engines/qwen_1_7b/uninstall", "GET /health", "GET /engines"], seen);
        Assert.Equal(EngineStorageState.Loaded, h.Service.State);
    }

    [Fact]
    public async Task Uninstall_Partial_KeepsTheLeftEntries()
    {
        var h = await Loaded();
        h.Wrapper.Uninstall = _ => Task.FromResult(Json(HttpStatusCode.OK, PartialResult));

        await h.Service.UninstallAsync("qwen_1_7b");

        var left = Assert.Single(h.Service.LastResult!.left);
        Assert.Equal("rename_failed", left.reason);
        Assert.Equal("in use", left.error);
        Assert.Equal(10L, left.bytes);
    }

    [Fact]
    public async Task Uninstall_RefusalSurvivesTheFollowUpRefresh_UntilTheNextUninstall()
    {
        var h = await Loaded();
        h.Wrapper.Uninstall = _ => Task.FromResult(Json(HttpStatusCode.Conflict, """{"detail":{"reason":"busy","message":"m"}}"""));
        await h.Service.UninstallAsync("qwen_1_7b");

        await h.Service.RefreshAsync();
        Assert.Equal("busy", h.Service.LastRefusal!.Reason);

        h.Wrapper.Uninstall = _ => Task.FromResult(Json(HttpStatusCode.OK, OkResult));
        await h.Service.UninstallAsync("qwen_1_7b");
        Assert.Null(h.Service.LastRefusal);
    }

    [Fact]
    public async Task Refresh_AfterAFailedRefresh_ClearsItsRefusal()
    {
        var h = new Harness();
        h.Wrapper.Engines = () => Text(HttpStatusCode.InternalServerError, "boom");
        await h.Service.RefreshAsync();
        Assert.Equal("http_500", h.Service.LastRefusal!.Reason);

        h.Wrapper.Engines = () => Json(HttpStatusCode.OK, Inventory);
        await h.Service.RefreshAsync();

        Assert.Null(h.Service.LastRefusal);
        Assert.Equal(EngineStorageState.Loaded, h.Service.State);
    }
}
