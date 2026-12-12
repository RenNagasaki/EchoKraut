using System;
using Echokraut.DataClasses;

namespace Echokraut.Helper.Functional;

/// <summary>
/// Trailing debounce of the character page's volume slider (KamiToolKit's SliderNode has no drag-end event).
/// One pending value, bound to the row it was dragged on; it is handed back for that row, never re-targeted.
/// </summary>
public sealed class VolumeDebounce
{
    private readonly TimeProvider _time;
    private CharacterRow? _row;
    private float _value;
    private DateTimeOffset _since;

    public VolumeDebounce(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool HasPending => _row != null;

    /// <summary>
    /// Stores the value and restarts the window. A value still pending for another character is returned so the
    /// caller stores it for that character.
    /// </summary>
    public (CharacterRow Row, float Value)? Set(CharacterRow row, float value)
    {
        (CharacterRow, float)? flushed = _row != null && _row.CharacterId != row.CharacterId ? (_row, _value) : null;
        _row = row;
        _value = value;
        _since = _time.GetUtcNow();
        return flushed;
    }

    /// <summary>The pending value once <see cref="DebounceView.VolumeDelay"/> has passed since the last <see cref="Set"/>.</summary>
    public (CharacterRow Row, float Value)? Due()
        => _row != null && DebounceView.IsDue(_since, _time.GetUtcNow(), DebounceView.VolumeDelay) ? Flush() : null;

    /// <summary>The pending value at once (before the shown character changes), then nothing.</summary>
    public (CharacterRow Row, float Value)? Flush()
    {
        if (_row == null) return null;
        var result = (_row, _value);
        _row = null;
        return result;
    }
}
