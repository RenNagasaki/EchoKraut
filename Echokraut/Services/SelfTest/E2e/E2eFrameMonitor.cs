using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>Frame times of one recording window (plan › B2). Times in milliseconds.</summary>
public sealed record E2eFrameStats(int Frames, double MeanMs, double P95Ms, double MaxMs, int Hitches)
{
    /// <summary>Mean frames per second over the window (0 without frames).</summary>
    public double MeanFps => MeanMs > 0 ? Math.Round(1000 / MeanMs, 1) : 0;

    /// <summary>Frames per second of the slowest frame (0 without frames).</summary>
    public double MinFps => MaxMs > 0 ? Math.Round(1000 / MaxMs, 1) : 0;

    /// <summary>Frames per second over the slowest 1 % of the frames, at least one frame (0 without frames, or in state files from before it existed).</summary>
    public double OnePercentLowFps { get; init; }

    /// <summary>Local start time of the longest frame (null without frames, or in state files from before it existed).</summary>
    public DateTimeOffset? LongestFrameAt { get; init; }

    /// <summary>What a report says about a freeze, e.g. <c>froze the game (1049 ms frame at 01:28:49.5 > 1000 ms)</c>.</summary>
    public string FreezeText(double limitMs)
    {
        var at = LongestFrameAt?.ToString("' at 'HH:mm:ss.f", CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"froze the game ({MaxMs:0} ms frame{at} > {limitMs:0} ms)");
    }

    public override string ToString() =>
        Frames == 0 ? "no frames" : $"{MeanFps:0.#} fps, p95 {P95Ms:0} ms, max {MaxMs:0} ms, {Hitches} hitch(es)";
}

/// <summary>
/// Frame-time recorder for the E2E telemetry (plan › B2). <see cref="OnFrame"/> runs once per
/// <c>IFramework.Update</c> (through <see cref="IE2eRunService.Tick"/>); a stage opens a window with
/// <see cref="Begin"/> around an operation and gets the frame times that fell into it. A frame that
/// took longer than <see cref="FreezeLimitMs"/> is a freeze (the operation blocked the game); longer
/// than <see cref="HitchMs"/> is a hitch (counted, not judged).
/// </summary>
public sealed class E2eFrameMonitor
{
    /// <summary>A frame above this is a freeze: fails the part that caused it.</summary>
    public const double FreezeLimitMs = 1000;

    /// <summary>A frame above this is a visible hitch; only counted.</summary>
    public const double HitchMs = 250;

    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private readonly List<Window> _open = new();
    private long _last = long.MinValue;

    public E2eFrameMonitor(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>One framework tick: the time since the previous tick goes into every open window.</summary>
    public void OnFrame()
    {
        var now = _time.GetTimestamp();
        lock (_lock)
        {
            if (_last != long.MinValue && _open.Count > 0)
            {
                var frame = _time.GetElapsedTime(_last, now);
                var startedAt = _time.GetLocalNow() - frame;
                foreach (var w in _open) w.Add(frame.TotalMilliseconds, startedAt);
            }
            _last = now;
        }
    }

    /// <summary>Starts recording; the first frame counted is the one that ends after this call.</summary>
    public Window Begin()
    {
        var w = new Window(this);
        lock (_lock) _open.Add(w);
        return w;
    }

    /// <summary>Runs <paramref name="op"/> and records its duration and the frames that fell into it.</summary>
    public async Task<E2eOpTelemetry> MeasureAsync(string name, Func<Task> op)
    {
        var w = Begin();
        var started = _time.GetTimestamp();
        try { await op().ConfigureAwait(false); }
        finally { w.Stop(); }
        return new E2eOpTelemetry(name, (long)_time.GetElapsedTime(started).TotalMilliseconds, w.Stop());
    }

    private void Close(Window w)
    {
        lock (_lock) _open.Remove(w);
    }

    /// <summary>Frame times since <see cref="Begin"/>; <see cref="Stop"/> ends it (idempotent).</summary>
    public sealed class Window
    {
        private readonly E2eFrameMonitor _owner;
        private readonly List<double> _ms = new();
        private double _longestMs;
        private DateTimeOffset? _longestAt;
        private E2eFrameStats? _stats;

        internal Window(E2eFrameMonitor owner) => _owner = owner;

        internal void Add(double ms, DateTimeOffset startedAt)
        {
            _ms.Add(ms);
            if (ms <= _longestMs) return;
            _longestMs = ms;
            _longestAt = startedAt;
        }

        public E2eFrameStats Stop()
        {
            _owner.Close(this);
            lock (_owner._lock) return _stats ??= Summarize(_ms) with { LongestFrameAt = _longestAt };
        }
    }

    internal static E2eFrameStats Summarize(IReadOnlyCollection<double> ms)
    {
        if (ms.Count == 0) return new E2eFrameStats(0, 0, 0, 0, 0);
        var sorted = ms.OrderBy(x => x).ToArray();
        var p95 = sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * 0.95) - 1)];
        var slowest = sorted.Skip(sorted.Length - Math.Max(1, (int)Math.Ceiling(sorted.Length * 0.01))).ToArray();
        var lowMean = slowest.Average();
        return new E2eFrameStats(sorted.Length, Math.Round(sorted.Average(), 2), Math.Round(p95, 1),
            Math.Round(sorted[^1], 1), sorted.Count(x => x > HitchMs))
        {
            OnePercentLowFps = lowMean > 0 ? Math.Round(1000 / lowMean, 1) : 0,
        };
    }
}
