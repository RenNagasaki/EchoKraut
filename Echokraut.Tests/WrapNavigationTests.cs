using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class WrapNavigationTests
{
    private static readonly string[] Three = ["a", "b", "c"];

    [Fact]
    public void Neighbor_EmptyList_IsNull() => Assert.Null(WrapNavigation.Neighbor(new string[0], 0, 1));

    [Fact]
    public void Neighbor_IndexNotInTheList_IsTheFirstItem()
    {
        Assert.Equal("a", WrapNavigation.Neighbor(Three, -1, 1));
        Assert.Equal("a", WrapNavigation.Neighbor(Three, -1, -1));
    }

    [Theory]
    [InlineData(2, 1, "a")]
    [InlineData(0, -1, "c")]
    [InlineData(0, 1, "b")]
    [InlineData(1, -1, "a")]
    [InlineData(2, 2, "b")]
    [InlineData(1, 2, "a")]
    public void Neighbor_WrapsAtBothEnds(int index, int delta, string expected)
        => Assert.Equal(expected, WrapNavigation.Neighbor(Three, index, delta));

    [Theory]
    [InlineData(-1, 42, "- / 42")]
    [InlineData(2, 42, "3 / 42")]
    [InlineData(0, 1, "1 / 1")]
    [InlineData(42, 42, "- / 42")]
    [InlineData(0, 0, "- / 0")]
    public void PositionText_OneBasedOrDashWhenOutside(int index, int count, string expected)
        => Assert.Equal(expected, WrapNavigation.PositionText(index, count));
}
