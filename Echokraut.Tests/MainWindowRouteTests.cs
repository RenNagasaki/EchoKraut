using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class MainWindowRouteTests
{
    [Fact]
    public void Decide_ClosedWindow_OpensAtTheTarget()
    {
        Assert.Equal(new MainWindowDecision(MainWindowAction.Open, DeveloperModeView.SettingsTab),
            MainWindowRoute.Decide(isOpen: false, activeTab: DeveloperModeView.SettingsTab, targetTab: DeveloperModeView.SettingsTab));
    }

    [Fact]
    public void Decide_OpenOnAnotherTab_SwitchesToTheTarget()
    {
        Assert.Equal(new MainWindowDecision(MainWindowAction.Switch, DeveloperModeView.SettingsTab),
            MainWindowRoute.Decide(isOpen: true, activeTab: DeveloperModeView.HomeTab, targetTab: DeveloperModeView.SettingsTab));
    }

    [Fact]
    public void Decide_OpenOnTheTarget_Closes()
    {
        Assert.Equal(MainWindowAction.Close,
            MainWindowRoute.Decide(isOpen: true, activeTab: DeveloperModeView.HomeTab, targetTab: DeveloperModeView.HomeTab).Action);
    }

    [Theory]
    [InlineData(MainWindowOpener.CommandMain, DeveloperModeView.HomeTab, false)]
    [InlineData(MainWindowOpener.CommandConfig, DeveloperModeView.SettingsTab, true)]
    [InlineData(MainWindowOpener.WizardCompleted, DeveloperModeView.HomeTab, false)]
    [InlineData(MainWindowOpener.VcmConfigButton, DeveloperModeView.SettingsTab, true)]
    [InlineData(MainWindowOpener.GameDataToolsConfigButton, DeveloperModeView.HomeTab, false)]
    [InlineData(MainWindowOpener.Probe, DeveloperModeView.HomeTab, false)]
    public void TargetFor_EachOpener_HasItsTabAndPageReset(MainWindowOpener opener, int tab, bool resetSettingsPage)
    {
        Assert.Equal(new MainWindowTarget(tab, resetSettingsPage), MainWindowRoute.TargetFor(opener));
    }

    [Fact]
    public void TargetFor_UnknownOpener_Throws()
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => MainWindowRoute.TargetFor((MainWindowOpener)99));
    }
}
