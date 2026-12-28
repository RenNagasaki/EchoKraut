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

    private readonly IEchokrauTtsEngineStorageService _storage;
    private readonly E2eUiDriver _ui;
    private readonly E2eEngineStorageUi _window;
    private readonly Func<CancellationToken, Task<EchokrauTtsHealthResponse?>> _health;

    /// <param name="health"><c>/health</c> of the configured EchokrauTTS, null when it does not answer.</param>
    public E2eEngineUninstallPart(IEchokrauTtsEngineStorageService storage, Configuration config, E2eUiDriver ui,
        Func<CancellationToken, Task<EchokrauTtsHealthResponse?>> health, TimeSpan? loadWait = null,
        TimeSpan? uninstallWait = null, TimeSpan? poll = null)
    {
        _storage = storage;
        _ui = ui;
        _window = new E2eEngineStorageUi(storage, config, ui, loadWait, uninstallWait, poll);
        _health = health;
    }

    /// <summary>First load, the uninstall with its reload, the refused second request with its reload, UI slack.</summary>
    public TimeSpan Timeout => _window.LoadWait * 2 + _window.UninstallWait + _ui.Wait * 4 + TimeSpan.FromMinutes(1);

    /// <summary>One load of the window part, its waits and UI slack.</summary>
    public TimeSpan WindowTimeout => InventoryTimeout + _ui.Wait * 6 + TimeSpan.FromMinutes(1);

    /// <summary>One <see cref="InventoryAsync"/>.</summary>
    public TimeSpan InventoryTimeout => _window.LoadWait;

    /// <param name="passedEngines">Ids of the engines that passed in this run (only those may be removed).</param>
    public async Task<SelfTestResult> RunAsync(E2eContext ctx, IReadOnlyCollection<string> passedEngines, CancellationToken ct) =>
        ctx.State.Marks.GetValueOrDefault(RemovedMark) is { } removed
            ? SelfTestResult.Skip($"Interrupted by a reload after the uninstall of {removed} was confirmed (mark {RemovedMark}); no second engine is removed.")
            : await _window.WithWindowAsync(ctx, PartId, () => RemoveAsync(ctx, passedEngines, ct), ct).ConfigureAwait(false);

    /// <param name="passedEngines">Ids of the engines that passed in this run (one of them shows that the window applied the list).</param>
    public Task<SelfTestResult> RunWindowAsync(E2eContext ctx, IReadOnlyCollection<string> passedEngines, CancellationToken ct) =>
        _window.WithWindowAsync(ctx, WindowPartId, () => JudgeWindowAsync(passedEngines, ct), ct);

    /// <summary>A fresh engine list without the window; the problem says why there is none.</summary>
    public async Task<(EchokrauTtsEnginesResponse? Inventory, SelfTestResult? Problem)> InventoryAsync(CancellationToken ct)
    {
        var problem = await _window.LoadAsync(ct).ConfigureAwait(false) ?? _window.NotLoaded();
        return problem == null ? (_storage.Inventory!, null) : (null, problem);
    }

    private async Task<SelfTestResult> JudgeWindowAsync(IReadOnlyCollection<string> passedEngines, CancellationToken ct)
    {
        if (_storage.State == EngineStorageState.Unsupported)
        {
            var hint = EngineStorageView.StatusHint(EngineStorageState.Unsupported, null);
            var hintProblem = await _window.WaitForNoProblemAsync(async () =>
                E2eUiChecks.HintProblem((await _ui.StateAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false))?.Texts ?? [], hint), ct)
                .ConfigureAwait(false);
            return hintProblem == null
                ? SelfTestResult.Pass($"Wrapper without the engines feature; the window shows '{hint}'.")
                : SelfTestResult.Fail(hintProblem);
        }
        if (_window.NotLoaded() is { } notLoaded) return notLoaded;

        var inventory = _storage.Inventory!;
        if (inventory.engines.FirstOrDefault(r => r.active) is not { } active) return NoActiveEngine(inventory);
        // A window that has not applied the list yet dims every row, so the active one alone proves nothing.
        if (E2eEngineUninstallChecks.RemovableOther(passedEngines, inventory) is not { } other)
            return SelfTestResult.Skip($"No other removable engine passed in this run, a dimmed row of {active.id} would prove nothing.");
        if (await _window.WaitForRowEnabledAsync(other.id, ct).ConfigureAwait(false) is { } rowError) return SelfTestResult.Fail(rowError);

        var rowProblem = await _window.WaitForNoProblemAsync(async () => E2eEngineUninstallChecks.ActiveRowProblem(active.id, other.id,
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
        if (_window.NotLoaded() is { } notLoaded) return notLoaded;

        var backendBefore = (await _health(ct).ConfigureAwait(false))?.backend;
        var inventory = _storage.Inventory!;
        if (E2eEngineUninstallChecks.Candidate(passedEngines, inventory) is not { } candidate)
            return SelfTestResult.Skip(E2eEngineUninstallChecks.NoCandidate(passedEngines, inventory));
        if (inventory.engines.FirstOrDefault(r => r.active) is not { } activeBefore)
            return NoActiveEngine(inventory);
        var id = candidate.id;
        ctx.Progress($"{PartId}: removing {id} ({E2eEngineUninstallChecks.Bytes(candidate)} bytes), active {activeBefore.id}");

        var uninstallError = await _window.UninstallAsync(id, () =>
        {
            ctx.State.Marks[RemovedMark] = id;
            ctx.Save();
        }, ct).ConfigureAwait(false);
        if (uninstallError != null) return SelfTestResult.Fail(uninstallError);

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
}
