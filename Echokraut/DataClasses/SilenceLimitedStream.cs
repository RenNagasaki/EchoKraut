using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.DataClasses;

/// <summary>
/// A response body that fails with a <see cref="TimeoutException"/> when no new byte comes within the limit. The wait for the
/// first byte is not limited: it is the model's warm-up.
/// </summary>
public sealed class SilenceLimitedStream(Stream inner, TimeSpan? limit = null) : Stream
{
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromSeconds(30);

    private readonly TimeSpan _limit = limit ?? DefaultLimit;
    // A read abandoned at the limit may still write here later, so the caller's buffer (often pooled) is never handed to it.
    private readonly byte[] _own = new byte[81920];
    private bool _started;
    private string? _silent;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_silent != null) throw new TimeoutException(_silent);
        var pending = inner.ReadAsync(_own.AsMemory(0, Math.Min(buffer.Length, _own.Length)), cancellationToken);
        var read = !_started || pending.IsCompleted
            ? await pending.ConfigureAwait(false)
            : await WithinLimit(pending.AsTask(), cancellationToken).ConfigureAwait(false);
        _own.AsMemory(0, read).CopyTo(buffer);
        if (read > 0) _started = true;
        return read;
    }

    private async Task<int> WithinLimit(Task<int> read, CancellationToken cancellationToken)
    {
        try
        {
            return await read.WaitAsync(_limit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!read.IsCompleted)
        {
            // The abandoned read fails once the stream is disposed; nobody else would look at that exception.
            _ = read.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            _silent = $"no new audio for {_limit.TotalSeconds:0.#} s";
            throw new TimeoutException(_silent);
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }
}
