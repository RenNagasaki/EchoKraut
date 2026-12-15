using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class CMDHelperTests
{
    [Fact]
    public void OpenUrlStartInfo_HandsTheUrlUnchangedToTheShell()
    {
        const string url = "https://example.org/a?b=1&c=2";

        var info = CMDHelper.OpenUrlStartInfo(url);

        Assert.Equal(url, info.FileName);
        Assert.True(info.UseShellExecute);
        Assert.Equal(string.Empty, info.Arguments);
    }
}
