using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>The locks of <see cref="E2eEngineLocks"/> without real files; read by <see cref="UninstallWrapper"/>.</summary>
internal sealed class FakeEngineLocks : IE2eEngineLocks
{
    public bool FilesHeld { get; private set; }
    public bool DllLoaded { get; private set; }
    public bool Disposed { get; private set; }
    public string? HeldFolder { get; private set; }
    public string? DllFolder { get; private set; }

    public (int Held, int Unreadable, string? Error) HoldFiles(string folder)
    {
        (FilesHeld, HeldFolder) = (true, folder);
        return (7, 0, null);
    }

    public void ReleaseFiles() => FilesHeld = false;

    public string? LoadDll(string folder)
    {
        (DllLoaded, DllFolder) = (true, folder);
        return null;
    }

    public void ReleaseDll() => DllLoaded = false;

    public void Dispose()
    {
        ReleaseFiles();
        ReleaseDll();
        Disposed = true;
    }
}

/// <summary>The local wrapper's engine routes: rows, the active engine from the config, uninstall POSTs, files in use.</summary>
internal sealed class UninstallWrapper : HttpMessageHandler
{
    private readonly Func<string> _active;
    private readonly List<string> _posts = [];
    public readonly List<EchokrauTtsEngineRow> Rows = [];
    public bool Features = true;
    public bool Managed = true;
    public bool Down;
    public volatile bool Asked;
    /// <summary>Files in use: an uninstall of an engine then ends partial, like on Windows.</summary>
    public FakeEngineLocks? Locks;
    public long TrashBytes;
    /// <summary>The path a <c>rename_failed</c> entry names, relative to the models folder.</summary>
    public string? LeftPath;
    /// <summary>The start of the wrapper empties the trash even while the DLL in it is loaded.</summary>
    public bool PurgesLoadedDll;
    /// <summary>The start of the wrapper leaves the trash alone.</summary>
    public bool NeverPurges;
    /// <summary>Runs when an uninstall request arrives, before it is answered.</summary>
    public Action<string>? OnPost;

    /// <summary>The start of a removed engine installs it again.</summary>
    public void Install(string id)
    {
        lock (_posts)
            foreach (var row in Rows.Where(r => r.id == id && !r.installed))
                (row.installed, row.model_bytes) = (true, 700);
    }

    /// <summary>What the start of the wrapper does with the trash.</summary>
    public void PurgeTrash()
    {
        if (!NeverPurges && (PurgesLoadedDll || Locks?.DllLoaded != true)) TrashBytes = 0;
    }

    public UninstallWrapper(Func<string> active) => _active = active;

    public string Active => _active();
    public IReadOnlyList<string> Posts { get { lock (_posts) return _posts.ToList(); } }

    public EchokrauTtsEngineRow Row(string id, long modelBytes, long venvBytes, bool installed = true)
    {
        var row = new EchokrauTtsEngineRow { id = id, installed = installed, model_bytes = modelBytes, venv_bytes = venvBytes, removable = true };
        Rows.Add(row);
        return row;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException("connection refused");
        Asked = true;
        var path = request.RequestUri!.AbsolutePath;
        lock (_posts)
        {
            if (path == "/health")
                return Json(HttpStatusCode.OK, new { backend = Active, features = Features ? new[] { "engines" } : Array.Empty<string>() });
            if (path == "/engines")
            {
                foreach (var r in Rows) r.active = r.id == Active;
                return Json(HttpStatusCode.OK, new EchokrauTtsEnginesResponse { managed = Managed, active = Active, engines = Rows, trash_bytes = TrashBytes });
            }
            var id = Uri.UnescapeDataString(path.Split('/')[2]);
            _posts.Add(id);
            OnPost?.Invoke(id);
            if (id == Active)
                return Json(HttpStatusCode.Conflict, new { detail = new { reason = "active_engine", message = "in use" } });
            var row = Rows.Single(r => r.id == id);
            var freed = row.model_bytes + row.venv_bytes;
            if (Locks?.FilesHeld == true)
            {
                row.installed = false;
                row.venv_bytes = 0;
                return Json(HttpStatusCode.OK, new EchokrauTtsUninstallResult
                {
                    engine = id, status = "partial",
                    left = [new EchokrauTtsUninstallLeft { path = LeftPath ?? id, root = "models", reason = "rename_failed", bytes = row.model_bytes, error = "in use" }],
                });
            }
            if (Locks?.DllLoaded == true)
            {
                TrashBytes = row.model_bytes;
                row.model_bytes = 0;
                row.removable = false;
                return Json(HttpStatusCode.OK, new EchokrauTtsUninstallResult
                {
                    engine = id, status = "partial", freed_bytes = freed,
                    left = [new EchokrauTtsUninstallLeft { path = id, root = "models", reason = "trash_pending", bytes = TrashBytes }],
                });
            }
            row.installed = false;
            row.model_bytes = row.venv_bytes = 0;
            return Json(HttpStatusCode.OK, new EchokrauTtsUninstallResult
            {
                engine = id, status = "ok", freed_bytes = freed, markers = [$"engine-{id}.done", $"model-{id}-de.done"],
            });
        }
    }

    private static Task<HttpResponseMessage> Json(HttpStatusCode status, object body) =>
        Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json"),
        });
}

/// <summary>
/// The windows as the real ones answer the E2E steps: the Engine tab button opens the storage window and refreshes,
/// Remove opens the popup, confirm uninstalls; texts and restart button follow the view rules of the plugin.
/// </summary>
internal static class EngineStorageWindows
{
    public static FakeWindows Create(IEchokrauTtsEngineStorageService storage, UninstallWrapper wrapper, Func<Task> restart, Func<Task>? beforeRefresh = null)
    {
        var windows = new FakeWindows();
        var window = windows[OwnedWindowIds.EngineStorage];
        long Trash() => storage.Inventory?.trash_bytes ?? 0;
        bool RestartShown() => EngineStorageView.ShowRestart(storage.LastResult, Trash(), storage.TrashBytesBeforeRestart);
        var popup = windows[OwnedWindowIds.EngineStorageConfirm];
        windows[OwnedWindowIds.Config].Steps[E2eBackendTab.TabStep] = () => { };
        window.Controls = () => (storage.Inventory?.engines ?? []).Select(r => new OwnedWindowControl(
            OwnedWindowActions.EngineRowControl(r.id), OwnedWindowControlKind.Button, [], null, 0, 0, r.removable && !r.active ? 1 : 0))
            .Concat(RestartShown() ? [new OwnedWindowControl("restart", OwnedWindowControlKind.Button, [], null, 0, 1, 1)] : []).ToList();
        window.Items = () => new[] { EngineStorageView.StatusHint(storage.State, storage.LastRefusal) }
            .Concat((storage.Inventory?.engines ?? []).Select(r => EngineStorageView.Row(r, managed: true, busy: false).WhyNot))
            .Append(EngineStorageView.RestartHint(Trash(), storage.TrashBytesBeforeRestart))
            .Concat(storage.LastResult is { } result ? EngineUninstallText.ResultLines(result, result.engine) : [])
            .Where(t => t.Length > 0).Select(t => new OwnedWindowText(t, 300, 50, false)).ToList();
        string? asked = null;
        windows[OwnedWindowIds.Config].Steps[OwnedWindowActions.EngineStorageOpen] = () =>
        {
            window.Open = true;
            foreach (var row in wrapper.Rows)
                window.Steps[OwnedWindowActions.EngineRemove(row.id)] = () =>
                {
                    if (!row.removable || row.active) return;
                    asked = row.id;
                    popup.Open = true;
                };
            _ = Task.Run(async () =>
            {
                if (beforeRefresh != null) await beforeRefresh().ConfigureAwait(false);
                await storage.RefreshAsync().ConfigureAwait(false);
            });
        };
        window.Actions[OwnedWindowActions.EngineRestart] = () =>
        {
            if (!RestartShown()) return false;
            _ = Task.Run(restart);
            return true;
        };
        window.Steps[OwnedWindowActions.EngineConfirm] = () =>
        {
            if (!popup.Open) return;
            popup.Open = false;
            var id = asked!;
            _ = Task.Run(() => storage.UninstallAsync(id));
        };
        return windows;
    }
}
