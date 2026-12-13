using System.Collections.Generic;
using System.Globalization;

namespace Echokraut.Helper.Functional;

/// <summary>Previous/next over a list that wraps at both ends, and the "3 / 42" position text of the detail pages.</summary>
public static class WrapNavigation
{
    /// <summary>
    /// The item <paramref name="delta"/> steps away from <paramref name="index"/>, wrapping at both ends; the first
    /// item when <paramref name="index"/> is negative (not in the list), null for an empty list.
    /// </summary>
    public static T? Neighbor<T>(IReadOnlyList<T> items, int index, int delta) where T : class
    {
        if (items.Count == 0) return null;
        if (index < 0) return items[0];
        var next = ((index + delta) % items.Count + items.Count) % items.Count;
        return items[next];
    }

    /// <param name="index">Zero-based position in the list; negative when the item is not in it.</param>
    public static string PositionText(int index, int count)
        => index < 0 || index >= count
            ? string.Create(CultureInfo.InvariantCulture, $"- / {count}")
            : string.Create(CultureInfo.InvariantCulture, $"{index + 1} / {count}");
}
