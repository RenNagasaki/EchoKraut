using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Stage 3 (plan › Stages): walks the first-time wizard like a newcomer, through the same
/// <see cref="IFirstTimeWizardController"/> actions the window's buttons call: EchokrauTTS → Local →
/// install root = request root (emptied, marker first) → <c>LocalSaveLocation</c> under it (E2E-only,
/// the wizard has no such field) → community-DB tick as in the backed-up config [M3] → Install → wait
/// with a polled predicate [H3] → the listener on the engine port lives under the root [BLK-2] →
/// voices mapped [H5] → Next → Finish. Then checks the result [H2].
/// </summary>
public sealed class FirstTimeStage : E2eStage
{
    public const string StageId = "first-time";

    internal static readonly TimeSpan InstallWait = TimeSpan.FromMinutes(60);
    internal static readonly TimeSpan WindowWait = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan VoicesWait = TimeSpan.FromMinutes(2);

    private readonly IFirstTimeWizardController _wizard;
    private readonly Configuration _config;
    private readonly IEchokrauTtsInstanceService _engine;
    private readonly IBackendService _backend;
    private readonly INpcDataService _npcData;
    private readonly ICommandService _commands;
    private readonly SelfTestCheck? _backendCheck;
    private readonly IE2eInstallHost _host;
    private readonly Func<Action, Task> _onFramework;
    private readonly string _pluginVersion;
    private readonly TimeSpan _poll;
    private readonly TimeSpan _stepPause;
    private readonly TimeSpan _installWait;
    private readonly TimeSpan _windowWait;
    private readonly TimeSpan _voicesWait;

    public FirstTimeStage(IFirstTimeWizardController wizard, Configuration config, IEchokrauTtsInstanceService engine,
        IBackendService backend, INpcDataService npcData, ICommandService commands, SelfTestCheck? backendCheck,
        IE2eInstallHost host, Func<Action, Task> onFramework, string pluginVersion,
        TimeSpan? pollInterval = null, TimeSpan? stepPause = null, TimeSpan? installWait = null,
        TimeSpan? windowWait = null, TimeSpan? voicesWait = null)
    {
        _wizard = wizard;
        _config = config;
        _engine = engine;
        _backend = backend;
        _npcData = npcData;
        _commands = commands;
        _backendCheck = backendCheck;
        _host = host;
        _onFramework = onFramework;
        _pluginVersion = pluginVersion;
        _poll = pollInterval ?? TimeSpan.FromSeconds(2);
        _stepPause = stepPause ?? TimeSpan.FromSeconds(1);
        _installWait = installWait ?? InstallWait;
        _windowWait = windowWait ?? WindowWait;
        _voicesWait = voicesWait ?? VoicesWait;
    }

    public override string Id => StageId;
    public override IReadOnlyList<string> Needs => [ResetStage.StageId];
    public override TimeSpan Timeout => _installWait + _windowWait + _voicesWait + TimeSpan.FromMinutes(3);

    public override async Task<SelfTestResult> RunAsync(E2eContext ctx, CancellationToken ct)
    {
        var root = ctx.Request.InstallRoot;

        // 1. The wizard window. HandleStartup opens it on a fresh config; if it missed the login, toggle it [L6].
        if (!await WaitForAsync(() => _wizard.IsWindowOpen, _windowWait / 3, ct).ConfigureAwait(false))
        {
            ctx.Progress("wizard not open, opening it");
            await _onFramework(() => { if (!_wizard.IsWindowOpen) _commands.ToggleFirstTimeUi(); }).ConfigureAwait(false);
            if (!await WaitForAsync(() => _wizard.IsWindowOpen, _windowWait, ct).ConfigureAwait(false))
                return SelfTestResult.Fail($"The first-time wizard did not open within {_windowWait.TotalSeconds:0} s.");
        }

        // 2. Step 0: engine + mode.
        await StepAsync(() => _wizard.ChooseEngine(TTSBackends.EchokrauTTS), ct).ConfigureAwait(false);
        await StepAsync(() => _wizard.ChooseMode(AlltalkInstanceType.Local), ct).ConfigureAwait(false);
        ctx.Progress("step 0: EchokrauTTS, Local");

        // 3. Step 1: install root (fresh, marker before the install), save location, community tick.
        if (_host.PrepareRoot(root) is { } prepareError) return SelfTestResult.Fail(prepareError);
        var saves = Path.Combine(root, "LocalSaves");
        var share = ctx.State.BackupDir is { } backup ? _host.BackedUpShareLines(backup) : null;
        if (share == null) return SelfTestResult.Fail($"Could not read ShareLinesWithCommunityDb from the backed-up {E2eInstallHost.ConfigFileName}.");
        await StepAsync(() =>
        {
            _wizard.SetInstallRoot(root);
            _wizard.SetLocalSaveLocation(saves);
            _wizard.SetShareLines(share.Value);
        }, ct).ConfigureAwait(false);
        ctx.Progress($"step 1: root {root} (emptied, marker written), saves {saves}, community DB {share.Value}");

        // 4. Install (the controller runs stop + install on the thread pool; a console window opens [L5]).
        ctx.Progress("install started");
        await _wizard.StartInstall().ConfigureAwait(false);
        var installError = await WaitForReadyAsync(ctx, ct).ConfigureAwait(false);
        if (installError != null) return SelfTestResult.Fail(installError);

        // 5. The engine that answers is the one just installed, not a leftover [BLK-2].
        var port = Uri.TryCreate(_config.EchokrauTts.BaseUrl, UriKind.Absolute, out var uri) ? uri.Port : BackupStage.DefaultEnginePort;
        var exe = _host.ListenerExecutable(port);
        if (exe == null) return SelfTestResult.Fail($"Could not tell which process listens on port {port}.");
        if (!IsUnder(exe, root)) return SelfTestResult.Fail($"Port {port} is served by {exe}, not by the install under {root}.");
        ctx.Progress($"port {port} served by {exe}");

        // 6. Voices [H5]: RefreshBackend blocks (HTTP), we are on the thread pool.
        var voices = await WaitForVoicesAsync(ct).ConfigureAwait(false);
        if (voices == 0) return SelfTestResult.Fail($"No enabled voice within {_voicesWait.TotalSeconds:0} s after RefreshBackend.");
        ctx.Progress($"{voices} enabled voice(s)");

        // 7. Step 1 → 2 → finish.
        var advanced = false;
        await StepAsync(() => advanced = _wizard.Next(), ct).ConfigureAwait(false);
        if (!advanced) return SelfTestResult.Fail($"Next refused on step {_wizard.Step} (LocalInstall {_config.EchokrauTts.LocalInstall}).");
        var finished = false;
        await StepAsync(() => finished = _wizard.Finish(), ct).ConfigureAwait(false);
        if (!finished) return SelfTestResult.Fail($"Finish refused on step {_wizard.Step}.");
        await WaitForAsync(() => !_wizard.IsWindowOpen, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);

        // 8. Result [H2].
        var problems = Verify(root);
        if (_backendCheck != null)
        {
            var entry = await SelfTestRunner.RunCheckAsync(_backendCheck, ct).ConfigureAwait(false);
            if (entry.Outcome != SelfTestOutcome.Pass) problems.Add($"backend check {E2eLogFormat.Kind(entry.Outcome)}: {entry.Detail}");
        }
        return problems.Count == 0
            ? SelfTestResult.Pass($"Wizard done: EchokrauTTS Local on {root}, {voices} voice(s), {_config.EchokrauTts.InstalledWrapperVersion}.")
            : SelfTestResult.Fail(string.Join("; ", problems) + ".");
    }

    internal List<string> Verify(string root)
    {
        var problems = new List<string>();
        if (_wizard.IsWindowOpen) problems.Add("wizard still open");
        if (_config.FirstTime) problems.Add("FirstTime still true");
        if (_config.LastSeenChangelogVersion != _pluginVersion)
            problems.Add($"LastSeenChangelogVersion {_config.LastSeenChangelogVersion} != {_pluginVersion}");
        if (_config.BackendSelection != TTSBackends.EchokrauTTS) problems.Add($"BackendSelection {_config.BackendSelection}");
        if (_config.EchokrauTts.InstanceType != AlltalkInstanceType.Local) problems.Add($"InstanceType {_config.EchokrauTts.InstanceType}");
        if (!SamePath(_config.TtsInstallRoot, root)) problems.Add($"TtsInstallRoot {_config.TtsInstallRoot}");
        if (!IsUnder(_config.LocalSaveLocation, root)) problems.Add($"LocalSaveLocation {_config.LocalSaveLocation} not under the root");
        if (!_config.EchokrauTts.LocalInstall) problems.Add("LocalInstall false");
        if (!_engine.InstanceRunning) problems.Add("instance not running");
        return problems;
    }

    /// <summary>What the install poll sees; one per poll.</summary>
    internal readonly record struct InstallSnapshot(bool Installing, bool Starting, bool Running, string Status, bool Reachable);

    internal enum InstallVerdict { Waiting, Ready, Failed }

    /// <summary>
    /// The install predicate [H3]. Ready = running and the engine answers. Failed = a <c>Failed…</c>
    /// status, an engine that never became active within the grace time, or an engine that went inactive
    /// on two polls in a row (one inactive poll is the gap between <c>MarkInstalled</c> and
    /// <c>InstanceRunning = true</c>).
    /// </summary>
    internal static InstallVerdict Judge(InstallSnapshot s, bool seenActive, int inactivePolls, bool graceOver)
    {
        if (s.Running && s.Reachable) return InstallVerdict.Ready;
        if (s.Status.StartsWith("Failed", StringComparison.OrdinalIgnoreCase)
            || s.Status.Contains("not configured", StringComparison.OrdinalIgnoreCase))
            return InstallVerdict.Failed;
        var active = s.Installing || s.Starting || s.Running;
        if (!active && seenActive && inactivePolls >= 2) return InstallVerdict.Failed;
        if (!active && !seenActive && graceOver) return InstallVerdict.Failed;
        return InstallVerdict.Waiting;
    }

    private async Task<string?> WaitForReadyAsync(E2eContext ctx, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var seenActive = false;
        var inactivePolls = 0;
        var lastStatus = "";
        var lastProgress = DateTime.MinValue;
        while (true)
        {
            var running = _engine.InstanceRunning;
            var reachable = false;
            if (running)
            {
                _backend.InvalidateReachabilityCache();
                reachable = await _backend.IsBackendReachableAsync().ConfigureAwait(false);
            }
            var s = new InstallSnapshot(_engine.Installing, _engine.InstanceStarting, running, _engine.CurrentInstallStatus ?? "", reachable);
            var active = s.Installing || s.Starting || s.Running;
            seenActive |= active;
            inactivePolls = active ? 0 : inactivePolls + 1;
            var elapsed = DateTime.UtcNow - started;

            // At most one line per 10 s or per status change.
            if (s.Status != lastStatus || DateTime.UtcNow - lastProgress >= TimeSpan.FromSeconds(10))
            {
                ctx.Progress($"install {elapsed.TotalSeconds:0} s: {(s.Status.Length > 0 ? s.Status : "-")} ({_engine.CurrentInstallProgress:P0})");
                lastStatus = s.Status;
                lastProgress = DateTime.UtcNow;
            }

            switch (Judge(s, seenActive, inactivePolls, elapsed >= TimeSpan.FromSeconds(30)))
            {
                case InstallVerdict.Ready: return null;
                case InstallVerdict.Failed:
                    return $"Install failed after {elapsed.TotalSeconds:0} s: {(s.Status.Length > 0 ? s.Status : "engine stopped without a status")}.";
            }
            if (elapsed >= _installWait) return $"Install not ready after {_installWait.TotalMinutes:0} min (status: {s.Status}).";
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
    }

    private async Task<int> WaitForVoicesAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + _voicesWait;
        var lastRefresh = DateTime.MinValue;
        while (true)
        {
            if (DateTime.UtcNow - lastRefresh >= TimeSpan.FromSeconds(10))
            {
                _backend.RefreshBackend();
                lastRefresh = DateTime.UtcNow;
            }
            var enabled = _npcData.GetEchokrautVoices().Count(v => v.IsEnabled);
            if (enabled > 0 || DateTime.UtcNow >= deadline) return enabled;
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
    }

    /// <summary>One wizard action on the framework thread, then a short pause so the window can be followed.</summary>
    private async Task StepAsync(Action action, CancellationToken ct)
    {
        await _onFramework(action).ConfigureAwait(false);
        if (_stepPause > TimeSpan.Zero) await Task.Delay(_stepPause, ct).ConfigureAwait(false);
    }

    private async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan wait, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + wait;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline) return false;
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
        return true;
    }

    private static string Norm(string path) =>
        path.Replace('/', '\\').TrimEnd('\\');

    internal static bool SamePath(string? a, string? b) =>
        a != null && b != null && string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Case-insensitive, Windows separators; <paramref name="path"/> equal to or inside <paramref name="root"/>.</summary>
    internal static bool IsUnder(string? path, string root)
    {
        if (path == null) return false;
        var p = Norm(path);
        var r = Norm(root);
        return string.Equals(p, r, StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
