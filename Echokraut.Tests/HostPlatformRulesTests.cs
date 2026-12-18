using System.Collections.Generic;
using System.Runtime.InteropServices;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class HostPlatformRulesTests
{
    [Fact]
    public void Windows_SupportsLocalHosting_AndHasAGpu_WithoutProbing()
    {
        var probes = new List<string>();

        Assert.True(HostPlatformRules.LocalHostingSupported(OSPlatform.Windows));
        Assert.True(HostPlatformRules.GpuAvailable(OSPlatform.Windows, p => { probes.Add(p); return false; }));
        Assert.Empty(probes);
    }

    [Fact]
    public void MacOs_HasNoLocalHosting_AndNoGpu_WithoutProbing()
    {
        var probes = new List<string>();

        Assert.False(HostPlatformRules.LocalHostingSupported(OSPlatform.OSX));
        Assert.False(HostPlatformRules.GpuAvailable(OSPlatform.OSX, p => { probes.Add(p); return true; }));
        Assert.Empty(probes);
    }

    [Theory]
    [InlineData(@"Z:\proc\driver\nvidia\version")]
    [InlineData(@"Z:\dev\nvidia0")]
    [InlineData(@"Z:\sys\class\kfd")]
    [InlineData(@"Z:\dev\kfd")]
    public void Linux_HasAGpu_WhenOneProbePathExists(string present)
    {
        Assert.True(HostPlatformRules.GpuAvailable(OSPlatform.Linux, p => p == present));
    }

    [Fact]
    public void Linux_HasNoGpu_WhenNoProbePathExists_ButSupportsLocalHosting()
    {
        Assert.False(HostPlatformRules.GpuAvailable(OSPlatform.Linux, _ => false));
        Assert.True(HostPlatformRules.LocalHostingSupported(OSPlatform.Linux));
    }

    [Fact]
    public void UnknownHost_HasNoGpu()
    {
        Assert.False(HostPlatformRules.GpuAvailable(OSPlatform.FreeBSD, _ => true));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public void LocalModeEnabled_NeedsSupportAndUnlockedModes(bool modeLocked, bool supported, bool expected)
    {
        Assert.Equal(expected, HostPlatformRules.LocalModeEnabled(modeLocked, supported));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Hint_ShowsOnlyWithoutLocalHosting(bool supported, bool expected)
    {
        Assert.Equal(expected, HostPlatformRules.ShowsLocalUnsupportedHint(supported));
    }

    [Fact]
    public void NewTexts_AreTranslated()
    {
        LocAssert.Translated(HostPlatformRules.LocKeys);
    }
}
