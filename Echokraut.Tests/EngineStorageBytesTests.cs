using System.Globalization;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class EngineStorageBytesTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(-5L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(1024L, "1.0 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(1_048_575L, "1.0 MB")]
    [InlineData(1_048_576L, "1.0 MB")]
    [InlineData(3_221_225_472L, "3.0 GB")]
    [InlineData(2_199_023_255_552L, "2048.0 GB")]
    public void Invariant(long bytes, string expected)
        => Assert.Equal(expected, EngineStorageBytes.Format(bytes, CultureInfo.InvariantCulture));

    [Fact]
    public void German_UsesTheCommaSeparator()
        => Assert.Equal("1,5 KB", EngineStorageBytes.Format(1536, CultureInfo.GetCultureInfo("de-DE")));
}
