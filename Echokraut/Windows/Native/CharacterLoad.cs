using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Windows.Native;

/// <summary>
/// One off-thread load of the Characters tab (rows, clip groups, game-voice resolve, saved clips) where only the
/// newest start counts: a new <see cref="Start"/> cancels the previous one, and a result or error of an older start
/// is dropped. The window starts and takes on the frame thread; the load itself runs on the thread pool and never
/// touches a node. A cancelled load (<see cref="OperationCanceledException"/>) leaves nothing to take.
/// </summary>
internal sealed class CharacterLoad<T> : IDisposable where T : class
{
    private readonly object _lock = new();
    private readonly Action<Exception> _onError;
    private CancellationTokenSource? _cts;
    private int _serial;
    private T? _result;
    private bool _running;

    public CharacterLoad(Action<Exception> onError) => _onError = onError;

    /// <summary>True from <see cref="Start"/> until the newest load has finished, failed or was cancelled.</summary>
    public bool Running
    {
        get { lock (_lock) return _running; }
    }

    public void Start(Func<CancellationToken, Task<T>> load)
    {
        CancellationToken token;
        int serial;
        lock (_lock)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            token = _cts.Token;
            serial = ++_serial;
            _result = null;
            _running = true;
        }
        _ = RunAsync(load, serial, token);
    }

    /// <summary>The newest result, once.</summary>
    public bool TryTake([NotNullWhen(true)] out T? value)
    {
        lock (_lock)
        {
            value = _result;
            _result = null;
        }
        return value != null;
    }

    /// <summary>Cancels a running load and drops a result not taken yet.</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _serial++;
            _result = null;
            _running = false;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            _serial++;
            _result = null;
            _running = false;
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task<T>> load, int serial, CancellationToken token)
    {
        try
        {
            var value = await load(token).ConfigureAwait(false);
            lock (_lock)
                if (serial == _serial) _result = value;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (IsCurrent(serial)) _onError(ex);
        }
        finally
        {
            lock (_lock)
                if (serial == _serial) _running = false;
        }
    }

    private bool IsCurrent(int serial)
    {
        lock (_lock) return serial == _serial;
    }
}
