using System.Collections.Generic;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// Rules behind the engine dropdown: every published engine is listed, but only the ones the
/// installed wrapper can actually run may be picked.
/// </summary>
public class TtsEngineAvailabilityTests
{
    private const string Format = "{0} (from wrapper version {1})";

    private static List<TtsEngineInfo> Catalog() =>
    [
        new() { Id = "xtts", Name = "XTTS", MinVersion = "0.0.0.1" },
        new() { Id = "f5",   Name = "F5",   MinVersion = "0.0.0.1" },
        new() { Id = "moss", Name = "MOSS", MinVersion = "0.0.0.3" },
    ];

    [Fact]
    public void TooOldWrapper_ListsTheEngineButBlocksIt()
    {
        var options = TtsEngineAvailability.Build(Catalog(), "0.0.0.2", localInstall: true, Format);

        Assert.Equal(3, options.Count);
        Assert.True(options[0].Available);
        Assert.True(options[1].Available);
        var moss = options[2];
        Assert.False(moss.Available);
        Assert.Equal("MOSS (from wrapper version 0.0.0.3)", moss.Label);
        Assert.Equal("0.0.0.3", moss.MinVersion);
    }

    [Fact]
    public void NewEnoughWrapper_MakesTheEngineSelectableAndDropsTheSuffix()
    {
        var options = TtsEngineAvailability.Build(Catalog(), "0.0.0.3", localInstall: true, Format);

        var moss = options[2];
        Assert.True(moss.Available);
        Assert.Equal("MOSS", moss.Label);
    }

    [Fact]
    public void WithoutALocalInstall_EverythingIsOffered()
    {
        // Nothing on disk to be too old: a fresh install gets the newest wrapper, and a remote
        // server's engine is fixed by its operator.
        var options = TtsEngineAvailability.Build(Catalog(), installedVersion: "", localInstall: false, Format);

        Assert.All(options, o => Assert.True(o.Available));
    }

    [Fact]
    public void ConfiguredEngineMissingFromTheCatalog_IsStillListed()
    {
        // The dropdown has to be able to show what is actually configured, even after an engine is
        // dropped from the catalog — otherwise it would silently display someone else's engine.
        var options = TtsEngineAvailability.Build(Catalog(), "0.0.0.9", localInstall: true, Format, "vall-e");

        Assert.Contains(options, o => o.Id == "vall-e" && o.Available);
    }

    [Fact]
    public void EmptyCatalog_YieldsOnlyTheConfiguredEngine()
    {
        var options = TtsEngineAvailability.Build([], "0.0.0.2", localInstall: true, Format, "xtts");

        Assert.Single(options);
        Assert.Equal("xtts", options[0].Id);
    }

    [Fact]
    public void BlankIdsAndDuplicates_AreIgnored()
    {
        List<TtsEngineInfo> catalog =
        [
            new() { Id = "", Name = "ghost", MinVersion = "0.0.0.1" },
            new() { Id = "xtts", Name = "XTTS", MinVersion = "0.0.0.1" },
            new() { Id = "xtts", Name = "XTTS (dupe)", MinVersion = "9.9.9.9" },
        ];

        var options = TtsEngineAvailability.Build(catalog, "0.0.0.2", localInstall: true, Format);

        Assert.Single(options);
        Assert.Equal("XTTS", options[0].Label); // first entry wins
    }

    [Fact]
    public void MissingName_FallsBackToTheId()
    {
        List<TtsEngineInfo> catalog = [new() { Id = "moss", Name = "", MinVersion = "0.0.0.1" }];

        var options = TtsEngineAvailability.Build(catalog, "0.0.0.2", localInstall: true, Format);

        Assert.Equal("moss", options[0].Label);
    }

    [Fact]
    public void LabelLookup_RoundTripsBothWays()
    {
        var options = TtsEngineAvailability.Build(Catalog(), "0.0.0.2", localInstall: true, Format);

        var label = TtsEngineAvailability.LabelFor(options, "f5");
        Assert.Equal("F5", label);
        Assert.Equal("f5", TtsEngineAvailability.FromLabel(options, label)?.Id);
        Assert.Null(TtsEngineAvailability.FromLabel(options, "no such label"));
    }

    [Fact]
    public void LabelFor_UnknownId_FallsBackToTheIdItself()
    {
        var options = TtsEngineAvailability.Build(Catalog(), "0.0.0.2", localInstall: true, Format);

        Assert.Equal("whisper", TtsEngineAvailability.LabelFor(options, "whisper"));
    }
}
