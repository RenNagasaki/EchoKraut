using System.Collections.Generic;

namespace Echokraut.Helper.Functional;

/// <summary>
/// Change detector for checkboxes bound to a config bool that another place can change too (Home, Settings
/// pages, <c>/ekt*</c>): <see cref="NeedsWrite"/> answers true only when the value differs from the last one seen
/// for the key, so <c>SetValueSilent</c> runs once per change instead of every frame.
/// </summary>
public sealed class ConfigCheckboxSync
{
    private readonly Dictionary<string, bool> _lastApplied = new();

    public bool NeedsWrite(string key, bool current)
    {
        if (_lastApplied.TryGetValue(key, out var last) && last == current) return false;
        _lastApplied[key] = current;
        return true;
    }
}
