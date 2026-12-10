using System.Net.Http;

namespace Echokraut.Helper.Functional;

/// <summary>The API key header every EchokrauTTS request carries when the wrapper was started with a key.</summary>
public static class EchokrauTtsAuth
{
    public static void Apply(HttpRequestMessage request, string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
    }
}
