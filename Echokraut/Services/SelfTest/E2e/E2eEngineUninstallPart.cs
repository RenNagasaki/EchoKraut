using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// The parts of stage <c>engine</c> that work on the engine storage window, on the E2E root only.
/// <c>engine-storage-window</c>: the active engine's row is dimmed, says why and opens no popup; with a wrapper without
/// the <c>engines</c> feature the window shows the hint instead.
/// <c>engine-uninstall</c> (plan 2026-12-07-engine-uninstall, T3): removes the smallest passed, non-active engine through
/// the window (Backend tab button, row Remove, popup confirm), judges answer and reloaded list
/// (<see cref="E2eEngineUninstallChecks"/>), then asks the service to remove the active engine, which the wrapper must
/// refuse. Unsupported or unmanaged wrappers are skipped, never passed.
/// </summary>
public sealed class E2eEngineUninstallPart
{
    public const string PartId = "engine-uninstall";
    public const string WindowPartId = "engine-storage-window";

    /// <summary>Id of the engine this run asked to remove, saved before the confirm: a self-reload never removes a second one.</summary>
    public const string RemovedMark = "engine-uninstalled";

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

    /// <summary>One load of the window part, its waits and UI slack.</summary>
    public TimeSpan WindowTimeout => InventoryTimeout + _ui.Wait * 6 + TimeSpan.FromMinutes(1);

    /// <summary>One <see cref="InventoryAsync"/>.</summary>
    public TimeSpan InventoryTimeout => _loadWait;

    /// <param name="passedEngines">Ids of the engines that passed in this run (only those may be removed).</param>
    public async Task<SelfTestResult> RunAsync(E2eContext ctx, IReadOnlyCollection<string> passedEngines, CancellationToken ct) =>
        ctx.State.Marks.GetValueOrDefault(RemovedMark) is { } removed
            ? SelfTestResult.Skip($"Interrupted by a reload after the uninstall of {removed} was confirmed (mark {RemovedMark}); no second engine is removed.")
            : await WithWindowAsync(ctx, PartId, () => RemoveAsync(ctx, passedEngines, ct), ct).ConfigureAwait(false);

    /// <param name="passedEngines">Ids of the engines that passed in this run (one of them shows that the window applied the list).</param>
    public Task<SelfTestResult> RunWindowAsync(E2eContext ctx, IReadOnlyCollection<string> passedEngines, CancellationToken ct) =>
        WithWindowAsync(ctx, WindowPartId, () => JudgeWindowAsync(passedEngines, ct), ct);

    /// <summary>A fresh engine list without the window; the problem says why there is none.</summary>
    public async Task<(EchokrauTtsEnginesResponse? Inventory, SelfTestResult? Problem)> InventoryAsync(CancellationToken ct)
    {
        var problem = await LoadAsync(ct).ConfigureAwait(false) ?? NotLoaded();
        return problem == null ? (_storage.Inventory!, null) : (null, problem);
    }

    /// <summary>
    /// Root guard, Engine tab, storage window and one list load, then <paramref name="run"/>; popup and window are closed
    /// afterwards.
    /// </summary>
    private async Task<SelfTestResult> WithWindowAsync(E2eContext ctx, string part, Func<Task<SelfTestResult>> run, CancellationToken ct)
    {
        var ek = _config.EchokrauTts;
        if (E2eEngineUninstallChecks.RootProblem(ctx.State.ConfigIsE2e, ek.InstanceType, _config.TtsInstallRoot,
                ctx.Request.InstallRoot) is { } rootProblem)
            return SelfTestResult.Skip(rootProblem);

        // The "Engines and disk space..." button sits in the start/stop row, outside the Advanced fold.
        var opened = await _tab.OpenAsync(expand: false, ct).ConfigureAwait(false);
        if (opened.Error != null) return SelfTestResult.Fail($"Backend tab: {opened.Error}");
        try
        {
            if (await OpenStorageAsync(ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
            // The window started its own refresh; this one ends with a fresh list whichever finishes last.
            if (await LoadAsync(ct).ConfigureAwait(false) is { } loadError) return loadError;
            ctx.Progress($"{part}: engine list {_storage.State}");
            return await run().ConfigureAwait(false);
        }
        finally
        {
            if (await _ui.StateAsync(OwnedWindowIds.EngineStorageConfirm).ConfigureAwait(false) is { IsOpen: true })
                await _ui.CloseAsync(OwnedWindowIds.EngineStorageConfirm, CancellationToken.None).ConfigureAwait(false);
            if (await _ui.StateAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false) is { IsOpen: true })
                await _ui.CloseAsync(OwnedWindowIds.EngineStorage, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>The storage window through the Engine tab's button; null once it is open.</summary>
    private async Task<string?> OpenStorageAsync(CancellationToken ct)
    {
        if (await _ui.StepAsync(OwnedWindowIds.Config, OwnedWindowActions.EngineStorageOpen, ct).ConfigureAwait(false) is { } error)
            return $"{OwnedWindowActions.EngineStorageOpen}: {error}";
        return await _ui.WaitForAsync(OwnedWindowIds.EngineStorage, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false) == null
            ? $"{OwnedWindowIds.EngineStorage} did not open within {_ui.Wait.TotalSeconds:0} s."
            : null;
    }

    /// <summary>Refreshes the list and waits until it has an answer; null when it has one (<see cref="NotLoaded"/> judges it).</summary>
    private async Task<SelfTestResult?> LoadAsync(CancellationToken ct)
    {
        await _storage.RefreshAsync().ConfigureAwait(false);
        return await WaitAsync(() => _storage.State is not (EngineStorageState.Idle or EngineStorageState.Loading), _loadWait, ct)
            .ConfigureAwait(false)
            ? null
            : SelfTestResult.Fail($"Engine list still {_storage.State} after {_loadWait.TotalSeconds:0} s.");
    }

    /// <summary>Why the answer has no manageable engine list; null when it is loaded.</summary>
    private SelfTestResult? NotLoaded() => _storage.State switch
    {
        EngineStorageState.Loaded => null,
        EngineStorageState.Unsupported => SelfTestResult.Skip("The wrapper has no engines feature (older than the uninstall release)."),
        EngineStorageState.NotManaged => SelfTestResult.Skip("The wrapper does not manage its install (managed: false), nothing is removable."),
        _ => SelfTestResult.Fail($"Engine list {_storage.State}: {_storage.LastRefusal?.Reason} {_storage.LastRefusal?.Message}"),
    };

    private async Task<SelfTestResult> JudgeWindowAsync(IReadOnlyCollection<string> passedEngines, CancellationToken ct)
    {
        if (_storage.State == EngineStorageState.Unsupported)
        {
            var hint = EngineStorageView.StatusHint(EngineStorageState.Unsupported, null);
            var hintProblem = await WaitForNoProblemAsync(async () =>
                E2eUiChecks.HintProblem((await _ui.StateAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false))?.Texts ?? [], hint), ct)
                .ConfigureAwait(false);
            return hintProblem == null
                ? SelfTestResult.Pass($"Wrapper without the engines feature; the window shows '{hint}'.")
                : SelfTestResult.Fail(hintProblem);
        }
        if (NotLoaded() is { } notLoaded) return notLoaded;

        var inventory = _storage.Inventory!;
        if (inventory.engines.FirstOrDefault(r => r.active) is not { } active) return NoActiveEngine(inventory);
        // A window that has not applied the list yet dims every row, so the active one alone proves nothing.
        if (E2eEngineUninstallChecks.RemovableOther(passedEngines, inventory) is not { } other)
            return SelfTestResult.Skip($"No other removable engine passed in this run, a dimmed row of {active.id} would prove nothing.");
        if (await WaitForRowEnabledAsync(other.id, ct).ConfigureAwait(false) is { } rowError) return SelfTestResult.Fail(rowError);

        var rowProblem = await WaitForNoProblemAsync(async () => E2eEngineUninstallChecks.ActiveRowProblem(active.id, other.id,
            await _ui.StateAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false),
            await _ui.ControlsAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false)), ct).ConfigureAwait(false);
        if (rowProblem != null) return SelfTestResult.Fail(rowProblem);

        if (await _ui.StepAsync(OwnedWindowIds.EngineStorage, OwnedWindowActions.EngineRemove(active.id), ct).ConfigureAwait(false) is { } stepError)
            return SelfTestResult.Fail($"{OwnedWindowActions.EngineRemove(active.id)}: {stepError}");
        var popup = await _ui.StateAsync(OwnedWindowIds.EngineStorageConfirm).ConfigureAwait(false);
        return E2eEngineUninstallChecks.ActiveRemoveProblem(active.id, popup is { IsOpen: true }, _storage.Busy) is { } removeProblem
            ? SelfTestResult.Fail(removeProblem)
            : SelfTestResult.Pass($"Active {active.id}: Remove dimmed, reason shown, a click opens no popup ({other.id} is removable).");
    }

    private static SelfTestResult NoActiveEngine(EchokrauTtsEnginesResponse inventory) =>
        SelfTestResult.Fail($"No active engine in the list (active: {inventory.active}).");

    private async Task<SelfTestResult> RemoveAsync(E2eContext ctx, IReadOnlyCollection<string> passedEngines, CancellationToken ct)
    {
        if (NotLoaded() is { } notLoaded) return notLoaded;

        var backendBefore = (await _health(ct).ConfigureAwait(false))?.backend;
        var inventory = _storage.Inventory!;
        if (E2eEngineUninstallChecks.Candidate(passedEngines, inventory) is not { } candidate)
            return SelfTestResult.Skip(E2eEngineUninstallChecks.NoCandidate(passedEngines, inventory));
        if (inventory.engines.FirstOrDefault(r => r.active) is not { } activeBefore)
            return NoActiveEngine(inventory);
        var id = candidate.id;
        ctx.Progress($"{PartId}: removing {id} ({E2eEngineUninstallChecks.Bytes(candidate)} bytes), active {activeBefore.id}");

        if (await ClickRemoveAsync(id, ct).ConfigureAwait(false) is { } clickError) return SelfTestResult.Fail(clickError);
        var resultBefore = _storage.LastResult;
        var refusalBefore = _storage.LastRefusal;
        ctx.State.Marks[RemovedMark] = id;
        ctx.Save();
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
        if (await WaitForRowEnabledAsync(id, ct).ConfigureAwait(false) is { } rowError) return rowError;
        if (await _ui.StepAsync(OwnedWindowIds.EngineStorage, OwnedWindowActions.EngineRemove(id), ct).ConfigureAwait(false) is { } error)
            return $"{OwnedWindowActions.EngineRemove(id)}: {error}";
        return await _ui.WaitForAsync(OwnedWindowIds.EngineStorageConfirm, w => w.IsOpen, _ui.Wait, ct).ConfigureAwait(false) == null
            ? $"Remove of {id} opened no confirm popup within {_ui.Wait.TotalSeconds:0} s."
            : null;
    }

    /// <summary>Waits until the window shows the row's Remove button enabled; null when it does.</summary>
    private async Task<string?> WaitForRowEnabledAsync(string id, CancellationToken ct) =>
        await WaitAsync(async () => E2eEngineUninstallChecks.RowEnabled(
            await _ui.ControlsAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false), id) == true, _ui.Wait, ct).ConfigureAwait(false)
            ? null
            : $"{OwnedWindowIds.EngineStorage} does not show {OwnedWindowActions.EngineRowControl(id)} enabled within {_ui.Wait.TotalSeconds:0} s.";

    /// <summary>Polls <paramref name="problem"/> until it is null; the last one when the UI wait ran out.</summary>
    private async Task<string?> WaitForNoProblemAsync(Func<Task<string?>> problem, CancellationToken ct)
    {
        string? last = null;
        await WaitAsync(async () => (last = await problem().ConfigureAwait(false)) == null, _ui.Wait, ct).ConfigureAwait(false);
        return last;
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
