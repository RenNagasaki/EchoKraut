using System;
using Dalamud.Game;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Xunit;

namespace Echokraut.Tests;

[Collection(LocOverrideCollection.Name)]
public class RemoteTestTextTests
{
    public static TheoryData<string?, Exception?, bool, string> English => new()
    {
        { "Ready", null, true, "Connection successful" },
        { " ready ", null, true, "Connection successful" },
        { "Not ready", null, false, "Error: Not ready" },
        { null, new TimeoutException("Timeout"), false, "Error: Timeout" },
        { null, null, false, "Error: no answer" },
        { "  ", null, false, "Error: no answer" },
        { "Ready", new InvalidOperationException("outer", new TimeoutException("inner")), false, "Error: inner" },
    };

    public static TheoryData<string?, Exception?, bool, string> German => new()
    {
        { "Ready", null, true, "Verbindung erfolgreich" },
        { "Not ready", null, false, "Fehler: Not ready" },
        { null, new TimeoutException("Timeout"), false, "Fehler: Timeout" },
        { null, null, false, "Fehler: keine Antwort" },
    };

    [Theory]
    [MemberData(nameof(English))]
    public void FromAnswer_English(string? answer, Exception? error, bool success, string text)
    {
        using (Loc.Override(ClientLanguage.English))
            Assert.Equal((success, text), RemoteTestText.FromAnswer(answer, error));
    }

    [Theory]
    [MemberData(nameof(German))]
    public void FromAnswer_German(string? answer, Exception? error, bool success, string text)
    {
        using (Loc.Override(ClientLanguage.German))
            Assert.Equal((success, text), RemoteTestText.FromAnswer(answer, error));
    }

    [Fact]
    public void Testing_IsLocalized()
    {
        using (Loc.Override(ClientLanguage.German))
            Assert.Equal("Teste...", RemoteTestText.Testing);
    }

    [Fact]
    public void NewStrings_AreTranslated()
    {
        LocAssert.Translated(new[]
        {
            "no answer",
            "Switch from AllTalk to EchokrauTTS?",
            "After the switch, AllTalk can no longer be selected as the engine.",
            "Switch",
        });
    }
}
