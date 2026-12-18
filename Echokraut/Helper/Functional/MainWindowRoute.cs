namespace Echokraut.Helper.Functional;

/// <summary>Who asks the main window to open; each opener has a fixed target tab.</summary>
public enum MainWindowOpener
{
    CommandMain,
    CommandConfig,
    WizardCompleted,
    GameDataToolsConfigButton,
    Probe,
    TalkToolbarCharacter,
    HomeEditCharacter,
    GameDataToolsCharacters,
}

public enum MainWindowAction { Open, Switch, Close }

public readonly record struct MainWindowDecision(MainWindowAction Action, int Tab);

/// <param name="Tab">Top tab index (<see cref="DeveloperModeView"/> constants).</param>
/// <param name="ResetSettingsPage">True when the Settings tab opens on its overview instead of the last page.</param>
public readonly record struct MainWindowTarget(int Tab, bool ResetSettingsPage);

/// <summary>
/// The command rule of the main window: closed opens at the target, open on another tab switches to it, open on
/// the target closes it, unless the opener never closes (<see cref="NeverCloses"/>). The first-time wizard
/// diversion is not part of it (CommandService owns that).
/// </summary>
public static class MainWindowRoute
{
    public static MainWindowDecision Decide(bool isOpen, int activeTab, int targetTab, bool neverClose = false)
    {
        if (!isOpen) return new MainWindowDecision(MainWindowAction.Open, targetTab);
        return activeTab == targetTab && !neverClose
            ? new MainWindowDecision(MainWindowAction.Close, targetTab)
            : new MainWindowDecision(MainWindowAction.Switch, targetTab);
    }

    public static MainWindowTarget TargetFor(MainWindowOpener opener) => opener switch
    {
        MainWindowOpener.CommandMain => new MainWindowTarget(DeveloperModeView.HomeTab, false),
        MainWindowOpener.CommandConfig => new MainWindowTarget(DeveloperModeView.SettingsTab, true),
        MainWindowOpener.WizardCompleted => new MainWindowTarget(DeveloperModeView.HomeTab, false),
        MainWindowOpener.GameDataToolsConfigButton => new MainWindowTarget(DeveloperModeView.HomeTab, false),
        MainWindowOpener.Probe => new MainWindowTarget(DeveloperModeView.DefaultTab, false),
        MainWindowOpener.TalkToolbarCharacter => new MainWindowTarget(DeveloperModeView.CharactersTab, false),
        MainWindowOpener.HomeEditCharacter => new MainWindowTarget(DeveloperModeView.CharactersTab, false),
        MainWindowOpener.GameDataToolsCharacters => new MainWindowTarget(DeveloperModeView.CharactersTab, false),
        _ => throw new System.ArgumentOutOfRangeException(nameof(opener), opener, null),
    };

    /// <summary>The character openers open or switch, never close: they show a character, not toggle the window.</summary>
    public static bool NeverCloses(MainWindowOpener opener) => opener is MainWindowOpener.TalkToolbarCharacter
        or MainWindowOpener.HomeEditCharacter or MainWindowOpener.GameDataToolsCharacters;
}
