using System;

namespace Echokraut.Windows.Native;

/// <summary>
/// Two-click confirm of a destructive button: the first press arms it, a second press within
/// <see cref="Window"/> runs the action, a press after that arms it again.
/// </summary>
internal sealed class ResetConfirm
{
    public enum Outcome { Arm, Run }

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time;
    private DateTimeOffset? _armedAt;

    public ResetConfirm(TimeProvider time)
    {
        _time = time;
    }

    public bool Armed => _armedAt != null;

    public Outcome Press()
    {
        var now = _time.GetUtcNow();
        if (_armedAt is { } armedAt && now - armedAt < Window)
        {
            _armedAt = null;
            return Outcome.Run;
        }
        _armedAt = now;
        return Outcome.Arm;
    }

    public void Disarm() => _armedAt = null;

    /// <summary>True exactly once when the armed window has passed; it disarms, so the caller resets its label once.</summary>
    public bool ExpireIfDue()
    {
        if (_armedAt is not { } armedAt || _time.GetUtcNow() - armedAt < Window) return false;
        _armedAt = null;
        return true;
    }
}
