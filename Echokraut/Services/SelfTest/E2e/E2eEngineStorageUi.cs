using System;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// The engine storage window as the E2E parts use it (<see cref="E2eEngineUninstallPart"/>,
/// <see cref="E2eEngineLockedPart"/>): open it through the Engine tab, load the list, click Remove and confirm.
/// </summary>
public sealed class E2eEngineStorageUi
{
    /// <summary>One list load: <c>/health</c> plus <c>GET /engines</c>, which walks every model and venv tree.</summary>
    internal static readonly TimeSpan DefaultLoadWait = EchokrauTtsEngineStorageService.HealthTimeout
        + EchokrauTtsEngineStorageService.InventoryTimeout + TimeSpan.FromSeconds(30);

    private readonly IEchokrauTtsEngineStorageService _storage;
    private readonly Configuration _config;
    private readonly E2eUiDriver _ui;
    private readonly E2eBackendTab _tab;
    private readonly TimeSpan _poll;

    public E2eEngineStorageUi(IEchokrauTtsEngineStorageService storage, Configuration config, E2eUiDriver ui,
        TimeSpan? loadWait = null, TimeSpan? uninstallWait = null, TimeSpan? poll = null)
    {
        _storage = storage;
        _config = config;
        _ui = ui;
        _tab = new E2eBackendTab(ui, config);
        LoadWait = loadWait ?? DefaultLoadWait;
        UninstallWait = uninstallWait ?? EchokrauTtsEngineStorageService.UninstallTimeout + DefaultLoadWait;
        _poll = poll ?? TimeSpan.FromMilliseconds(250);
    }

    public E2eUiDriver Driver => _ui;
    public TimeSpan LoadWait { get; }

    /// <summary>One uninstall with the list reload after it.</summary>
    public TimeSpan UninstallWait { get; }

    /// <summary>
    /// Root guard, Engine tab, storage window and one list load, then <paramref name="run"/>; popup and window are closed
    /// afterwards.
    /// </summary>
    public async Task<SelfTestResult> WithWindowAsync(E2eContext ctx, string part, Func<Task<SelfTestResult>> run, CancellationToken ct)
    {
        var ek = _config.EchokrauTts;
        if (E2eEngineUninstallChecks.RootProblem(ctx.State.ConfigIsE2e, ek.InstanceType, _config.TtsInstallRoot,
                ctx.Request.InstallRoot) is { } rootProblem)
            return SelfTestResult.Skip(rootProblem);

        // The "Engines and disk space..." button sits in the start/stop row, outside the Advanced fold.
        var opened = await _tab.OpenAsync(expand: false, ct).ConfigureAwait(false);
        if (opened.Error != null) return SelfTestResult.Fail($"Backend tab: {opened.Error}");
        var windowRefreshed = false;
        void OnChanged()
        {
            if (_storage.State is EngineStorageState.Loading or EngineStorageState.NotRunning) Volatile.Write(ref windowRefreshed, true);
        }
        _storage.Changed += OnChanged;
        try
        {
            if (await OpenStorageAsync(ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
            // The window refreshes in the background: started after this load, it would put the list back to Loading.
            await WaitAsync(() => Volatile.Read(ref windowRefreshed), LoadWait, ct).ConfigureAwait(false);
            if (await LoadAsync(ct).ConfigureAwait(false) is { } loadError) return loadError;
            ctx.Progress($"{part}: engine list {_storage.State}");
            return await run().ConfigureAwait(false);
        }
        finally
        {
            _storage.Changed -= OnChanged;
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
    public async Task<SelfTestResult?> LoadAsync(CancellationToken ct)
    {
        await _storage.RefreshAsync().ConfigureAwait(false);
        return await WaitAsync(() => _storage.State is not (EngineStorageState.Idle or EngineStorageState.Loading), LoadWait, ct)
            .ConfigureAwait(false)
            ? null
            : SelfTestResult.Fail($"Engine list still {_storage.State} after {LoadWait.TotalSeconds:0} s.");
    }

    /// <summary>Why the answer has no manageable engine list; null when it is loaded.</summary>
    public SelfTestResult? NotLoaded() => _storage.State switch
    {
        EngineStorageState.Loaded => null,
        EngineStorageState.Unsupported => SelfTestResult.Skip("The wrapper has no engines feature (older than the uninstall release)."),
        EngineStorageState.NotManaged => SelfTestResult.Skip("The wrapper does not manage its install (managed: false), nothing is removable."),
        _ => SelfTestResult.Fail($"Engine list {_storage.State}: {_storage.LastRefusal?.Reason} {_storage.LastRefusal?.Message}"),
    };

    /// <summary>
    /// Remove, popup, <paramref name="beforeConfirm"/>, confirm, then waits for the answer and the reloaded list;
    /// null when the wrapper answered (result or refusal), else why not.
    /// </summary>
    public async Task<string?> UninstallAsync(string id, Action beforeConfirm, CancellationToken ct)
    {
        if (await ClickRemoveAsync(id, ct).ConfigureAwait(false) is { } clickError) return clickError;
        var resultBefore = _storage.LastResult;
        var refusalBefore = _storage.LastRefusal;
        beforeConfirm();
        if (await _ui.StepAsync(OwnedWindowIds.EngineStorage, OwnedWindowActions.EngineConfirm, ct).ConfigureAwait(false) is { } confirmError)
            return $"{OwnedWindowActions.EngineConfirm}: {confirmError}";
        return await WaitAsync(() => !_storage.Busy
                                     && ((_storage.LastResult is { } r && !ReferenceEquals(r, resultBefore))
                                         || (_storage.LastRefusal is { } f && !ReferenceEquals(f, refusalBefore))),
            UninstallWait, ct).ConfigureAwait(false)
            ? null
            : $"No answer to the uninstall of {id} within {UninstallWait.TotalMinutes:0} min.";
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
    public async Task<string?> WaitForRowEnabledAsync(string id, CancellationToken ct) =>
        await WaitAsync(async () => E2eEngineUninstallChecks.RowEnabled(
            await _ui.ControlsAsync(OwnedWindowIds.EngineStorage).ConfigureAwait(false), id) == true, _ui.Wait, ct).ConfigureAwait(false)
            ? null
            : $"{OwnedWindowIds.EngineStorage} does not show {OwnedWindowActions.EngineRowControl(id)} enabled within {_ui.Wait.TotalSeconds:0} s.";

    /// <summary>Polls <paramref name="problem"/> until it is null; the last one when the UI wait ran out.</summary>
    public async Task<string?> WaitForNoProblemAsync(Func<Task<string?>> problem, CancellationToken ct)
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
