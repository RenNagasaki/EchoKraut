using System.Collections.Generic;
using Echokraut.DataClasses;
using Echokraut.Services;

namespace Echokraut.Helper.Functional;

/// <summary>
/// The one rule for what developer mode (<see cref="Configuration.DeveloperMode"/>) shows: which windows
/// are dev-only, which top tabs the main window has and whether the dev controls are visible.
/// Windows, commands and the E2E probe ask here instead of repeating the rule.
/// </summary>
public static class DeveloperModeView
{
    public const string CheckboxLabel = "Developer mode";
    public const string CheckboxHint = "Shows maintainer tools: Developer tab (logs, Game Data Tools), custom engine data.";
    public const string GameDataToolsChatLine =
        "Game Data Tools are part of developer mode: Settings > Developer mode.";
    public const string CustomDataHint = "Custom model/voice data is set (developer mode).";

    public const int SettingsTab = 0;
    public const int VoicesTab = 1;
    public const int BackendTab = 4;
    public const int HomeTab = 5;
    public const int CharactersTab = 6;
    public const int DeveloperTab = 3;
    public const int DefaultTab = HomeTab;

    private static readonly HashSet<string> DevOnlyWindows =
    [
        OwnedWindowIds.GameDataTools,
        OwnedWindowIds.GameVoiceCharacters,
        OwnedWindowIds.GameVoiceCharacterDetail,
    ];

    public static bool IsDevOnlyWindow(string? windowId) => windowId != null && DevOnlyWindows.Contains(windowId);

    public static bool CanOpen(string? windowId, bool developerMode) => developerMode || !IsDevOnlyWindow(windowId);

    /// <summary>
    /// The main window's top tabs in display order: panel index and English label key. Voices needs live
    /// generation, Developer needs developer mode; Engine is the Backend panel.
    /// </summary>
    public static IReadOnlyList<(int Index, string LabelKey)> MainTabs(bool liveGen, bool developerMode)
    {
        var tabs = new List<(int Index, string LabelKey)> { (HomeTab, "Home"), (CharactersTab, "Characters") };
        if (liveGen)
            tabs.Add((VoicesTab, "Voices"));
        tabs.Add((BackendTab, "Engine"));
        tabs.Add((SettingsTab, "Settings"));
        if (developerMode)
            tabs.Add((DeveloperTab, "Developer"));
        return tabs;
    }

    public static bool ShowsDevControls(Configuration config) => config.DeveloperMode;

    /// <summary>
    /// True while a developer operation runs; turning the mode off then would close the window that owns it.
    /// </summary>
    public static bool OperationRunning(bool batchOperation, bool audioPackage, bool gameDataToolsBusy) =>
        batchOperation || audioPackage || gameDataToolsBusy;
}
