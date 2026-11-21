using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Stage 1 (plan › Stages). <b>Phase A</b> on the running plugin with the real config: stop the real
/// local engine, require its port to be free (a wrapper this plugin did not start would stay up
/// [BLK-2]), suppress the config save on Dispose [H6], <c>phase = reset-pending</c>, touch the own DLL
/// so Dalamud reloads the plugin (proven in build step 1). <b>Phase B</b> runs in the next ctor
/// (<see cref="E2eStartupReset"/>); the restarted stage then only reports what it did. No reload within
/// <see cref="ReloadWait"/> → fail, phase back to requested, real config untouched.
/// </summary>
public sealed class BackupStage : E2eStage
{
    public const string StageId = "backup";
    public const string ReloadRequestedMark = "reload-requested-utc";
    public const int DefaultEnginePort = 8765;
    internal static readonly TimeSpan ReloadWait = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan PortFreeWait = TimeSpan.FromSeconds(20);

    private static readonly EKEventId EventId = new(0, TextSource.Backend);

    private readonly IEchokrauTtsInstanceService _echokrauTts;
    private readonly IAlltalkInstanceService _alltalk;
    private readonly Configuration _config;
    private readonly string _dllPath;
    private readonly Func<int, CancellationToken, Task<bool>> _portOpen;
    private readonly Func<DateTime> _utcNow;
    private readonly Action<string, DateTime> _touch;
    private readonly TimeSpan _reloadWait;
    private readonly TimeSpan _portWait;
    private readonly TimeSpan _poll;

    public BackupStage(IEchokrauTtsInstanceService echokrauTts, IAlltalkInstanceService alltalk, Configuration config,
        string dllPath, Func<int, CancellationToken, Task<bool>>? portOpen = null, Func<DateTime>? utcNow = null,
        Action<string, DateTime>? touch = null, TimeSpan? reloadWait = null, TimeSpan? portWait = null,
        TimeSpan? pollInterval = null)
    {
        _echokrauTts = echokrauTts;
        _alltalk = alltalk;
        _config = config;
        _dllPath = dllPath;
        _portOpen = portOpen ?? IsPortOpenAsync;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _touch = touch ?? File.SetLastWriteTimeUtc;
        _reloadWait = reloadWait ?? ReloadWait;
        _portWait = portWait ?? PortFreeWait;
        _poll = pollInterval ?? TimeSpan.FromSeconds(1);
    }

    public override string Id => StageId;
    public override IReadOnlyList<string> Needs => [PreconditionsStage.StageId];
    public override TimeSpan Timeout => _reloadWait + _portWait + TimeSpan.FromMinutes(1);
    public override bool AbortsRunUnlessPass => true;

    public override async Task<SelfTestResult> RunAsync(E2eContext ctx, CancellationToken ct)
    {
        var s = ctx.State;

        // Restarted after the reload: report phase B.
        if (s.Marks.TryGetValue(E2eStartupReset.BackupErrorMark, out var error))
            return SelfTestResult.Fail($"Backup failed, real config untouched: {error}");
        if (s.Phase >= E2ePhase.BackupDone && s.BackupDir != null)
        {
            s.Marks.TryGetValue(E2eStartupReset.BackupFilesMark, out var files);
            return SelfTestResult.Pass($"{files ?? "?"} files backed up to {s.BackupDir}, every SHA-256 matches, restore.ps1 written.");
        }
        if (s.Phase == E2ePhase.ResetPending)
        {
            Revert(ctx);
            return SelfTestResult.Fail("The plugin reloaded but the startup reset did not act (phase still reset-pending) - real config untouched.");
        }

        // Phase A.
        if (!File.Exists(_dllPath)) return SelfTestResult.Fail($"Own DLL not found at {_dllPath}.");

        ctx.Progress("stopping the local engine");
        _echokrauTts.StopInstance(EventId);
        _alltalk.StopInstance(EventId);

        var busy = await WaitForFreePortsAsync(Ports(), ct).ConfigureAwait(false);
        if (busy.Count > 0)
            return SelfTestResult.Fail(
                $"Port {string.Join(", ", busy)} still answers after stopping the engine - a wrapper this plugin did not start is running; close it first.");

        var now = _utcNow();
        ctx.SuppressSaveOnDispose(true);
        s.Phase = E2ePhase.ResetPending;
        s.Marks[E2eStartupReset.ResetRequestedMark] = s.Id;
        s.Marks[ReloadRequestedMark] = now.ToString("O", CultureInfo.InvariantCulture);
        ctx.Save(); // before the touch: the reload may come within the watcher's 500 ms debounce
        ctx.Progress("reload-requested");
        _touch(_dllPath, now);

        await Task.Delay(_reloadWait, ct).ConfigureAwait(false); // the reload cancels this
        Revert(ctx);
        return SelfTestResult.Fail(
            $"No reload within {_reloadWait.TotalSeconds:0} s after touching {Path.GetFileName(_dllPath)} - real config untouched (the engine stays stopped).");
    }

    /// <summary>The default engine port and the port of the configured local instance.</summary>
    internal IReadOnlyList<int> Ports()
    {
        var ports = new List<int> { DefaultEnginePort };
        if (Uri.TryCreate(_config.EchokrauTts.BaseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback && !ports.Contains(uri.Port))
            ports.Add(uri.Port);
        return ports;
    }

    private async Task<List<int>> WaitForFreePortsAsync(IReadOnlyList<int> ports, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + _portWait;
        while (true)
        {
            var busy = new List<int>();
            foreach (var p in ports)
                if (await _portOpen(p, ct).ConfigureAwait(false)) busy.Add(p);
            if (busy.Count == 0 || DateTime.UtcNow >= deadline) return busy;
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
    }

    private static void Revert(E2eContext ctx)
    {
        ctx.SuppressSaveOnDispose(false);
        ctx.State.Phase = E2ePhase.Requested;
        ctx.State.Marks.Remove(E2eStartupReset.ResetRequestedMark);
        ctx.State.Marks.Remove(ReloadRequestedMark);
        ctx.Save();
    }

    /// <summary>True when something accepts a TCP connection on <c>127.0.0.1:port</c> within 1 s.</summary>
    internal static async Task<bool> IsPortOpenAsync(int port, CancellationToken ct)
    {
        using var client = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
