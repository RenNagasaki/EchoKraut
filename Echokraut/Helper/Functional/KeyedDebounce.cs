using System;
using System.Collections.Generic;

namespace Echokraut.Helper.Functional;

/// <summary>
/// Trailing debounce of a value edited on a detail page (KamiToolKit's SliderNode has no drag-end event, text input
/// fires per key). One pending value, bound to the key it was edited for; it is handed back for that key, never
/// re-targeted.
/// </summary>
public sealed class KeyedDebounce<TKey, TValue>
{
    private readonly TimeSpan _delay;
    private readonly TimeProvider _time;
    private readonly IEqualityComparer<TKey> _comparer;
    private bool _pending;
    private TKey _key = default!;
    private TValue _value = default!;
    private DateTimeOffset _since;

    public KeyedDebounce(TimeSpan delay, TimeProvider? time = null, IEqualityComparer<TKey>? comparer = null)
    {
        _delay = delay;
        _time = time ?? TimeProvider.System;
        _comparer = comparer ?? EqualityComparer<TKey>.Default;
    }

    public bool HasPending => _pending;

    public bool IsPendingFor(TKey key) => _pending && _comparer.Equals(_key, key);

    /// <summary>
    /// Stores the value and restarts the window. A value still pending for another key is returned so the caller
    /// stores it for that key.
    /// </summary>
    public (TKey Key, TValue Value)? Set(TKey key, TValue value)
    {
        (TKey, TValue)? flushed = _pending && !_comparer.Equals(_key, key) ? (_key, _value) : null;
        _pending = true;
        _key = key;
        _value = value;
        _since = _time.GetUtcNow();
        return flushed;
    }

    /// <summary>The pending value once the delay has passed since the last <see cref="Set"/>.</summary>
    public (TKey Key, TValue Value)? Due()
        => _pending && DebounceView.IsDue(_since, _time.GetUtcNow(), _delay) ? Flush() : null;

    /// <summary>The pending value at once (before the shown item changes), then nothing.</summary>
    public (TKey Key, TValue Value)? Flush()
    {
        if (!_pending) return null;
        var result = (_key, _value);
        _pending = false;
        _key = default!;
        _value = default!;
        return result;
    }
}
