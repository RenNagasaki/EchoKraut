using System;
using System.Threading.Tasks;
using Echokraut.Enums;

namespace Echokraut.Services;

/// <summary>Result of the wizard's remote connection test.</summary>
/// <param name="Success">The active backend answered "Ready" (<c>RemoteTestText.FromAnswer</c>).</param>
/// <param name="Message">The localized result text of <c>RemoteTestText.FromAnswer</c>, ready to show.</param>
public sealed record WizardConnectionResult(bool Success, string Message);

/// <summary>
/// The first-time wizard's flow, without any UI (plan <c>docs/plans/ingame-e2e.md</c> › First-time
/// wizard controller). <c>NativeFirstTimeWindow</c> binds its buttons to these actions and reads
/// <see cref="Step"/> per frame; the E2E stage <c>first-time</c> calls the very same actions.
/// Step 0 = engine + mode, 1 = configure, 2 = finish.
/// </summary>
public interface IFirstTimeWizardController
{
    /// <summary>Raised by <see cref="Finish"/> after <c>FirstTime = false</c> was saved.</summary>
    event Action? Completed;

    int Step { get; }

    /// <summary>The last connection test succeeded against <see cref="RemoteTestUrlSnapshot"/>.</summary>
    bool RemoteTestSucceeded { get; }
    string RemoteTestUrlSnapshot { get; }
    bool RemoteTestRunning { get; }

    /// <summary>True while the window exists (reported by the window, read by the E2E stage).</summary>
    bool IsWindowOpen { get; }

    /// <summary>Step 1 → 2 is allowed: Local installed, Remote tested against the current URL, or None.</summary>
    bool CanAdvance { get; }

    /// <summary>Sets and saves the engine; does nothing for an engine <c>EngineChoiceView.IsOffered</c> refuses.</summary>
    void ChooseEngine(TTSBackends engine);

    /// <summary>
    /// Sets and saves the engine without the offered rule. Only for putting a saved engine back (E2E restore
    /// paths); never for a user choice.
    /// </summary>
    void RestoreEngine(TTSBackends engine);

    /// <summary>Sets the active engine's instance type and moves to step 1.</summary>
    void ChooseMode(AlltalkInstanceType mode);

    void SetInstallRoot(string path);
    void SetLocalSaveLocation(string path);
    void SetShareLines(bool share);

    /// <summary>
    /// Installs EchokrauTTS locally: stops a running instance first, then <c>Install()</c>, both on the
    /// thread pool (both block). On AllTalk it only starts an existing install (no new AllTalk install since
    /// 0.20.0.0). Returns the task that started the install, not the install.
    /// <paramref name="testWrapper"/> (EchokrauTTS only, the E2E run's <c>testWrapper</c>): install the
    /// developer's local wrapper zip (<c>InstallTestWrapper</c>) instead of downloading the release.
    /// </summary>
    Task StartInstall(bool testWrapper = false);

    /// <summary>Asks the active backend whether it is ready and remembers the URL it tested.</summary>
    Task<WizardConnectionResult> TestConnectionAsync();

    /// <summary>Step 1 → 2 when <see cref="CanAdvance"/>; false (nothing changes) otherwise.</summary>
    bool Next();

    void Back();

    /// <summary>
    /// On step 2: <c>FirstTime = false</c>, save, load the voice list of the chosen connection on the thread pool
    /// (not in Audio Files Only), raise <see cref="Completed"/>. False on any other step.
    /// </summary>
    bool Finish();

    /// <summary>Called by the window from its setup/finalize.</summary>
    void ReportWindowOpen(bool open);
}
