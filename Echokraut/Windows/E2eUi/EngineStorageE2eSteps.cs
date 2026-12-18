using System;
using System.Collections.Generic;
using System.Linq;
using Echokraut.Services;

namespace Echokraut.Windows.E2eUi;

/// <summary>
/// The engine storage window's E2E steps: <c>refresh</c> as the only sweep step (it only reads from the wrapper) and the
/// clicks with a side effect as actions (<see cref="OwnedWindowActions"/>), each routed to the handler its button uses.
/// </summary>
internal static class EngineStorageE2eSteps
{
    public const string RefreshStep = "refresh";

    /// <param name="rowIds">Engine ids of the rows the window shows now; a remove for any other id is refused.</param>
    /// <param name="remove">The Remove click of that row (re-checks removability itself, like the button).</param>
    /// <param name="confirm">The confirm click of the open popup; false when none is open.</param>
    /// <param name="restart">The restart click; false when it refused.</param>
    public static E2eSweepSteps Add(E2eSweepSteps steps, IReadOnlyCollection<string> rowIds, Action<string> remove,
        Func<bool> confirm, Action refresh, Func<bool> restart)
    {
        return steps
            .Add(RefreshStep, refresh)
            .Action(OwnedWindowActions.EngineRefresh, refresh)
            .GuardedAction(OwnedWindowActions.EngineConfirm, confirm)
            .GuardedAction(OwnedWindowActions.EngineRestart, restart)
            .GuardedCommand(OwnedWindowActions.EngineRemovePrefix, id =>
            {
                if (!rowIds.Contains(id, StringComparer.Ordinal)) return false;
                remove(id);
                return true;
            });
    }
}
