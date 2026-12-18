using Echokraut.Services;
using Xunit;

namespace Echokraut.Tests;

public class OwnedWindowsServiceTests
{
    [Fact]
    public void AnyAlive_FollowsTheLastReport()
    {
        var s = new OwnedWindowsService();
        Assert.False(s.AnyAlive);
        s.ReportAlive(true);
        Assert.True(s.AnyAlive);
        s.ReportAlive(false);
        Assert.False(s.AnyAlive);
    }

    [Fact]
    public void RequestCloseAll_RaisesTheEvent()
    {
        var s = new OwnedWindowsService();
        var raised = 0;
        s.CloseAllRequested += () => raised++;
        s.RequestCloseAll();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Probe_WithoutAWindowManager_ReportsWhy()
    {
        var s = new OwnedWindowsService();
        var probe = new OwnedWindowsProbe(OwnedWindowProbeKind.Snapshot);

        s.Probe(probe);

        Assert.False(probe.Handled);
        Assert.Equal("no window manager", probe.Error);
    }

    [Fact]
    public void Probe_HandsTheSameRequestToTheHandler()
    {
        var s = new OwnedWindowsService();
        s.ProbeRequested += p => { p.Handled = true; p.Steps = ["tab:x"]; };
        var probe = new OwnedWindowsProbe(OwnedWindowProbeKind.SweepSteps, OwnedWindowIds.Config);

        s.Probe(probe);

        Assert.True(probe.Handled);
        Assert.Null(probe.Error);
        Assert.Equal(["tab:x"], probe.Steps);
    }
    [Theory]
    [InlineData(OwnedWindowProbeKind.DropDowns)]
    [InlineData(OwnedWindowProbeKind.Close)]
    [InlineData(OwnedWindowProbeKind.CloseCallback)]
    public void Probe_DropDownState_ReachesTheCallerUnchanged(OwnedWindowProbeKind kind)
    {
        var s = new OwnedWindowsService();
        var state = new OwnedWindowDropDowns(OwnedWindowIds.Config, ["backend", "engine"], ["engine"], ["engine"], 2, 1, false);
        s.ProbeRequested += p => { p.Handled = true; p.DropDowns = state; };
        var probe = new OwnedWindowsProbe(kind, OwnedWindowIds.Config);

        s.Probe(probe);

        Assert.Null(probe.Error);
        Assert.Equal(OwnedWindowIds.Config, probe.DropDowns!.WindowId);
        Assert.Equal(2, probe.DropDowns.FocusSlotsUsed);
        Assert.Equal(1, probe.DropDowns.CollisionOnRoot);
        Assert.False(probe.DropDowns.AddonVisible);
        Assert.Equal(["backend", "engine"], probe.DropDowns.Registered);
        Assert.Equal(["engine"], probe.DropDowns.Open);
        Assert.Equal(["engine"], probe.DropDowns.OpenHidden);
    }

    [Fact]
    public void Probe_SweepSteps_CarriesCasesAndSkips()
    {
        var s = new OwnedWindowsService();
        s.ProbeRequested += p =>
        {
            p.Handled = true;
            p.Steps = ["dropdown:talk-voice:open", "dropdown:talk-voice:close"];
            p.DropDownCases = [new OwnedWindowDropDownCase("talk-voice", [])];
            p.Skips = [new OwnedWindowDropDownSkip("omnivoice-steps", "engine xtts does not show it")];
        };
        var probe = new OwnedWindowsProbe(OwnedWindowProbeKind.SweepSteps, OwnedWindowIds.Talk);

        s.Probe(probe);

        Assert.Equal(["dropdown:talk-voice:open", "dropdown:talk-voice:close"], probe.Steps);
        var declared = Assert.Single(probe.DropDownCases);
        Assert.Equal("talk-voice", declared.Name);
        Assert.Empty(declared.Switches);
        Assert.Equal([new OwnedWindowDropDownSkip("omnivoice-steps", "engine xtts does not show it")], probe.Skips);
    }
}
