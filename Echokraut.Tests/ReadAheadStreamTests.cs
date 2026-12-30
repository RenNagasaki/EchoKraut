using System.IO.Pipelines;
using Echokraut.DataClasses;
using Xunit;

namespace Echokraut.Tests;

public sealed class ReadAheadStreamTests
{
    private const int LongerThanTheOldWayBack = 3_000_000;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    private readonly Pipe _pipe = new(new PipeOptions(pauseWriterThreshold: 0));

    private ReadAheadStream Open() => new(_pipe.Reader.AsStream());

    private async Task Send(params byte[] bytes) => await _pipe.Writer.WriteAsync(bytes);

    private static Task<int> Read(Stream stream, byte[] buffer, bool sync) =>
        (sync ? Task.Run(() => stream.Read(buffer, 0, buffer.Length)) : stream.ReadAsync(buffer).AsTask()).WaitAsync(Deadline);

    private static async Task<byte[]> ReadAll(Stream stream, bool sync = false)
    {
        var all = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await Read(stream, buffer, sync)) > 0) all.Write(buffer, 0, read);
        return all.ToArray();
    }

    private static byte[] Bytes(int count)
    {
        var bytes = new byte[count];
        new Random(1).NextBytes(bytes);
        return bytes;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadLongAfterTheSourceIsGone_DeliversEverything(bool sync)
    {
        var audio = Bytes(480_000);
        var source = new MemoryStream(audio);
        await using var stream = new ReadAheadStream(source);

        await stream.Completion.WaitAsync(Deadline);

        Assert.False(source.CanRead);
        Assert.Equal(audio, await ReadAll(stream, sync));
        Assert.Equal(0, await Read(stream, new byte[8], sync));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstBytes_AreReadableWhileTheSourceIsStillSending(bool sync)
    {
        await using var stream = Open();
        var buffer = new byte[16];
        var read = Read(stream, buffer, sync);

        await Send(1, 2, 3, 4);

        Assert.Equal(4, await read);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer[..4]);
        Assert.False(stream.Completion.IsCompleted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BrokenSource_DeliversWhatArrived_ThenFailsOnEveryRead(bool sync)
    {
        await using var stream = Open();
        await Send(1, 2, 3);
        var buffer = new byte[16];
        Assert.Equal(3, await Read(stream, buffer, sync));

        await _pipe.Writer.CompleteAsync(new TimeoutException("no new audio for 30 s"));

        for (var i = 0; i < 2; i++)
        {
            var error = await Assert.ThrowsAsync<TimeoutException>(() => Read(stream, buffer, sync));
            Assert.Equal("no new audio for 30 s", error.Message);
        }
        stream.Position = 0;
        Assert.Equal(3, await Read(stream, buffer, sync));
    }

    [Fact]
    public async Task BackToTheStart_KeepsTheWholeClip()
    {
        var audio = Bytes(LongerThanTheOldWayBack);
        await using var stream = new ReadAheadStream(new MemoryStream(audio));
        Assert.Equal(audio, await ReadAll(stream));

        stream.Position = 0;

        Assert.Equal(audio, await ReadAll(stream));
        Assert.Equal(audio.Length, stream.Length);
    }

    [Fact]
    public async Task SeekPastTheReceivedBytes_WaitsForThem()
    {
        await using var stream = Open();
        await Send(1, 2);
        var seek = Task.Run(() => stream.Seek(4, SeekOrigin.Begin));

        await Send(3, 4, 5);

        Assert.Equal(4, await seek.WaitAsync(Deadline));
        Assert.Equal(5, stream.ReadByte());
    }

    [Fact]
    public async Task SeekPastTheEnd_StopsAtTheEnd()
    {
        await using var stream = new ReadAheadStream(new MemoryStream([1, 2, 3]));

        Assert.Equal(3, await Task.Run(() => stream.Seek(10, SeekOrigin.Begin)).WaitAsync(Deadline));
        Assert.Equal(0, await Read(stream, new byte[4], sync: false));
    }

    [Fact]
    public async Task CancelledRead_LeavesTheStreamUsable()
    {
        await using var stream = Open();
        using var cts = new CancellationTokenSource();
        var read = stream.ReadAsync(new byte[4], cts.Token).AsTask();

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Deadline));
        await Send(7);

        Assert.Equal(1, await Read(stream, new byte[4], sync: false));
    }

    [Theory]
    [InlineData("read")]
    [InlineData("read async")]
    [InlineData("seek")]
    public async Task Dispose_ReleasesAWaitingReader_AndClosesTheSource(string waiting)
    {
        var source = new SilentSource();
        var stream = new ReadAheadStream(source);
        await source.Asked.Task.WaitAsync(Deadline);
        Task reader = waiting switch
        {
            "read" => Read(stream, new byte[4], sync: true),
            "read async" => Read(stream, new byte[4], sync: false),
            _ => Task.Run(() => stream.Seek(5, SeekOrigin.Begin)),
        };

        await stream.DisposeAsync();
        await stream.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => reader.WaitAsync(Deadline));
        await stream.Completion.WaitAsync(Deadline);
        Assert.True(source.Cancelled);
        Assert.False(source.CanRead);
    }

    [Fact]
    public async Task Dispose_KeepsWhatArrivedReadable()
    {
        var complete = new ReadAheadStream(new MemoryStream([1, 2, 3, 4]));
        await complete.Completion.WaitAsync(Deadline);
        Assert.Equal(1, complete.ReadByte());

        await complete.DisposeAsync();

        Assert.Equal(new byte[] { 2, 3, 4 }, await ReadAll(complete));
    }

    [Fact]
    public async Task Dispose_KeepsWhatArrivedOfABrokenAnswer_ThenItsError()
    {
        var stream = Open();
        await Send(1, 2, 3);
        await stream.ReadExactlyAsync(new byte[1]).AsTask().WaitAsync(Deadline);
        await _pipe.Writer.CompleteAsync(new IOException("x"));
        await stream.Completion.WaitAsync(Deadline);

        await stream.DisposeAsync();

        Assert.Equal(2, await Read(stream, new byte[8], sync: false));
        var error = await Assert.ThrowsAsync<IOException>(() => Read(stream, new byte[8], sync: false));
        Assert.Equal("x", error.Message);
    }

    [Fact]
    public async Task Dispose_WhileTheAudioStillArrives_KeepsWhatArrived_ThenReportsTheDispose()
    {
        var stream = Open();
        await Send(1, 2, 3);
        await stream.ReadExactlyAsync(new byte[1]).AsTask().WaitAsync(Deadline);

        await stream.DisposeAsync();

        Assert.Equal(2, await Read(stream, new byte[8], sync: false));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => Read(stream, new byte[8], sync: false));
    }

    [Fact]
    public async Task CopyStartedBeforeTheFirstByte_DoesNotCopyByteByByte()
    {
        await using var stream = Open();
        var target = new BlockSizes();
        var copy = stream.CopyToAsync(target);

        await Send(Bytes(1000));
        await _pipe.Writer.CompleteAsync();
        await copy.WaitAsync(Deadline);

        Assert.Equal(Bytes(1000), target.ToArray());
        Assert.Equal(1000, target.First);
    }

    [Fact]
    public async Task EmptyAnswer_IsAtItsEndAtOnce_AndAnEmptyBufferNeverWaits()
    {
        await using var silent = Open();
        await using var empty = new ReadAheadStream(new MemoryStream());

        Assert.Equal(0, await Read(empty, new byte[4], sync: false));
        Assert.Equal(0, await Read(silent, [], sync: false));
    }

    private sealed class SilentSource : MemoryStream
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Cancelled { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Asked.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }
            return 0;
        }
    }

    private sealed class BlockSizes : MemoryStream
    {
        public int First { get; private set; }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (First == 0) First = buffer.Length;
            return base.WriteAsync(buffer, cancellationToken);
        }
    }
}
