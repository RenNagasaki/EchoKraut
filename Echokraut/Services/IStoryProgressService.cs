using System;

namespace Echokraut.Services;

/// <summary>
/// The player's main-story progress, for choosing a voice-actor epoch (plan game-voice-reference
/// §11.4). Read on the framework thread, published as a snapshot every other thread may read.
/// </summary>
public interface IStoryProgressService : IDisposable
{
    /// <summary>
    /// Highest story patch the player reached (<c>T_VER610</c> …), <c>""</c> = before the first
    /// voiced patch, null = unknown (not logged in, sheet missing) → callers use the newest epoch.
    /// </summary>
    string? ReachedPatchKey { get; }

    /// <summary>
    /// "Has the player reached boundary token <paramref name="boundaryToken"/> (<c>06100</c>)?"
    /// Null when progress is unknown. A token the table cannot place counts as not reached.
    /// </summary>
    bool? IsReached(string boundaryToken);

    /// <summary>Raised (any thread) when <see cref="ReachedPatchKey"/> changed.</summary>
    event Action? ProgressChanged;
}
