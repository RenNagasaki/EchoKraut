using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>engine-uninstall</c> (<see cref="E2eEngineUninstallPart"/>) after the switch back to the active engine. Its id
/// has no <c>engine:</c> prefix on purpose: <see cref="IsPassedEngine"/> would count it as an engine.
/// </summary>
public sealed partial class EngineStage
{
    private TimeSpan UninstallTimeout => _uninstall?.Timeout ?? TimeSpan.Zero;

    /// <param name="switchBackError">What <see cref="SwitchBackAsync"/> returned; the part never runs after a failed switch.</param>
    private async Task<(string Id, SelfTestOutcome Outcome)?> RunUninstallAsync(E2eContext ctx, string? switchBackError,
        CancellationToken ct)
    {
        if (_uninstall == null) return null;
        const string part = E2eEngineUninstallPart.PartId;
        // A self-reload restarts the stage: never remove a second engine.
        if (ctx.State.ResultOf(part) is { } done) return (part, done.Outcome);

        SelfTestResult result;
        long ms = 0;
        var passed = PassedEngines(ctx.State);
        if (switchBackError != null) result = SelfTestResult.Skip($"Not run: {switchBackError}.");
        else if (passed.Count == 0) result = SelfTestResult.Skip("No engine passed in this run.");
        else
        {
            (result, ms) = await SelfTestRunner.RunWithTimeoutAsync(c => _uninstall.RunAsync(ctx, passed, c), _uninstall.Timeout, ct)
                .ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        ctx.ReportPart(new E2eStageReport(part, result.Outcome, result.Detail, ms));
        return (part, result.Outcome);
    }

    /// <summary>Ids of the <c>engine:*</c> parts that passed, in report order.</summary>
    internal static IReadOnlyList<string> PassedEngines(E2eState state) =>
        state.StageResults.Where(r => IsPassedEngine(r.Id, r.Outcome)).Select(r => r.Id.Substring(PartPrefix.Length)).ToList();
}
