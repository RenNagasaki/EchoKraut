using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

/// <summary>The strings the Voices tab added with the voice page and the voice sources page.</summary>
public class VoicesLocTests
{
    [Fact]
    public void NewStrings_HaveEveryTranslation()
        => LocAssert.Translated(
        [
            "Voice sources", VoicePageView.PlaySampleLabel, VoicePageView.StopSampleLabel, "Previous voice", "Next voice",
        ]);
}
