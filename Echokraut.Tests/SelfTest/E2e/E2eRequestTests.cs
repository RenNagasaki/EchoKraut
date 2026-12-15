using System;
using Echokraut.Services.SelfTest.E2e;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public class E2eRequestTests
{
    [Fact]
    public void Parse_Minimal_DefaultsToAllSevenEnginesBestFirstAndAllStages()
    {
        var (r, error) = E2eRequest.Parse("""{ "id": "20261122-1", "installRoot": "E:\\EkE2E" }""");

        Assert.Null(error);
        Assert.Equal("20261122-1", r!.Id);
        Assert.Equal(@"E:\EkE2E", r.InstallRoot);
        Assert.Equal(new[] { "omnivoice", "qwen-1.7b", "qwen-0.6b", "xtts", "f5", "pocket", "moss" }, r.Engines);
        Assert.Null(r.Stages);
        Assert.True(r.Includes("anything"));
        Assert.False(r.Includes("restore", explicitOnly: true));
    }

    [Fact]
    public void Parse_Full_KeepsEnginesStagesAndRemote()
    {
        var (r, error) = E2eRequest.Parse("""
            { "id": "a_1", "installRoot": "E:\\EkE2E", "engines": ["xtts", "XTTS", " f5 "],
              "remoteUrl": "https://tts.example.net", "stages": ["preconditions", "checks"] }
            """);

        Assert.Null(error);
        Assert.Equal(new[] { "xtts", "f5" }, r!.Engines);
        Assert.Equal("https://tts.example.net", r.RemoteUrl);
        Assert.True(r.Includes("CHECKS"));
        Assert.False(r.Includes("reload"));
        Assert.True(r.Includes("CHECKS", explicitOnly: true));
    }

    [Theory]
    [InlineData("not json", "not valid JSON")]
    [InlineData("null", "empty")]
    [InlineData("""{ "installRoot": "E:\\x" }""", "\"id\"")]
    [InlineData("""{ "id": "../evil", "installRoot": "E:\\x" }""", "\"id\"")]
    [InlineData("""{ "id": "ok", "installRoot": "E:\\x", "remoteUrl": "ftp://x" }""", "remoteUrl")]
    [InlineData("""{ "id": "ok", "installRoot": "E:\\x", "remoteUrl": "relative/path" }""", "remoteUrl")]
    public void Parse_Invalid_ReturnsReason(string json, string expectedInError)
    {
        var (r, error) = E2eRequest.Parse(json);

        Assert.Null(r);
        Assert.Contains(expectedInError, error);
    }

    [Fact]
    public void Parse_WithoutInstallRoot_ParsesWithAnEmptyRoot()
    {
        // Preconditions decides per host: required with local hosting, refused without it (XIV on Mac).
        Assert.Equal("", E2eRequest.Parse("""{ "id": "mac-1" }""").Request!.InstallRoot);
        Assert.Equal("", E2eRequest.Parse("""{ "id": "mac-1", "installRoot": "  " }""").Request!.InstallRoot);
    }

    [Fact]
    public void Parse_ReloadWaitAbsent_Is60Seconds()
    {
        var r = E2eRequest.Parse("""{ "id": "a" }""").Request!;

        Assert.Equal(60, r.ReloadWaitSeconds);
        Assert.Equal(TimeSpan.FromSeconds(60), r.ReloadWait());
    }

    [Theory]
    [InlineData(30)]
    [InlineData(300)]
    [InlineData(900)]
    public void Parse_ReloadWaitInRange_IsKept(int seconds)
    {
        var (r, error) = E2eRequest.Parse($$"""{ "id": "a", "reloadWaitSeconds": {{seconds}} }""");

        Assert.Null(error);
        Assert.Equal(seconds, r!.ReloadWaitSeconds);
        Assert.Equal(TimeSpan.FromSeconds(seconds), r.ReloadWait());
    }

    [Theory]
    [InlineData("29")]
    [InlineData("901")]
    [InlineData("\"abc\"")]
    [InlineData("60.5")]
    [InlineData("true")]
    public void Parse_ReloadWaitOutOfRangeOrNotAnInteger_FailsNamingTheField(string value)
    {
        var (r, error) = E2eRequest.Parse($$"""{ "id": "a", "reloadWaitSeconds": {{value}} }""");

        Assert.Null(r);
        Assert.Equal("\"reloadWaitSeconds\" must be a whole number of seconds, 30-900.", error);
    }

    [Fact]
    public void StateWrittenBeforeReloadWait_ReadsAs60Seconds()
    {
        var json = """{ "Id": "a", "InstallRoot": "E:\\EkE2E", "Engines": ["xtts"], "RemoteUrl": null, "Stages": null }""";

        var r = System.Text.Json.JsonSerializer.Deserialize<E2eRequest>(json, E2eStateStore.JsonOpts)!;

        Assert.Equal(60, r.ReloadWaitSeconds);
        Assert.Equal(TimeSpan.FromSeconds(60), r.ReloadWait());
    }

    [Fact]
    public void ReloadWait_ZeroFromAnOldState_CountsAsTheDefault()
    {
        var r = E2eRequest.Parse("""{ "id": "a" }""").Request! with { ReloadWaitSeconds = 0 };

        Assert.Equal(TimeSpan.FromSeconds(60), r.ReloadWait());
    }

    [Fact]
    public void Parse_TestWrapper_DefaultsToFalse()
    {
        Assert.False(E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E" }""").Request!.TestWrapper);
        Assert.True(E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E", "testWrapper": true }""").Request!.TestWrapper);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void Parse_BubbleWaitMinutes_InRange_IsKept(int minutes)
    {
        var r = E2eRequest.Parse($$"""{ "id": "a", "installRoot": "E:\\EkE2E", "bubbleWaitMinutes": {{minutes}} }""");
        Assert.Equal(minutes, r.Request!.BubbleWaitMinutes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(-5)]
    public void Parse_BubbleWaitMinutes_OutOfRange_IsRefused(int minutes)
    {
        var r = E2eRequest.Parse($$"""{ "id": "a", "installRoot": "E:\\EkE2E", "bubbleWaitMinutes": {{minutes}} }""");
        Assert.Null(r.Request);
        Assert.Equal("\"bubbleWaitMinutes\" must be 1-30.", r.Error);
    }

    [Fact]
    public void Parse_BubbleWaitMinutes_AbsentByDefault()
    {
        Assert.Null(E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E" }""").Request!.BubbleWaitMinutes);
    }

    [Fact]
    public void Parse_KeepModels_SetOnlyWhenRequested()
    {
        Assert.True(E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E", "keepModels": true }""").Request!.KeepModels);
        Assert.False(E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E" }""").Request!.KeepModels);
    }

    [Fact]
    public void Parse_WrapperVersion_IsTrimmedAndAbsentByDefault()
    {
        Assert.Null(E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E" }""").Request!.WrapperVersion);
        Assert.Equal("0.0.1.9", E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E", "wrapperVersion": " 0.0.1.9 " }""").Request!.WrapperVersion);
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("0.0.1.9/../x")]
    [InlineData("v0.0.1.9")]
    [InlineData("1")]
    public void Parse_WrapperVersion_NotATag_IsRejected(string tag)
    {
        var (r, error) = E2eRequest.Parse($$"""{ "id": "a", "installRoot": "E:\\EkE2E", "wrapperVersion": "{{tag}}" }""");

        Assert.Null(r);
        Assert.Equal("\"wrapperVersion\" must be a release tag like 0.0.1.9.", error);
    }

    [Fact]
    public void Parse_WrapperVersionWithTestWrapper_IsRejected()
    {
        var (r, error) = E2eRequest.Parse("""{ "id": "a", "installRoot": "E:\\EkE2E", "wrapperVersion": "0.0.1.9", "testWrapper": true }""");

        Assert.Null(r);
        Assert.Contains("exclude each other", error);
    }

    [Fact]
    public void ForReport_HidesTheRemoteUrl()
    {
        var (r, _) = E2eRequest.Parse("""{ "id": "x1", "installRoot": "E:\\EkE2E", "remoteUrl": "https://secret.example.net" }""");

        Assert.Equal("<remote>", r!.ForReport().RemoteUrl);
        Assert.Null((r with { RemoteUrl = null }).ForReport().RemoteUrl);
    }
}
