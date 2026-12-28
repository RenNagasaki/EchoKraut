using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// The engine storage parts after the switch back to the active engine: <c>engine-storage-window</c>,
/// <c>engine-uninstall</c> (both <see cref="E2eEngineUninstallPart"/>) and <c>engine-reinstall</c>, which switches to the
/// removed engine and back, then <c>engine-storage-locked</c> (<see cref="E2eEngineLockedPart"/>). Their ids have no <c>engine:</c> prefix on purpose: <see cref="IsPassedEngine"/> would count
/// them as engines.
/// </summary>
public sealed partial class EngineStage
{
    public const string ReinstallPart = "engine-reinstall";

    /// <summary>Id of the removed engine, saved right before it is switched on again: a reload may leave it half installed.</summary>
    internal const string ReinstallStartedMark = "engine-reinstall-started";

    /// <summary>The window part, the uninstall, the reinstall and the locked part, each of the last two with its switch back.</summary>
    private TimeSpan UninstallTimeout =>
        _uninstall == null ? TimeSpan.Zero
            : _uninstall.WindowTimeout + _uninstall.Timeout + ReinstallTimeout(_uninstall) + PerEngine
              + (_locked == null ? TimeSpan.Zero : _locked.Timeout + PerEngine);

    /// <summary>One engine and the list before and after it.</summary>
    private TimeSpan ReinstallTimeout(E2eEngineUninstallPart uninstall) => PerEngine + uninstall.InventoryTimeout * 2;

    /// <param name="switchBackError">What <see cref="SwitchBackAsync"/> returned; no part runs after a failed switch.</param>
    /// <returns>The switch back error that holds now: the given one, or that of a later switch back.</returns>
    private async Task<string?> RunStoragePartsAsync(E2eContext ctx, List<(string Id, SelfTestOutcome Outcome)> outcomes,
        string? switchBackError, CancellationToken ct)
    {
        if (_uninstall is not { } uninstall) return switchBackError;
        var passed = PassedEngines(ctx.State);
        var blocker = switchBackError != null ? $"Not run: {switchBackError}."
            : passed.Count == 0 ? "No engine passed in this run."
            : null;
        await RunPartAsync(ctx, outcomes, E2eEngineUninstallPart.WindowPartId, blocker,
            c => WithTimeoutAsync(c2 => uninstall.RunWindowAsync(ctx, passed, c2), uninstall.WindowTimeout, c), ct).ConfigureAwait(false);
        var removed = await RunPartAsync(ctx, outcomes, E2eEngineUninstallPart.PartId, blocker,
            c => WithTimeoutAsync(c2 => uninstall.RunAsync(ctx, passed, c2), uninstall.Timeout, c), ct).ConfigureAwait(false);
        var reinstalled = await RunPartAsync(ctx, outcomes, ReinstallPart, blocker ?? ReinstallBlocker(ctx.State, removed),
            c => WithTimeoutAsync(c2 => ReinstallAsync(ctx, uninstall, c2), ReinstallTimeout(uninstall), c), ct).ConfigureAwait(false);
        var back = switchBackError ?? await SwitchBackAsync(ctx, ct).ConfigureAwait(false);
        if (_locked is not { } locked) return back;

        var lockedBlocker = back != null ? $"Not run: {back}."
            : reinstalled != SelfTestOutcome.Pass ? $"needs a reinstalled engine ({ReinstallPart}: {E2eLogFormat.Kind(reinstalled)})"
            : locked.HostBlocker;
        await RunPartAsync(ctx, outcomes, E2eEngineLockedPart.PartId, lockedBlocker,
            c => WithTimeoutAsync(c2 => locked.RunAsync(ctx, c2), locked.Timeout, c), ct).ConfigureAwait(false);
        return back ?? await SwitchBackAsync(ctx, ct).ConfigureAwait(false);
    }

    private static async Task<SelfTestResult> WithTimeoutAsync(Func<CancellationToken, Task<SelfTestResult>> run, TimeSpan timeout,
        CancellationToken ct) => (await SelfTestRunner.RunWithTimeoutAsync(run, timeout, ct).ConfigureAwait(false)).Result;

    /// <summary>
    /// Why the reinstall cannot run; null after a passed uninstall and after one a reload cut off (skipped, but the mark
    /// names the engine).
    /// </summary>
    private string? ReinstallBlocker(E2eState state, SelfTestOutcome uninstall)
    {
        if (uninstall == SelfTestOutcome.Fail || !state.Marks.ContainsKey(E2eEngineUninstallPart.RemovedMark))
            return $"needs a removed engine ({E2eEngineUninstallPart.PartId}: {E2eLogFormat.Kind(uninstall)})";
        return LowSystemDrive();
    }

    /// <summary>The removed engine switched on again: installed by the start, speaks, and the list has it installed and active.</summary>
    private async Task<SelfTestResult> ReinstallAsync(E2eContext ctx, E2eEngineUninstallPart uninstall, CancellationToken ct)
    {
        var id = ctx.State.Marks[E2eEngineUninstallPart.RemovedMark];
        if (!ctx.State.Marks.ContainsKey(ReinstallStartedMark))
        {
            var before = await uninstall.InventoryAsync(ct).ConfigureAwait(false);
            if (before.Problem != null) return before.Problem;
            if (E2eEngineUninstallChecks.NotRemovedReason(id, before.Inventory!) is { } reason) return SelfTestResult.Skip(reason);
            ctx.State.Marks[ReinstallStartedMark] = id;
        }
        ctx.State.Marks.Remove(ActiveEngineMark);
        ctx.Save();

        ctx.Progress($"{ReinstallPart}: switching to the removed engine {id}");
        if (await ActivateAsync(ctx, id, ct).ConfigureAwait(false) is { } error) return SelfTestResult.Fail(error);
        if (await _wait.WaitForVoicesAsync(_voicesWait, ct).ConfigureAwait(false) == 0)
            return SelfTestResult.Fail($"{id}: no enabled voice within {_voicesWait.TotalSeconds:0} s after the reinstall.");
        var generation = await SelfTestRunner.RunCheckAsync(_generation!, ct).ConfigureAwait(false);
        var pipeline = await SelfTestRunner.RunCheckAsync(_pipeline!, ct).ConfigureAwait(false);

        var problems = new[] { generation, pipeline }.Where(c => c.Outcome != SelfTestOutcome.Pass)
            .Select(c => $"{c.Id} did not pass").ToList();
        var after = await uninstall.InventoryAsync(ct).ConfigureAwait(false);
        if ((after.Problem?.Detail ?? E2eEngineUninstallChecks.ReinstalledProblem(id, after.Inventory!)) is { } listProblem)
            problems.Add(listProblem);
        return FromProblems(problems, $"{id} installed again: {ChecksDetail(generation, pipeline)}");
    }

    /// <summary>Ids of the <c>engine:*</c> parts that passed, in report order.</summary>
    internal static IReadOnlyList<string> PassedEngines(E2eState state) =>
        state.StageResults.Where(r => IsPassedEngine(r.Id, r.Outcome)).Select(r => r.Id.Substring(PartPrefix.Length)).ToList();
}
