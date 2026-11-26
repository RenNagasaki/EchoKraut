using System;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class PcmDurationTests
{
    [Fact]
    public void Mono16Bit24k_OneSecond()
        => Assert.Equal(TimeSpan.FromSeconds(1), PcmDuration.FromBytes(48_000, 24_000, 1, 16));

    [Fact]
    public void StereoFloat_CountsAllChannelsAndBytes()
        => Assert.Equal(TimeSpan.FromSeconds(2.5), PcmDuration.FromBytes(44_100 * 2 * 4 * 5 / 2, 44_100, 2, 32));

    [Theory]
    [InlineData(0, 24000, 1, 16)]
    [InlineData(-10, 24000, 1, 16)]
    [InlineData(48000, 0, 1, 16)]
    [InlineData(48000, 24000, 0, 16)]
    [InlineData(48000, 24000, 1, 0)]
    public void InvalidInput_IsUnknown(long bytes, int sr, int ch, int bits)
        => Assert.Null(PcmDuration.FromBytes(bytes, sr, ch, bits));
}
