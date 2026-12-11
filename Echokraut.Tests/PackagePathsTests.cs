using System.IO;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class PackagePathsTests
{
    [Fact]
    public void DefaultPackagePath_LiesInTheSaveLocation()
    {
        var root = Path.Combine("audio", "echokraut");
        Assert.Equal(Path.Combine(root, "echokraut-audio.ekpack"), PackagePaths.DefaultPackagePath(root));
    }

    [Fact]
    public void DefaultPackagePath_TrimsTheSaveLocation()
    {
        var root = Path.Combine("audio", "echokraut");
        Assert.Equal(Path.Combine(root, "echokraut-audio.ekpack"), PackagePaths.DefaultPackagePath($"  {root} "));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void DefaultPackagePath_WithoutASaveLocation_IsThePlainFileName(string? root)
        => Assert.Equal("echokraut-audio.ekpack", PackagePaths.DefaultPackagePath(root));
}
