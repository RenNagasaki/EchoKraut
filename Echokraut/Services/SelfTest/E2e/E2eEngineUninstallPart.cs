using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// Part <c>engine-uninstall</c> of stage <c>engine</c> (plan 2026-12-07-engine-uninstall, T3): on the E2E root only,
/// removes the smallest passed, non-active engine through the engine storage window (Backend tab button, row Remove,
/// popup confirm), judges answer and reloaded list (<see cref="E2eEngineUninstallChecks"/>), then asks the service to
/// remove the active engine, which the wrapper must refuse. Unsupported or unmanaged wrappers are skipped, never passed.
/// </summary>
public sealed class E2eEngineUninstallPart
{
    public const string PartId = "engine-uninstall";

    /// <summary>One list load: <c>/health</c> plus <c>GET /engines</c>, which walks every model and venv tree.</summary>
    internal static readonly TimeSpan LoadWait = EchokrauTtsEngineStorageService.HealthTimeout
        + EchokrauTtsEngineStorageService.InventoryTimeout + TimeSpan.FromSeconds(30);

    private readonly IEchokrauTtsEngineStorageService _storage;
    private readonly Configuration _config;
    private readonly E2eUiDriver _ui;
    private readonly E2eBackendTab _tab;
    private readonly Func<CancellationToken, Task<EchokrauTtsHealthResponse?>> _health;
    private readonly TimeSpan _loadWait;
    private readonly TimeSpan _uninstallWait;
    private readonly TimeSpan _poll;

    /// <param name="health"><c>/health</c> of the configured EchokrauTTS, null when it does not answer.</param>
    public E2eEngineUninstallPart(IEchokrauTtsEngineStorageService storage, Configuration config, E2eUiDriver ui,
        Func<CancellationToken, Task<EchokrauTtsHealthResponse?>> health, TimeSpan? loadWait = null,
        TimeSpan? uninstallWait = null, TimeSpan? poll = null)
    {
        _storage = storage;
        _config = config;
        _ui = ui;
        _tab = new E2eBackendTab(ui, config);
        _health = health;
        _loadWait = loadWait ?? LoadWait;
        _uninstallWait = uninstallWait ?? EchokrauTtsEngineStorageService.UninstallTimeout + LoadWait;
        _poll = poll ?? TimeSpan.FromMilliseconds(250);
    }

    /// <summary>First load, the uninstall with its reload, the refused second request with its reload, UI slack.</summary>
    public TimeSpan Timeout => _loadWait * 2 + _uninstallWait + _ui.Wait * 4 + TimeSpan.FromMinutes(1);

    /// <param name="passedEngines">Ids of the engines that passed in this run (only those may be removed).</param>
    public async Task<SelfTestResult> RunAsync(E2eContext ctx, IReadOnlyCollection<string> passedEngines, CancellationToken ct)
    {
        var ek = _config.EchokrauTts;
        if (E2eEngineUninstallChecks.RootProblem(ctx.State.ConfigIsE2e, ek.InstanceType, _config.TtsInstallRoot,
                ctx.Request.InstallRoot) is { } rootProblem)
            return SelfTestResult.Skip(rootProblem);

        var backendBefore = (await _health(ct).ConfigureAwait(false))?.backend;
        // The "Engines and disk space..." button sits in the start/stop row, outside the Advanced fold.
        var opened = await _tab.OpenAsync(expand: false, ct).ConfigureAwait(false);
        if (opened.Error != null) return SelfTestResult.Fail($"Backend tab: {opened.Error}");
        try
        {
            return await RemoveAsync(ctx, passedEngines, backendBefore, ct).ConfigureAwait(false);
        }
        finally
        {
            if (await _ui.StateAsync(OwnedWindowIds.EngineStorageConfirm).ConfigureAwait(false) is { IsOpen: true })
                await _ui.CloseAsync(OwnedWindowIds.EngineStorageConfirm, CancellationToken.None).ConfigureAwait(false);
            if (await _ui.StateAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false) is { IsOpen: true })
                await _ui.CloseAsync(OwnedWindowIds.EngineStorage, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task<SelfTestResult> RemoveAsync(E2eContext ctx, IReadOnlyCollection<string> passedEngines, string? backendBefore,
        CancellationToken ct)
    {
        if (await _ui.StepAsync(OwnedWindowIds.Config, OwnedWindowActions.EngineStorageOpen, ct).ConfigureAwait(false) is { } openError)
            return SelfTestResult.Fail($"{OwnedWindowActions.EngineStorageOpen}: {openError}");
        if (await _ui.WaitForAsync(OwnedWindowIds.EngineStorage, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false) == null)
            return SelfTestResult.Fail($"{OwnedWindowIds.EngineStorage} did not open within {_ui.Wait.TotalSeconds:0} s.");

        // The window started its own refresh; this one ends with a fresh list whichever finishes last.
        await _storage.RefreshAsync().ConfigureAwait(false);
        if (!await WaitAsync(() => _storage.State is not (EngineStorageState.Idle or EngineStorageState.Loading), _loadWait, ct)
                .ConfigureAwait(false))
            return SelfTestResult.Fail($"Engine list still {_storage.State} after {_loadWait.TotalSeconds:0} s.");
        ctx.Progress($"{PartId}: engine list {_storage.State}");
        switch (_storage.State)
        {
            case EngineStorageState.Unsupported:
                return SelfTestResult.Skip("The wrapper has no engines feature (older than the uninstall release).");
            case EngineStorageState.NotManaged:
                return SelfTestResult.Skip("The wrapper does not manage its install (managed: false), nothing is removable.");
            case not EngineStorageState.Loaded:
                return SelfTestResult.Fail($"Engine list {_storage.State}: {_storage.LastRefusal?.Reason} {_storage.LastRefusal?.Message}");
        }

        var inventory = _storage.Inventory!;
        if (E2eEngineUninstallChecks.Candidate(passedEngines, inventory) is not { } candidate)
            return SelfTestResult.Skip(E2eEngineUninstallChecks.NoCandidate(passedEngines, inventory));
        if (inventory.engines.FirstOrDefault(r => r.active) is not { } activeBefore)
            return SelfTestResult.Fail($"No active engine in the list (active: {inventory.active}).");
        var id = candidate.id;
        ctx.Progress($"{PartId}: removing {id} ({E2eEngineUninstallChecks.Bytes(candidate)} bytes), active {activeBefore.id}");

        if (await ClickRemoveAsync(id, ct).ConfigureAwait(false) is { } clickError) return SelfTestResult.Fail(clickError);
        var resultBefore = _storage.LastResult;
        var refusalBefore = _storage.LastRefusal;
        if (await _ui.StepAsync(OwnedWindowIds.EngineStorage, OwnedWindowActions.EngineConfirm, ct).ConfigureAwait(false) is { } confirmError)
            return SelfTestResult.Fail($"{OwnedWindowActions.EngineConfirm}: {confirmError}");
        if (!await WaitAsync(() => !_storage.Busy
                                   && ((_storage.LastResult is { } r && !ReferenceEquals(r, resultBefore))
                                       || (_storage.LastRefusal is { } f && !ReferenceEquals(f, refusalBefore))),
                _uninstallWait, ct).ConfigureAwait(false))
            return SelfTestResult.Fail($"No answer to the uninstall of {id} within {_uninstallWait.TotalMinutes:0} min.");

        var result = _storage.LastResult;
        var verdict = E2eEngineUninstallChecks.Judge(id, result, _storage.LastRefusal, _storage.Inventory, activeBefore);
        var problems = verdict.Problems.ToList();
        ctx.Progress($"{PartId}: {id} {result?.status ?? _storage.LastRefusal?.Reason}, freed {result?.freed_bytes ?? 0} bytes");

        // Only now: this request overwrites LastResult and LastRefusal of the one judged above.
        var sent = await _storage.UninstallAsync(activeBefore.id).ConfigureAwait(false);
        if (E2eEngineUninstallChecks.ActiveRefusalProblem(activeBefore.id, sent, _storage.LastResult, _storage.LastRefusal) is { } active)
            problems.Add(active);
        if (E2eEngineUninstallChecks.HealthProblem(backendBefore, (await _health(ct).ConfigureAwait(false))?.backend) is { } health)
            problems.Add(health);

        var detail = E2eEngineUninstallChecks.Detail(id, result, verdict.Notes);
        return problems.Count == 0 ? SelfTestResult.Pass(detail + ".") : SelfTestResult.Fail($"{string.Join("; ", problems)} | {detail}");
    }

    /// <summary>The row's Remove button once the window shows it enabled, then the popup open; null on success.</summary>
    private async Task<string?> ClickRemoveAsync(string id, CancellationToken ct)
    {
        var control = OwnedWindowActions.EngineRowControl(id);
        if (!await WaitAsync(async () => (await _ui.ControlsAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false))
                    .Any(c => c.Name == control && c.Value == 1), _ui.Wait, ct).ConfigureAwait(false))
            return $"{OwnedWindowIds.EngineStorage} does not show {control} enabled within {_ui.Wait.TotalSeconds:0} s.";
        if (await _ui.StepAsync(OwnedWindowIds.EngineStorage, OwnedWindowActions.EngineRemove(id), ct).ConfigureAwait(false) is { } error)
            return $"{OwnedWindowActions.EngineRemove(id)}: {error}";
        return await _ui.WaitForAsync(OwnedWindowIds.EngineStorageConfirm, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false) == null
            ? $"Remove of {id} opened no confirm popup within {_ui.Wait.TotalSeconds:0} s."
            : null;
    }

    private Task<bool> WaitAsync(Func<bool> condition, TimeSpan wait, CancellationToken ct) =>
        WaitAsync(() => Task.FromResult(condition()), wait, ct);

    private async Task<bool> WaitAsync(Func<Task<bool>> condition, TimeSpan wait, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + wait;
        while (!await condition().ConfigureAwait(false))
        {
            if (DateTime.UtcNow >= deadline) return false;
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
        return true;
    }
}
