using System;
using System.IO;

namespace Echokraut.Helper.Functional;

public static class LocalSaveFolder
{
    // Rooted, not fully qualified: drive-less paths ("\x", "/home/x" under Wine) must keep working.
    public static bool Ensure(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
            return false;

        try
        {
            if (Directory.Exists(path))
                return true;

            Directory.CreateDirectory(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
