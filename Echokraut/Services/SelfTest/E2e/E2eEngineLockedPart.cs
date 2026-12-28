using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services.SelfTest.E2e.Stages;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// Part <c>engine-storage-locked</c> of stage <c>engine</c> (plan 2026-12-28-engine-storage-locked): removes the engine
/// <c>engine-reinstall</c> put back while its files are in use, first held open (the folder cannot be moved: "close the
/// program", no restart), then through a loaded DLL (moved but not deleted: restart offered, useless while the DLL is
/// loaded, empties the trash after the release). Windows only, on the E2E root only.
/// </summary>
public sealed class E2eEngineLockedPart
{
    public const string PartId = "engine-storage-locked";

    /// <summary>Id of the engine, saved before the first remove: a reload never runs the part a second time.</summary>
    public const string StartedMark = "engine-storage-locked-started";

    /// <summary>One restart of an installed engine.</summary>
    internal static readonly TimeSpan DefaultReadyWait = TimeSpan.FromMinutes(10);

    private readonly IEchokrauTtsEngineStorageService _storage;
    private readonly IEchokrauTtsInstanceService _instance;
    private readonly IHostPlatformService _host;
    private readonly Configuration _config;
    private readonly E2eEngineStorageUi _window;
    private readonly Func<CancellationToken, Task<EchokrauTtsHealthResponse?>> _health;
    private readonly Func<IE2eEngineLocks> _newLocks;
    private readonly TimeSpan _readyWait;
    private readonly TimeSpan _poll;

    /// <param name="health"><c>/health</c> of the configured EchokrauTTS, null when it does not answer.</param>
    public E2eEngineLockedPart(IEchokrauTtsEngineStorageService storage, IEchokrauTtsInstanceService instance,
        IHostPlatformService host, Configuration config, E2eEngineStorageUi window,
        Func<CancellationToken, Task<EchokrauTtsHealthResponse?>> health, Func<IE2eEngineLocks>? newLocks = null,
        TimeSpan? readyWait = null, TimeSpan? poll = null)
    {
        _storage = storage;
        _instance = instance;
        _host = host;
        _config = config;
        _window = window;
        _health = health;
        _newLocks = newLocks ?? (() => new E2eEngineLocks());
        _readyWait = readyWait ?? DefaultReadyWait;
        _poll = poll ?? TimeSpan.FromMilliseconds(250);
    }

    /// <summary>Three list loads, two uninstalls, two restarts, <c>/health</c> twice and the window waits.</summary>
    public TimeSpan Timeout => _window.LoadWait * 3 + _window.UninstallWait * 2 + _readyWait * 2
        + EchokrauTtsEngineStorageService.HealthTimeout * 2 + _window.Driver.Wait * 12 + TimeSpan.FromMinutes(1);

    /// <summary>Why the part cannot run on this host; null on Windows.</summary>
    public string? HostBlocker => _host.IsWindows ? null : $"Windows only: {_host.Host} does not lock files in use.";

    public async Task<SelfTestResult> RunAsync(E2eContext ctx, CancellationToken ct)
    {
        if (ctx.State.Marks.TryGetValue(StartedMark, out var started))
            return SelfTestResult.Skip($"Interrupted by a reload while {started} was removed with files in use (mark {StartedMark}).");
        using var locks = _newLocks();
        // The run service does not wait for this part on an unload.
        using var unloading = ctx.Unloading.Register(locks.Dispose);
        return await _window.WithWindowAsync(ctx, PartId, () => RemoveLockedAsync(ctx, locks, ct), ct).ConfigureAwait(false);
    }

    private async Task<SelfTestResult> RemoveLockedAsync(E2eContext ctx, IE2eEngineLocks locks, CancellationToken ct)
    {
        if (_window.NotLoaded() is { } notLoaded) return notLoaded;
        if (!ctx.State.Marks.TryGetValue(E2eEngineUninstallPart.RemovedMark, out var id))
            return SelfTestResult.Fail($"no mark {E2eEngineUninstallPart.RemovedMark}");
        if (_storage.Inventory!.engines.FirstOrDefault(r => r.id == id) is not { installed: true, active: false, removable: true } row)
            return SelfTestResult.Fail($"{id} is not an installed, removable, non-active engine");
        var name = EngineStorageView.DisplayName(row);
        var backendBefore = (await _health(ct).ConfigureAwait(false))?.backend;
        var models = Path.Combine(TtsPaths.EchokrauTtsRoot(_config.TtsInstallRoot), E2eEngineUninstallChecks.ModelsRoot);

        // An open file: the folder cannot be moved.
        var held = locks.HoldFiles(models);
        if (held.Error != null) return SelfTestResult.Fail(held.Error);
        ctx.Progress($"{PartId}: {held.Held} model files held ({held.Unreadable} unreadable), removing {id}");
        if (await _window.UninstallAsync(id, () =>
            {
                ctx.State.Marks[StartedMark] = id;
                ctx.Save();
            }, ct).ConfigureAwait(false) is { } heldError)
            return SelfTestResult.Fail($"files held: {heldError}");
        var hint = string.Format(Loc.S(EngineUninstallText.CloseAndRemoveFormat), name);
        var problem = E2eEngineUninstallChecks.HeldFilesProblem(id, _storage.LastResult, _storage.LastRefusal, _storage.Inventory)
                      ?? await AdviceProblemAsync(shown: hint, hidden: null, restart: false, ct).ConfigureAwait(false);
        if (problem != null) return SelfTestResult.Fail($"files held: {problem}");
        var left = E2eEngineUninstallChecks.RenameFailedModels(_storage.LastResult)!.path;
        locks.ReleaseFiles();

        // A loaded DLL: moved into the trash, not deleted.
        if (FolderBelow(models, left) is not { } folder) return SelfTestResult.Fail($"'{left}' is no folder below the models folder");
        if (locks.LoadDll(folder) is { } dllError) return SelfTestResult.Fail(dllError);
        ctx.Progress($"{PartId}: files released, DLL loaded in {left}, removing {id} again");
        if (await _window.UninstallAsync(id, () => { }, ct).ConfigureAwait(false) is { } loadedError)
            return SelfTestResult.Fail($"DLL loaded: {loadedError}");
        problem = E2eEngineUninstallChecks.LoadedDllProblem(_storage.LastResult, _storage.LastRefusal, _storage.Inventory)
                  ?? await AdviceProblemAsync(shown: null, hidden: hint, restart: true, ct).ConfigureAwait(false);
        if (problem != null) return SelfTestResult.Fail($"DLL loaded: {problem}");
        var trash = _storage.Inventory!.trash_bytes;

        // Without the mark a failure from here on makes the stage switch to the active engine again.
        ctx.State.Marks.Remove(EngineStage.ActiveEngineMark, out var active);
        ctx.Save();
        ctx.Progress($"{PartId}: {trash} bytes in the trash, restart with the DLL loaded");
        if (await RestartAsync(() => _window.Driver.StepAsync(OwnedWindowIds.EngineStorage, OwnedWindowActions.EngineRestart, ct), ct)
                .ConfigureAwait(false) is { } restartError)
            return SelfTestResult.Fail($"restart with the DLL loaded: {restartError}");
        if (await ReloadAsync(ct).ConfigureAwait(false) is { } reloadProblem) return reloadProblem;
        var trashAfter = _storage.Inventory!.trash_bytes;
        problem = trashAfter != trash
            ? $"{trash} bytes in the trash before, {trashAfter} after it"
            : await AdviceProblemAsync(shown: Loc.S(EngineStorageView.StillInUse), hidden: null, restart: false, ct).ConfigureAwait(false);
        if (problem != null) return SelfTestResult.Fail($"restart with the DLL loaded: {problem}");

        locks.ReleaseDll();
        ctx.Progress($"{PartId}: DLL released, restart");
        if (await RestartAsync(async () => await _instance.RestartInstanceAsync().ConfigureAwait(false) ? null : "refused", ct)
                .ConfigureAwait(false) is { } releaseError)
            return SelfTestResult.Fail($"restart after the release: {releaseError}");
        if (await ReloadAsync(ct).ConfigureAwait(false) is { } releaseReload) return releaseReload;
        problem = E2eEngineUninstallChecks.ReleasedProblem(id, _storage.Inventory!)
                  ?? await AdviceProblemAsync(shown: null, hidden: Loc.S(EngineStorageView.StillInUse), restart: false, ct).ConfigureAwait(false)
                  ?? E2eEngineUninstallChecks.HealthProblem(backendBefore, (await _health(ct).ConfigureAwait(false))?.backend);
        if (problem != null) return SelfTestResult.Fail($"restart after the release: {problem}");
        if (active != null)
        {
            ctx.State.Marks[EngineStage.ActiveEngineMark] = active;
            ctx.Save();
        }
        return SelfTestResult.Pass($"{id}: {held.Held} files held -> rename_failed, close hint, no restart; "
            + $"DLL loaded -> {trash} bytes in the trash, {trashAfter} after a restart, 0 after the release.");
    }

    /// <summary>Polled: the window applies a new list or result only in its next frames.</summary>
    private Task<string?> AdviceProblemAsync(string? shown, string? hidden, bool restart, CancellationToken ct) =>
        _window.WaitForNoProblemAsync(async () => E2eEngineUninstallChecks.AdviceProblem(
            await _window.Driver.StateAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false),
            await _window.Driver.ControlsAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false), shown, hidden, restart), ct);

    /// <summary>The list after a restart; a wrapper that had one before must have one again, so a missing one never skips.</summary>
    private async Task<SelfTestResult?> ReloadAsync(CancellationToken ct) =>
        (await _window.LoadAsync(ct).ConfigureAwait(false) ?? _window.NotLoaded()) is { } problem
            ? SelfTestResult.Fail($"engine list after the restart: {problem.Detail}")
            : null;

    /// <summary>Runs <paramref name="start"/> and waits for the new wrapper; null once it is ready, else why not.</summary>
    private async Task<string?> RestartAsync(Func<Task<string?>> start, CancellationToken ct)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReady() => ready.TrySetResult();
        _instance.OnInstanceReady += OnReady;
        try
        {
            if (await start().ConfigureAwait(false) is { } error) return error;
            var deadline = DateTime.UtcNow + _readyWait;
            while (!ready.Task.IsCompleted)
            {
                if (_instance.LaunchFailure is { Length: > 0 } failure) return failure;
                if (DateTime.UtcNow >= deadline) return $"not ready within {_readyWait.TotalMinutes:0} min";
                await Task.WhenAny(ready.Task, Task.Delay(_poll, ct)).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }
            return null;
        }
        finally
        {
            _instance.OnInstanceReady -= OnReady;
        }
    }

    /// <summary>The existing folder <paramref name="relative"/> strictly below <paramref name="root"/>, else null.</summary>
    internal static string? FolderBelow(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return full.Length > prefix.Length && full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Directory.Exists(full) ? full : null;
    }
}
