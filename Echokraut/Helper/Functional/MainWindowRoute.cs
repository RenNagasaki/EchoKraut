namespace Echokraut.Helper.Functional;

/// <summary>Who asks the main window to open; each opener has a fixed target tab.</summary>
public enum MainWindowOpener
{
    CommandMain,
    CommandConfig,
    WizardCompleted,
    VcmConfigButton,
    GameDataToolsConfigButton,
    Probe,
}

public enum MainWindowAction { Open, Switch, Close }

public readonly record struct MainWindowDecision(MainWindowAction Action, int Tab);

/// <param name="Tab">Top tab index (<see cref="DeveloperModeView"/> constants).</param>
/// <param name="ResetSettingsPage">True when the Settings tab opens on its overview instead of the last page.</param>
public readonly record struct MainWindowTarget(int Tab, bool ResetSettingsPage);

/// <summary>
/// The command rule of the main window: closed opens at the target, open on another tab switches to it, open on
/// the target closes it. The first-time wizard diversion is not part of it (CommandService owns that).
/// </summary>
public static class MainWindowRoute
{
    public static MainWindowDecision Decide(bool isOpen, int activeTab, int targetTab)
    {
        if (!isOpen) return new MainWindowDecision(MainWindowAction.Open, targetTab);
        return activeTab == targetTab
            ? new MainWindowDecision(MainWindowAction.Close, targetTab)
            : new MainWindowDecision(MainWindowAction.Switch, targetTab);
    }

    public static MainWindowTarget TargetFor(MainWindowOpener opener) => opener switch
    {
        MainWindowOpener.CommandMain => new MainWindowTarget(DeveloperModeView.HomeTab, false),
        MainWindowOpener.CommandConfig => new MainWindowTarget(DeveloperModeView.SettingsTab, true),
        MainWindowOpener.WizardCompleted => new MainWindowTarget(DeveloperModeView.HomeTab, false),
        MainWindowOpener.VcmConfigButton => new MainWindowTarget(DeveloperModeView.SettingsTab, true),
        MainWindowOpener.GameDataToolsConfigButton => new MainWindowTarget(DeveloperModeView.HomeTab, false),
        MainWindowOpener.Probe => new MainWindowTarget(DeveloperModeView.DefaultTab, false),
        _ => throw new System.ArgumentOutOfRangeException(nameof(opener), opener, null),
    };
}
