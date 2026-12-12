using System;
using Echokraut.Windows.Native;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Echokraut.Tests;

public class ResetConfirmTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ResetConfirm _confirm;

    public ResetConfirmTests()
    {
        _confirm = new ResetConfirm(_time);
    }

    [Fact]
    public void FirstPress_Arms()
    {
        Assert.Equal((ResetConfirm.Outcome.Arm, true), (_confirm.Press(), _confirm.Armed));
    }

    [Fact]
    public void SecondPressWithinFiveSeconds_RunsAndDisarms()
    {
        _confirm.Press();
        _time.Advance(TimeSpan.FromSeconds(4));

        Assert.Equal((ResetConfirm.Outcome.Run, false), (_confirm.Press(), _confirm.Armed));
    }

    [Fact]
    public void SecondPressAfterFiveSeconds_ArmsAgain()
    {
        _confirm.Press();
        _time.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal((ResetConfirm.Outcome.Arm, true), (_confirm.Press(), _confirm.Armed));
    }

    [Fact]
    public void PressAfterARun_ArmsAgain()
    {
        _confirm.Press();
        _confirm.Press();

        Assert.Equal(ResetConfirm.Outcome.Arm, _confirm.Press());
    }

    [Fact]
    public void DisarmBetweenArmAndPress_NextPressOnlyArms()
    {
        _confirm.Press();
        _time.Advance(TimeSpan.FromSeconds(1));
        _confirm.Disarm();

        Assert.Equal(ResetConfirm.Outcome.Arm, _confirm.Press());
    }

    [Fact]
    public void ExpireIfDue_IsTrueExactlyOnceAfterFiveSeconds()
    {
        _confirm.Press();
        _time.Advance(TimeSpan.FromSeconds(4));
        var at4 = _confirm.ExpireIfDue();
        _time.Advance(TimeSpan.FromSeconds(2));
        var at6 = _confirm.ExpireIfDue();
        var again = _confirm.ExpireIfDue();

        Assert.Equal((false, true, false, false), (at4, at6, again, _confirm.Armed));
    }

    [Fact]
    public void ExpireIfDue_WhenNotArmed_IsFalse()
    {
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.False(_confirm.ExpireIfDue());
    }
}
