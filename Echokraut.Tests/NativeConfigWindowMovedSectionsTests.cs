using Echokraut.Helper.Functional;
using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests;

/// <summary>Strings of the developer-mode checkbox and of the voice pack / audio package sections moved into the config window.</summary>
public class NativeConfigWindowMovedSectionsTests
{
    [Fact]
    public void PlayerStatusFailed_PointsToTheDalamudLog()
        => Assert.Equal("Failed - details in the Dalamud log (/xllog).", NativeConfigWindow.PlayerStatusFailed);

    [Fact]
    public void NewStrings_HaveEveryTranslation()
        => LocAssert.Translated(
        [
            DeveloperModeView.CheckboxLabel, DeveloperModeView.CheckboxHint, DeveloperModeView.CustomDataHint,
            NativeConfigWindow.PlayerStatusFailed,
            "Index build failed, details in the Dalamud log (/xllog).",
            "Voice pack", "Audio package", "Replace the voices?", "Replaces the voices in {0}.",
            "The voices in this folder are deleted first; the voice pack takes their place.",
            "Download Voice Pack", "Export Package", "Import Package", "Package file", "All languages",
            "No package operation run yet.",
        ]);
}
