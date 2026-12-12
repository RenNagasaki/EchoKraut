using System.Collections.Generic;
using Echokraut.DataClasses;
using Echokraut.Services;

namespace Echokraut.Helper.Functional;

/// <summary>
/// The one rule for what developer mode (<see cref="Configuration.DeveloperMode"/>) shows: which windows
/// are dev-only, which top tabs the configuration window has and whether the dev controls are visible.
/// Windows, commands and the E2E probe ask here instead of repeating the rule.
/// </summary>
public static class DeveloperModeView
{
    public const string CheckboxLabel = "Developer mode";
    public const string CheckboxHint = "Shows maintainer tools: Game Data Tools, Logs, custom engine data.";
    public const string GameDataToolsChatLine =
        "Game Data Tools are part of developer mode: Settings > Developer > Developer mode.";
    public const string CustomDataHint = "Custom model/voice data is set (developer mode).";

    public const int SettingsTab = 0;
    public const int VoicesTab = 1;
    public const int PhoneticsTab = 2;
    public const int LogsTab = 3;
    public const int BackendTab = 4;

    private static readonly HashSet<string> DevOnlyWindows =
    [
        OwnedWindowIds.GameDataTools,
        OwnedWindowIds.GameVoiceCharacters,
        OwnedWindowIds.GameVoiceCharacterDetail,
    ];

    public static bool IsDevOnlyWindow(string? windowId) => windowId != null && DevOnlyWindows.Contains(windowId);

    public static bool CanOpen(string? windowId, bool developerMode) => developerMode || !IsDevOnlyWindow(windowId);

    /// <summary>
    /// The configuration window's top tabs in display order: panel index and English label key
    /// (<c>Loc.S</c> at the call site). Backend is always there (it holds the mode switcher), Voices and Phonetics
    /// need live generation, Logs needs developer mode.
    /// </summary>
    public static IReadOnlyList<(int Index, string LabelKey)> TopTabs(bool liveGen, bool developerMode)
    {
        var tabs = new List<(int Index, string LabelKey)> { (SettingsTab, "Settings"), (BackendTab, "Backend") };
        if (liveGen)
        {
            tabs.Add((VoicesTab, "Voices"));
            tabs.Add((PhoneticsTab, "Phonetics"));
        }
        if (developerMode)
            tabs.Add((LogsTab, "Logs"));
        return tabs;
    }

    public static bool ShowsDevControls(Configuration config) => config.DeveloperMode;

    /// <summary>
    /// True while a developer operation runs; turning the mode off then would close the window that owns it.
    /// </summary>
    public static bool OperationRunning(bool batchOperation, bool audioPackage, bool gameDataToolsBusy) =>
        batchOperation || audioPackage || gameDataToolsBusy;
}
