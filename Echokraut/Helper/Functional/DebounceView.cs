using System;

namespace Echokraut.Helper.Functional;

/// <summary>Trailing debounce windows of the lists and the character page, and when a pending change is due.</summary>
public static class DebounceView
{
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan VolumeDelay = TimeSpan.FromMilliseconds(300);

    public static bool IsDue(DateTimeOffset? pendingSince, DateTimeOffset now, TimeSpan delay)
        => pendingSince is { } since && now - since >= delay;
}
