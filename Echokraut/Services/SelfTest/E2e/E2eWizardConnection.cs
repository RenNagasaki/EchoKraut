using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Localization;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>The wizard's "Test connection" as a user presses it (stage <c>first-time</c> on a host without local hosting, part <c>ui:wizard</c>).</summary>
public static class E2eWizardConnection
{
    /// <summary>
    /// Presses "Test connection" in the open wizard and waits for the result label; null when it reads "Connection
    /// successful" and Next is unlocked, else why not. <paramref name="seen"/> gets the window state the result was read from.
    /// </summary>
    public static async Task<string?> TestAsync(E2eUiDriver ui, IFirstTimeWizardController wizard, Action<OwnedWindowState>? seen,
        CancellationToken ct)
    {
        if (await ui.StepAsync(OwnedWindowIds.FirstTime, "test-connection", ct).ConfigureAwait(false) is { } error) return error;
        var success = Loc.S("Connection successful");
        var errorPrefix = string.Format(Loc.S("Error: {0}"), "");
        var wait = ui.Wait * 1.5;
        var state = await ui.WaitForAsync(OwnedWindowIds.FirstTime,
            w => !wizard.RemoteTestRunning && (w.Shows(success) || w.Texts.Any(t => t.Text.StartsWith(errorPrefix, StringComparison.Ordinal))),
            wait, ct).ConfigureAwait(false);
        if (state == null) return $"no test result within {wait.TotalSeconds:0} s";
        seen?.Invoke(state);
        if (!state.Shows(success))
            return "test connection: " + (state.Texts.FirstOrDefault(t => t.Text.StartsWith(errorPrefix, StringComparison.Ordinal))?.Text ?? "?");
        return wizard.CanAdvance ? null : "test succeeded but Next stays locked";
    }
}
