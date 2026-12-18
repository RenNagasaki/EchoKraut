using System;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

/// <summary>
/// The remote connection test's verdict and text, shared by the first-time wizard and the Engine page
/// (AllTalk and EchokrauTTS alike). Texts are localized.
/// </summary>
public static class RemoteTestText
{
    public const string ReadyToken = "Ready";

    public static string Testing => Loc.S("Testing...");

    /// <param name="answer">The backend's <c>CheckReady</c> answer: <see cref="ReadyToken"/> or an error text.</param>
    /// <param name="error">The exception the test threw, if any; wins over the answer.</param>
    public static (bool Success, string Text) FromAnswer(string? answer, Exception? error)
    {
        if (error == null && string.Equals(answer?.Trim(), ReadyToken, StringComparison.OrdinalIgnoreCase))
            return (true, Loc.S("Connection successful"));

        var detail = error != null
            ? (error.InnerException ?? error).Message
            : !string.IsNullOrWhiteSpace(answer) ? answer.Trim() : Loc.S("no answer");
        return (false, string.Format(Loc.S("Error: {0}"), detail));
    }
}
