using System;
using System.Collections.Concurrent;
using Echokraut.Helper.Functional;

namespace Echokraut.Services;

internal sealed class SaveFolderWarnings
{
    private readonly Action<string> _warn;
    private readonly ConcurrentDictionary<string, byte> _warnedPaths = new();

    public SaveFolderWarnings(Action<string> warn)
    {
        _warn = warn ?? throw new ArgumentNullException(nameof(warn));
    }

    public bool EnsureOrWarnOnce(string? path)
    {
        if (LocalSaveFolder.Ensure(path))
            return true;

        if (_warnedPaths.TryAdd(path ?? string.Empty, 0))
            _warn(path ?? string.Empty);

        return false;
    }
}
