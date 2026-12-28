using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>The two ways Windows keeps a file of an engine in use; everything is released by <c>Dispose</c>.</summary>
public interface IE2eEngineLocks : IDisposable
{
    /// <summary>Opens every file below <paramref name="folder"/>; <c>Error</c> when none could be opened.</summary>
    (int Held, int Unreadable, string? Error) HoldFiles(string folder);

    void ReleaseFiles();

    /// <summary>Loads a DLL that lies in <paramref name="folder"/>; null on success, else why not.</summary>
    string? LoadDll(string folder);

    void ReleaseDll();
}

/// <summary>
/// Real locks for <see cref="E2eEngineLockedPart"/>. An open file blocks the move of its folder into the trash, a loaded
/// DLL allows the move and blocks the delete. Thread-safe: the plugin's unload disposes it while the part still runs.
/// </summary>
public sealed class E2eEngineLocks : IE2eEngineLocks
{
    public const string DllName = "ek-e2e-lock.dll";
    private const string DisposedError = "the locks are released already";

    private readonly object _gate = new();
    private readonly List<FileStream> _files = [];
    private nint _dll;
    private string? _dllPath;
    private bool _disposed;

    public (int Held, int Unreadable, string? Error) HoldFiles(string folder)
    {
        lock (_gate)
        {
            if (_disposed) return (0, 0, DisposedError);
            if (!Directory.Exists(folder)) return (0, 0, $"no folder {folder}");
            var held = 0;
            var unreadable = 0;
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                try
                {
                    _files.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0));
                    held++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    unreadable++;
                }
            }
            return (held, unreadable, held == 0 ? $"no file below {folder} could be opened ({unreadable} unreadable)" : null);
        }
    }

    public void ReleaseFiles()
    {
        lock (_gate)
        {
            foreach (var file in _files) file.Dispose();
            _files.Clear();
        }
    }

    public string? LoadDll(string folder)
    {
        lock (_gate)
        {
            if (_disposed) return DisposedError;
            if (_dll != 0) return "a DLL is loaded already";
            var path = Path.Combine(folder, DllName);
            try
            {
                File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), path, overwrite: true);
                _dllPath = path;
                _dll = NativeLibrary.Load(path);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or BadImageFormatException)
            {
                return $"{DllName}: {ex.Message}";
            }
        }
    }

    public void ReleaseDll()
    {
        lock (_gate)
        {
            if (_dll != 0) NativeLibrary.Free(_dll);
            _dll = 0;
            if (_dllPath == null) return;
            // Still there only when the uninstall did not move the folder.
            try { File.Delete(_dllPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _dllPath = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            ReleaseFiles();
            ReleaseDll();
        }
    }
}
