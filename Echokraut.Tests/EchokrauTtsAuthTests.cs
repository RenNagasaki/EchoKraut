using System.Linq;
using System.Net.Http;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class EchokrauTtsAuthTests
{
    [Fact]
    public void Key_AddsABearerHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:8765/engines");

        EchokrauTtsAuth.Apply(request, "k");

        Assert.Equal("Bearer k", request.Headers.GetValues("Authorization").Single());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NoKey_AddsNoHeader(string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:8765/engines");

        EchokrauTtsAuth.Apply(request, key);

        Assert.False(request.Headers.Contains("Authorization"));
    }
}
