using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// The E2E stage <c>ui</c>'s hands on the own windows (plan docs/plans/ingame-e2e.md › B5): every probe goes
/// to the framework thread through <see cref="IOwnedWindowsService.Probe"/>; waits run on the thread pool.
/// </summary>
public sealed class E2eUiDriver
{
    private readonly IOwnedWindowsService _windows;
    private readonly Func<Action, Task> _onFramework;
    private readonly TimeSpan _settle;
    private readonly TimeSpan _poll;

    /// <param name="settle">Pause after a step so the window's next frames apply it (deferred clicks, layout).</param>
    /// <param name="wait">How long a window may take to open or to be finalized after closing.</param>
    public E2eUiDriver(IOwnedWindowsService windows, Func<Action, Task> onFramework, TimeSpan? settle = null,
        TimeSpan? poll = null, TimeSpan? wait = null)
    {
        Wait = wait ?? DefaultWait;
        _windows = windows;
        _onFramework = onFramework;
        _settle = settle ?? TimeSpan.FromMilliseconds(400);
        _poll = poll ?? TimeSpan.FromMilliseconds(200);
    }

    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(10);

    public TimeSpan Wait { get; }

    public async Task<OwnedWindowsProbe> SendAsync(OwnedWindowsProbe probe)
    {
        await _onFramework(() => _windows.Probe(probe)).ConfigureAwait(false);
        return probe;
    }

    public async Task<IReadOnlyList<OwnedWindowState>> SnapshotAsync()
        => (await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.Snapshot)).ConfigureAwait(false)).Windows;

    public async Task<OwnedWindowState?> StateAsync(string id)
        => (await SnapshotAsync().ConfigureAwait(false)).FirstOrDefault(w => w.Id == id);

    /// <summary>Polls the window's state until <paramref name="condition"/> holds; the last state seen, or null on timeout.</summary>
    public async Task<OwnedWindowState?> WaitForAsync(string id, Func<OwnedWindowState, bool> condition, TimeSpan wait,
        CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + wait;
        while (true)
        {
            var state = await StateAsync(id).ConfigureAwait(false);
            if (state != null && condition(state)) return state;
            if (DateTime.UtcNow >= deadline) return null;
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Opens the window and waits until it is open; null on success, else why not.</summary>
    public async Task<string?> OpenAsync(string id, CancellationToken ct)
    {
        var probe = await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.Open, id)).ConfigureAwait(false);
        if (probe.Error != null) return probe.Error;
        if (await WaitForAsync(id, w => w.IsOpen, Wait, ct).ConfigureAwait(false) == null)
            return $"{id} did not open within {Wait.TotalSeconds:0} s";
        await SettleAsync(ct).ConfigureAwait(false);
        return null;
    }

    /// <summary>Closes the window and waits until the game has finalized it (no native addon left).</summary>
    public async Task<string?> CloseAsync(string id, CancellationToken ct)
    {
        var probe = await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.Close, id)).ConfigureAwait(false);
        if (probe.Error != null) return probe.Error;
        return await WaitForAsync(id, w => !w.Alive, Wait, ct).ConfigureAwait(false) == null
            ? $"{id} still alive {Wait.TotalSeconds:0} s after closing it"
            : null;
    }

    public async Task<IReadOnlyList<string>> StepsAsync(string id)
        => (await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.SweepSteps, id)).ConfigureAwait(false)).Steps;

    /// <summary>Pickable dropdowns, sliders and page bars of the window with their current values (plan › C1).</summary>
    public async Task<IReadOnlyList<OwnedWindowControl>> ControlsAsync(string id)
        => (await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.Controls, id)).ConfigureAwait(false)).Controls;

    /// <summary>Runs one sweep step and lets it settle; null on success, else the probe's error.</summary>
    public async Task<string?> StepAsync(string id, string step, CancellationToken ct)
    {
        var probe = await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.RunStep, id, step: step)).ConfigureAwait(false);
        if (probe.Error != null) return probe.Error;
        await SettleAsync(ct).ConfigureAwait(false);
        return null;
    }

    /// <summary>The window's dropdown state (probe <see cref="OwnedWindowProbeKind.DropDowns"/>); also for <see cref="OwnedWindowIds.Talk"/>.</summary>
    public async Task<E2eDropDownRead> DropDownsAsync(string id) =>
        ReadDropDowns(await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.DropDowns, id)).ConfigureAwait(false));

    /// <summary>
    /// Closes the window through <paramref name="kind"/> (<see cref="OwnedWindowProbeKind.Close"/> = the plugin's SafeClose
    /// path, <see cref="OwnedWindowProbeKind.CloseCallback"/> = the game's) and returns the dropdown state read right
    /// after the call; does not wait for the window to be finalized.
    /// </summary>
    public async Task<E2eDropDownRead> CloseReadingDropDownsAsync(string id, OwnedWindowProbeKind kind)
    {
        if (kind is not (OwnedWindowProbeKind.Close or OwnedWindowProbeKind.CloseCallback))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "only Close or CloseCallback");
        return ReadDropDowns(await SendAsync(new OwnedWindowsProbe(kind, id)).ConfigureAwait(false));
    }

    /// <summary>The dropdown cases and skips the window declares now (probe <see cref="OwnedWindowProbeKind.SweepSteps"/>).</summary>
    public async Task<E2eDropDownCases> DropDownCasesAsync(string id)
    {
        var probe = await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.SweepSteps, id)).ConfigureAwait(false);
        return probe.Error != null ? new E2eDropDownCases([], [], probe.Error) : new E2eDropDownCases(probe.DropDownCases, probe.Skips, null);
    }

    internal static E2eDropDownRead ReadDropDowns(OwnedWindowsProbe probe)
    {
        if (probe.Error != null) return new E2eDropDownRead(null, probe.Error);
        return probe.DropDowns == null
            ? new E2eDropDownRead(null, $"{probe.WindowId}: no dropdown state in the {probe.Kind} answer")
            : new E2eDropDownRead(probe.DropDowns, null);
    }

    public async Task<string?> MoveAsync(string id, Vector2 position, CancellationToken ct)
    {
        var probe = await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.Move, id, position)).ConfigureAwait(false);
        if (probe.Error != null) return probe.Error;
        await SettleAsync(ct).ConfigureAwait(false);
        return null;
    }

    /// <summary>The open dialogue with the toolbar's positions (probe <see cref="OwnedWindowProbeKind.Dialogue"/>).</summary>
    public async Task<E2eDialogueRead> DialogueAsync()
    {
        var probe = await SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.Dialogue, OwnedWindowIds.Talk)).ConfigureAwait(false);
        if (probe.Error != null) return new E2eDialogueRead(null, probe.Error);
        return probe.Dialogue == null
            ? new E2eDialogueRead(null, $"{probe.WindowId}: no dialogue state in the {probe.Kind} answer")
            : new E2eDialogueRead(probe.Dialogue, null);
    }

    /// <summary>The open window's own scale factor (<see cref="OwnedWindowScale"/>), changing nothing.</summary>
    public async Task<E2eScaleRead> ScaleAsync(string id) => ReadScale(await SendScaleAsync(id, null).ConfigureAwait(false));

    /// <summary>
    /// Sets the own scale factor of the open window, lets it settle and reads it back; answers the former factor. A cancel
    /// can come after the change: keep the original from <see cref="ScaleAsync"/> before calling this.
    /// </summary>
    public async Task<E2eScaleRead> SetScaleAsync(string id, float factor, CancellationToken ct)
    {
        var former = ReadScale(await SendScaleAsync(id, factor).ConfigureAwait(false));
        if (former.Error != null) return former;
        await SettleAsync(ct).ConfigureAwait(false);
        var now = await ScaleAsync(id).ConfigureAwait(false);
        if (now.Factor is not { } drawn) return former with { Error = now.Error };
        return OwnedWindowScale.Same(drawn, factor)
            ? former
            : former with { Error = string.Create(CultureInfo.InvariantCulture, $"{id} is at scale {drawn} after setting {factor}") };
    }

    private Task<OwnedWindowsProbe> SendScaleAsync(string id, float? factor) =>
        SendAsync(new OwnedWindowsProbe(OwnedWindowProbeKind.Scale, id, scale: factor));

    private static E2eScaleRead ReadScale(OwnedWindowsProbe probe)
    {
        if (probe.Error != null) return new E2eScaleRead(null, probe.Error);
        return probe.FormerScale == null
            ? new E2eScaleRead(null, $"{probe.WindowId}: no factor in the {probe.Kind} answer")
            : new E2eScaleRead(probe.FormerScale, null);
    }

    public Task SettleAsync(CancellationToken ct) => _settle > TimeSpan.Zero ? Task.Delay(_settle, ct) : Task.CompletedTask;
}

/// <summary>A dropdown state read through a probe: <see cref="State"/> null when the probe failed, <see cref="Error"/> says why.</summary>
public sealed record E2eDropDownRead(OwnedWindowDropDowns? State, string? Error);

/// <summary>The dialogue read through a probe: <see cref="State"/> null when the probe failed, <see cref="Error"/> says why.</summary>
public sealed record E2eDialogueRead(TalkDialogueState? State, string? Error);

/// <summary>
/// An own scale factor read through a probe; null when the probe failed. After a set both may be there: <see cref="Factor"/> =
/// the former one, <see cref="Error"/> = the new one did not hold.
/// </summary>
public sealed record E2eScaleRead(float? Factor, string? Error);

/// <summary>The dropdown cases and skips a window declares; <see cref="Error"/> set when the probe failed.</summary>
public sealed record E2eDropDownCases(IReadOnlyList<OwnedWindowDropDownCase> Cases, IReadOnlyList<OwnedWindowDropDownSkip> Skips,
    string? Error);
