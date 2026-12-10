using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Backend;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;

namespace Echokraut.Services;

/// <inheritdoc cref="IEchokrauTtsEngineStorageService"/>
public sealed class EchokrauTtsEngineStorageService : IEchokrauTtsEngineStorageService, IDisposable
{
    internal static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(5);
    // The wrapper walks every model and venv tree for this answer.
    internal static readonly TimeSpan InventoryTimeout = TimeSpan.FromMinutes(2);
    // The wrapper empties its trash before it answers.
    internal static readonly TimeSpan UninstallTimeout = TimeSpan.FromMinutes(10);
    internal const string EnginesFeature = "engines";

    // No client-wide timeout: each request gets its own budget from the injected clock.
    private static readonly HttpClient SharedClient = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly Configuration _config;
    private readonly IEchokrauTtsInstanceService _instance;
    private readonly ILogService _log;
    private readonly HttpClient _client;
    private readonly TimeProvider _time;
    private readonly object _gate = new();

    private EngineStorageState _state = EngineStorageState.Idle;
    private EchokrauTtsEnginesResponse? _inventory;
    private EchokrauTtsUninstallResult? _lastResult;
    private EngineStorageRefusal? _lastRefusal;
    private bool _refusalFromRefresh;
    private bool _busy;
    private long? _trashBytesBeforeRestart;
    private int _refreshGeneration;

    public event Action? Changed;

    public EchokrauTtsEngineStorageService(Configuration config, IEchokrauTtsInstanceService instance, ILogService log,
        HttpClient? client = null, TimeProvider? time = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _instance = instance ?? throw new ArgumentNullException(nameof(instance));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _client = client ?? SharedClient;
        _time = time ?? TimeProvider.System;
        _instance.OnInstanceReady += OnInstanceReady;
    }

    public EngineStorageState State { get { lock (_gate) return _state; } }
    public EchokrauTtsEnginesResponse? Inventory { get { lock (_gate) return _inventory; } }
    public EchokrauTtsUninstallResult? LastResult { get { lock (_gate) return _lastResult; } }
    public EngineStorageRefusal? LastRefusal { get { lock (_gate) return _lastRefusal; } }
    public bool Busy { get { lock (_gate) return _busy; } }
    public long? TrashBytesBeforeRestart { get { lock (_gate) return _trashBytesBeforeRestart; } }

    public async Task RefreshAsync()
    {
        int generation;
        var running = _instance.InstanceRunning;
        lock (_gate)
        {
            generation = ++_refreshGeneration;
            if (_refusalFromRefresh)
            {
                _lastRefusal = null;
                _refusalFromRefresh = false;
            }
            _state = running ? EngineStorageState.Loading : EngineStorageState.NotRunning;
        }
        Raise();
        if (!running) return;

        var (state, inventory, refusal) = await LoadAsync().ConfigureAwait(false);
        lock (_gate)
        {
            // A newer refresh started meanwhile; its answer is the one to show.
            if (generation != _refreshGeneration) return;
            _state = state;
            if (inventory != null) _inventory = inventory;
            if (refusal != null)
            {
                _lastRefusal = refusal;
                _refusalFromRefresh = true;
            }
        }
        Raise();
    }

    public async Task<bool> UninstallAsync(string id)
    {
        var eventId = new EKEventId(0, TextSource.Backend);
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(id) || _busy || _state != EngineStorageState.Loaded || !_instance.InstanceRunning)
            {
                _log.Info(nameof(UninstallAsync),
                    $"Engine uninstall of '{id}' not sent (busy={_busy}, state={_state}, running={_instance.InstanceRunning})", eventId);
                return false;
            }
            _busy = true;
            _lastResult = null;
            _lastRefusal = null;
            _refusalFromRefresh = false;
            _trashBytesBeforeRestart = null;
        }
        Raise();

        try
        {
            _log.Info(nameof(UninstallAsync), $"Removing engine '{id}' from the local EchokrauTTS", eventId);
            using var content = new StringContent(JsonSerializer.Serialize(new { confirm = id }), Encoding.UTF8, "application/json");
            var reply = await SendAsync(HttpMethod.Post, $"engines/{Uri.EscapeDataString(id)}/uninstall", content,
                UninstallTimeout).ConfigureAwait(false);
            var result = reply.Refusal == null ? Parse<EchokrauTtsUninstallResult>(reply.Body) : null;
            var refusal = reply.Refusal
                ?? (result == null ? new EngineStorageRefusal(EngineStorageRefusal.InvalidResponse, null) : null);
            if (refusal != null)
                _log.Warning(nameof(UninstallAsync), $"Engine uninstall of '{id}' refused: {refusal.Reason} {refusal.Message}", eventId);
            else
                _log.Info(nameof(UninstallAsync),
                    $"Engine uninstall of '{id}': {result!.status}, freed {result.freed_bytes} bytes, {result.left.Count} left", eventId);
            lock (_gate)
            {
                _lastResult = result;
                _lastRefusal = refusal;
            }
            Raise();
            await RefreshAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            lock (_gate) _busy = false;
            Raise();
        }
    }

    private async Task<(EngineStorageState State, EchokrauTtsEnginesResponse? Inventory, EngineStorageRefusal? Refusal)> LoadAsync()
    {
        var health = await SendAsync(HttpMethod.Get, _config.EchokrauTts.HealthPath.TrimStart('/'), null, HealthTimeout)
            .ConfigureAwait(false);
        if (health.Refusal != null) return (EngineStorageState.Failed, null, health.Refusal);
        if (EchokrauTtsBackend.ParseHealth(health.Body)?.features?.Contains(EnginesFeature) != true)
            return (EngineStorageState.Unsupported, null, null);

        var engines = await SendAsync(HttpMethod.Get, "engines", null, InventoryTimeout).ConfigureAwait(false);
        if (engines.Refusal != null) return (EngineStorageState.Failed, null, engines.Refusal);
        var inventory = Parse<EchokrauTtsEnginesResponse>(engines.Body);
        if (inventory == null)
            return (EngineStorageState.Failed, null, new EngineStorageRefusal(EngineStorageRefusal.InvalidResponse, null));
        return (inventory.managed ? EngineStorageState.Loaded : EngineStorageState.NotManaged, inventory, null);
    }

    private readonly record struct Reply(string Body, EngineStorageRefusal? Refusal);

    private async Task<Reply> SendAsync(HttpMethod method, string path, HttpContent? content, TimeSpan timeout)
    {
        using var request = new HttpRequestMessage(method, _instance.LocalApiBaseUrl + path) { Content = content };
        EchokrauTtsAuth.Apply(request, _config.EchokrauTts.ApiKey);
        using var budget = new CancellationTokenSource(timeout, _time);
        try
        {
            using var response = await _client.SendAsync(request, budget.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(budget.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? new Reply(body, null)
                : new Reply(body, MapRefusal(response.StatusCode, body));
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            _log.Warning(nameof(SendAsync), $"{method} {path}: no answer within {timeout}", new EKEventId(0, TextSource.Backend));
            return new Reply(string.Empty, new EngineStorageRefusal(EngineStorageRefusal.Timeout, null));
        }
        catch (HttpRequestException ex)
        {
            _log.Warning(nameof(SendAsync), $"{method} {path}: {ex.Message}", new EKEventId(0, TextSource.Backend));
            return new Reply(string.Empty, new EngineStorageRefusal(EngineStorageRefusal.Unreachable, ex.Message));
        }
    }

    /// <summary>
    /// A non-2xx answer as a refusal: the wrapper's <c>detail.reason</c> when there is one; FastAPI also
    /// sends <c>detail</c> as a plain string, and a proxy or crash may send no JSON at all.
    /// </summary>
    internal static EngineStorageRefusal MapRefusal(HttpStatusCode status, string body)
    {
        string? reason = null;
        string? message = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("detail", out var detail))
            {
                if (detail.ValueKind == JsonValueKind.String)
                    message = detail.GetString();
                else if (detail.ValueKind == JsonValueKind.Object)
                {
                    if (detail.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String) reason = r.GetString();
                    if (detail.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString();
                }
            }
        }
        catch (JsonException)
        {
            message = string.IsNullOrWhiteSpace(body) ? null : body.Trim();
        }
        if (string.IsNullOrWhiteSpace(reason))
            reason = status switch
            {
                HttpStatusCode.Unauthorized => EngineStorageRefusal.Unauthorized,
                HttpStatusCode.NotFound => EngineStorageRefusal.WrapperTooOld,
                _ => EngineStorageRefusal.HttpPrefix + (int)status,
            };
        return new EngineStorageRefusal(reason!, message);
    }

    private static T? Parse<T>(string body) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(body, JsonOpts); }
        catch (JsonException) { return null; }
    }

    private void OnInstanceReady()
    {
        lock (_gate) _trashBytesBeforeRestart = _inventory?.trash_bytes;
        Raise();
    }

    private void Raise() => Changed?.Invoke();

    public void Dispose() => _instance.OnInstanceReady -= OnInstanceReady;
}
