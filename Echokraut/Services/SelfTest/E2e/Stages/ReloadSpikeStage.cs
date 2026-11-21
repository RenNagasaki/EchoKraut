using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Spike of build step 1 (plan › Reload): does setting the own DLL's <c>LastWriteTimeUtc</c> make
/// Dalamud's dev-plugin watcher reload the plugin? First pass: note the time in the state, touch the
/// DLL, wait. The reload disposes this instance (the wait is cancelled, the stage is not counted);
/// the new instance restarts the stage, sees its own load time after the note and passes. No reload
/// within 60 s is a fail (then <c>start.sh</c> must touch the DLL over ssh).
/// </summary>
public sealed class ReloadSpikeStage : E2eStage
{
    public const string StageId = "reload";
    public const string RequestedMark = "reload-requested-utc";
    internal static readonly TimeSpan ReloadWait = TimeSpan.FromSeconds(60);

    private readonly string _dllPath;
    private readonly DateTime _loadTimeUtc;
    private readonly string _loadReason;
    private readonly Func<DateTime> _utcNow;
    private readonly Action<string, DateTime> _touch;
    private readonly TimeSpan _wait;

    public ReloadSpikeStage(string dllPath, DateTime loadTimeUtc, string loadReason, Func<DateTime>? utcNow = null,
        Action<string, DateTime>? touch = null, TimeSpan? wait = null)
    {
        _dllPath = dllPath;
        _loadTimeUtc = loadTimeUtc;
        _loadReason = loadReason;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _touch = touch ?? File.SetLastWriteTimeUtc;
        _wait = wait ?? ReloadWait;
    }

    public override string Id => StageId;
    public override IReadOnlyList<string> Needs => [PreconditionsStage.StageId];
    public override TimeSpan Timeout => _wait + TimeSpan.FromSeconds(30);

    public override async Task<SelfTestResult> RunAsync(E2eContext ctx, CancellationToken ct)
    {
        if (ctx.State.Marks.TryGetValue(RequestedMark, out var raw)
            && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var requested)
            && _loadTimeUtc > requested)
        {
            ctx.State.Marks.Remove(RequestedMark);
            return SelfTestResult.Pass(
                $"Reloaded {(_loadTimeUtc - requested).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s after touching the DLL (load reason {_loadReason}).");
        }

        if (!File.Exists(_dllPath)) return SelfTestResult.Fail($"Own DLL not found at {_dllPath}.");

        var now = _utcNow();
        ctx.State.Marks[RequestedMark] = now.ToString("O", CultureInfo.InvariantCulture);
        ctx.Save(); // before the touch: the reload may come within the debounce of 500 ms
        ctx.Progress("reload-requested");
        _touch(_dllPath, now);

        await Task.Delay(_wait, ct).ConfigureAwait(false);
        ctx.State.Marks.Remove(RequestedMark);
        return SelfTestResult.Fail(
            $"No reload within {_wait.TotalSeconds:0} s after touching {Path.GetFileName(_dllPath)} - the watcher did not fire; start.sh has to touch it over ssh.");
    }
}
