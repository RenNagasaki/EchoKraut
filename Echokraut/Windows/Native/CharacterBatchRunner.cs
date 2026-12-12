using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;

namespace Echokraut.Windows.Native;

/// <summary>
/// The one batch generation of the main window, shared by the Characters list footer and the character page: it
/// counts as running from the click on (before the clips are collected), either button stops the same run, and the
/// window takes the end once to show the summary and refresh. Collecting and generating run off the frame thread.
/// </summary>
internal sealed class CharacterBatchRunner
{
    private readonly Func<IReadOnlyList<VoiceClipEntity>, Action<int, int>, CancellationToken, Task<BulkGenerationSummary>> _generate;
    private readonly Action<Exception> _onError;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _ended;
    private BulkGenerationSummary? _summary;
    private int _done;
    private int _total;

    public CharacterBatchRunner(
        Func<IReadOnlyList<VoiceClipEntity>, Action<int, int>, CancellationToken, Task<BulkGenerationSummary>> generate,
        Action<Exception> onError)
    {
        _generate = generate;
        _onError = onError;
    }

    public bool Running
    {
        get { lock (_lock) return _running; }
    }

    public (int Done, int Total) Progress
    {
        get { lock (_lock) return (_done, _total); }
    }

    /// <summary>Starts a run unless one runs; false then (the caller's click means Stop).</summary>
    public bool Start(Func<CancellationToken, Task<IReadOnlyList<VoiceClipEntity>>> collect)
    {
        CancellationToken token;
        lock (_lock)
        {
            if (_running) return false;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            token = _cts.Token;
            _running = true;
            _ended = false;
            _summary = null;
            _done = 0;
            _total = 0;
        }
        _ = RunAsync(collect, token);
        return true;
    }

    public void Stop()
    {
        lock (_lock) _cts?.Cancel();
    }

    /// <summary>True once after a run ended; <paramref name="summary"/> is null when it was stopped before generating or failed.</summary>
    public bool TakeEnded(out BulkGenerationSummary? summary)
    {
        lock (_lock)
        {
            summary = _summary;
            if (!_ended) return false;
            _ended = false;
            return true;
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task<IReadOnlyList<VoiceClipEntity>>> collect, CancellationToken token)
    {
        BulkGenerationSummary? summary = null;
        try
        {
            var clips = await collect(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            summary = await _generate(clips, OnProgress, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
        finally
        {
            lock (_lock)
            {
                _summary = summary;
                _running = false;
                _ended = true;
            }
        }
    }

    private void OnProgress(int done, int total)
    {
        lock (_lock)
        {
            _done = done;
            _total = total;
        }
    }
}
