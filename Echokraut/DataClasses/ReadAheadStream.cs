using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.DataClasses;

/// <summary>
/// Reads a response body into memory from the moment it exists, so a line that waits in the playback queue does not leave its
/// audio in the connection, where it is lost once the server closes it. Seekable; what arrived stays readable after a dispose.
/// </summary>
public sealed class ReadAheadStream : Stream
{
    private const int BlockSize = 81920;

    private readonly Stream _inner;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private byte[] _buffer = new byte[BlockSize];
    private int _received;
    private int _position;
    private bool _ended;
    private bool _disposed;
    private ExceptionDispatchInfo? _error;
    private TaskCompletionSource _changed = NewSignal();

    public ReadAheadStream(Stream inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        Completion = Task.Run(ReadInnerAsync);
    }

    /// <summary>Ends when the inner stream is read to its end, broke off or was given up; never faulted.</summary>
    internal Task Completion { get; }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task ReadInnerAsync()
    {
        Exception? error = null;
        try
        {
            var block = new byte[BlockSize];
            int read;
            while ((read = await _inner.ReadAsync(block, _stop.Token).ConfigureAwait(false)) > 0)
                Append(block.AsSpan(0, read));
        }
        catch (Exception ex)
        {
            error = ex;
        }
        Change(() =>
        {
            if (_disposed) return;
            if (error == null) _ended = true;
            else _error = ExceptionDispatchInfo.Capture(error);
        });
        DisposeInner();
    }

    private void Append(ReadOnlySpan<byte> block)
    {
        TaskCompletionSource changed;
        lock (_gate)
        {
            var needed = checked(_received + block.Length);
            if (needed > _buffer.Length)
                Array.Resize(ref _buffer, (int)Math.Clamp(_buffer.Length * 2L, needed, Array.MaxLength));
            block.CopyTo(_buffer.AsSpan(_received));
            _received = needed;
            changed = _changed;
            _changed = NewSignal();
        }
        changed.SetResult();
    }

    private void Change(Action change)
    {
        TaskCompletionSource changed;
        lock (_gate)
        {
            change();
            changed = _changed;
            _changed = NewSignal();
        }
        changed.SetResult();
    }

    /// <summary>False with the signal to wait for when nothing is left to read yet.</summary>
    private bool TryRead(Span<byte> target, out int read, out Task changed)
    {
        lock (_gate)
        {
            changed = _changed.Task;
            read = Math.Min(target.Length, _received - _position);
            if (read == 0 && target.Length > 0) return HasEnded();
            _buffer.AsSpan(_position, read).CopyTo(target);
            _position += read;
            return true;
        }
    }

    /// <summary>Under the lock: true at the end of a complete body, throws when no more will come.</summary>
    private bool HasEnded()
    {
        _error?.Throw();
        if (_ended) return true;
        ObjectDisposedException.ThrowIf(_disposed, this);
        return false;
    }

    public override int Read(Span<byte> buffer)
    {
        int read;
        while (!TryRead(buffer, out read, out var changed))
            changed.Wait();
        return read;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read;
        cancellationToken.ThrowIfCancellationRequested();
        while (!TryRead(buffer.Span, out read, out var changed))
            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    // The default block size comes from Length, which is still small while the audio arrives.
    public override void CopyTo(Stream destination, int bufferSize) => base.CopyTo(destination, Math.Max(bufferSize, BlockSize));

    public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
        base.CopyToAsync(destination, Math.Max(bufferSize, BlockSize), cancellationToken);

    /// <summary>A position that has not arrived yet is waited for; past the end it stops at the end.</summary>
    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            _ => throw new NotSupportedException("The end is not known while the audio arrives."),
        };
        if (target < 0) throw new IOException("Seek before the beginning of the stream.");
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (target <= _received || HasEnded())
                    return _position = (int)Math.Min(target, _received);
                changed = _changed.Task;
            }
            changed.Wait();
        }
    }

    public override long Position
    {
        get { lock (_gate) return _position; }
        set => Seek(value, SeekOrigin.Begin);
    }

    /// <summary>The bytes received so far, not the length of the clip while it still arrives.</summary>
    public override long Length
    {
        get { lock (_gate) return _received; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Change(() => _disposed = true);
            _stop.Cancel();
            DisposeInner();
        }
        base.Dispose(disposing);
    }

    private void DisposeInner()
    {
        try
        {
            _inner.Dispose();
        }
        catch (Exception)
        {
            // A broken connection may fail to close; the audio is already taken or given up.
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }
}
