using System.IO.Pipelines;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public sealed class WavHeaderParseTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    private static byte[] Header =>
    [
        .. "RIFF"u8, 0xff, 0xff, 0xff, 0x7f, .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, 0x22, 0x56, 0, 0, 0x44, 0xac, 0, 0, 2, 0, 16, 0,
        .. "LIST"u8, 4, 0, 0, 0, .. "INFO"u8, .. "data"u8, 0xff, 0xff, 0xff, 0x7f,
    ];

    [Theory]
    [InlineData(5)]
    [InlineData(14)]
    [InlineData(46)]
    public async Task HeaderInTwoParts_IsRecognised(int firstPart)
    {
        var pipe = new Pipe();
        await using var stream = new ReadAheadStream(pipe.Reader.AsStream());
        await pipe.Writer.WriteAsync(Header.AsMemory(0, firstPart));
        var parse = Task.Run(() =>
        {
            var isWav = Live3DAudioEngine.Source.StartsWithWavHeader(stream);
            var ok = Live3DAudioEngine.Source.TryConsumeAllWavHeadersSeekable(new Mock<ILogService>().Object, stream, out var format);
            return (isWav, ok, format);
        });
        using var deadline = new CancellationTokenSource(Deadline);
        while (stream.Length < firstPart)
        {
            deadline.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }

        await pipe.Writer.WriteAsync(Header.AsMemory(firstPart));
        await pipe.Writer.WriteAsync(Enumerable.Repeat((byte)9, 20).ToArray());
        var (isWav, ok, format) = await parse.WaitAsync(Deadline);

        Assert.True(isWav);
        Assert.True(ok);
        Assert.Equal(22050, format.SampleRate);
        Assert.Equal(Header.Length, stream.Position);
    }

    [Fact]
    public void SavedFileWithoutAudioData_IsRefused_AndThePositionIsRestored()
    {
        var file = new MemoryStream(Header[..^8]);

        Assert.False(Live3DAudioEngine.Source.TryConsumeAllWavHeadersSeekable(new Mock<ILogService>().Object, file, out _));
        Assert.Equal(0, file.Position);
    }
}
