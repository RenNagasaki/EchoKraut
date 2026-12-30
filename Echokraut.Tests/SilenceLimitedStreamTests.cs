using System.IO.Pipelines;
using Echokraut.Backend;
using Echokraut.DataClasses;
using Xunit;

namespace Echokraut.Tests;

public sealed class SilenceLimitedStreamTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SilentAfterItsFirstBytes_FailsWithTheReason(bool sync)
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(new byte[] { 1, 2, 3 });
        await using var stream = new SilenceLimitedStream(pipe.Reader.AsStream(), Limit);
        var buffer = new byte[16];
        Task<int> Read() => sync ? Task.Run(() => stream.Read(buffer, 0, 16)) : stream.ReadAsync(buffer).AsTask();

        Assert.Equal(3, await Read().WaitAsync(Deadline));
        var error = await Assert.ThrowsAsync<TimeoutException>(() => Read().WaitAsync(Deadline));

        Assert.Equal("no new audio for 0.1 s", error.Message.Replace(',', '.'));
    }

    [Fact]
    public async Task BytesAfterTheLimit_NeverReachTheCallersBuffer_AndTheStreamStaysFailed()
    {
        var late = new LateStream();
        await using var stream = new SilenceLimitedStream(late, Limit);
        var buffer = new byte[4];
        Assert.Equal(1, await stream.ReadAsync(buffer));
        buffer[0] = 0;

        await Assert.ThrowsAsync<TimeoutException>(() => stream.ReadAsync(buffer).AsTask().WaitAsync(Deadline));
        late.DeliverLate();

        Assert.Equal(new byte[4], buffer);
        await Assert.ThrowsAsync<TimeoutException>(() => stream.ReadAsync(buffer).AsTask().WaitAsync(Deadline));
    }

    /// <summary>One byte at once, the next bytes only on <see cref="DeliverLate"/>.</summary>
    private sealed class LateStream : MemoryStream
    {
        private readonly TaskCompletionSource<int> _late = new();
        private Memory<byte> _target;
        private bool _first = true;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_first)
            {
                _first = false;
                buffer.Span[0] = 1;
                return new ValueTask<int>(1);
            }
            _target = buffer;
            return new ValueTask<int>(_late.Task);
        }

        public void DeliverLate()
        {
            _target.Span.Fill(9);
            _late.SetResult(_target.Length);
        }
    }

    [Fact]
    public async Task WaitForTheFirstByte_IsNotLimited()
    {
        var pipe = new Pipe();
        await using var stream = new SilenceLimitedStream(pipe.Reader.AsStream(), TimeSpan.Zero);

        var read = stream.ReadAsync(new byte[16]).AsTask();
        Assert.False(read.IsCompleted);
        await pipe.Writer.WriteAsync(new byte[] { 7 });

        Assert.Equal(1, await read.WaitAsync(Deadline));
    }

    [Fact]
    public async Task CompleteStream_IsPassedOnUnchanged()
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(new byte[] { 1, 2, 3, 4 });
        await pipe.Writer.CompleteAsync();
        await using var stream = new SilenceLimitedStream(pipe.Reader.AsStream(), Limit);
        var copy = new MemoryStream();

        await stream.CopyToAsync(copy).WaitAsync(Deadline);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, copy.ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResponseBody_ThatGoesSilent_Fails_WithAndWithoutStreaming(bool streaming)
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(new byte[] { 1, 2, 3, 4 });

        await Assert.ThrowsAsync<TimeoutException>(() => Task.Run(async () =>
        {
            await using var body = await EchokrauTtsBackend.MaterializeAudioStream(pipe.Reader.AsStream(), streaming, Limit);
            while (await body.ReadAsync(new byte[4]) > 0) { }
        }).WaitAsync(Deadline));
    }
}
