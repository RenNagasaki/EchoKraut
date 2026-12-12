using System;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Echokraut.Tests;

public class VolumeDebounceTests
{
    private static readonly CharacterRow A = Row(1, "Alphinaud");
    private static readonly CharacterRow B = Row(2, "Alisaie");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly VolumeDebounce _debounce;

    public VolumeDebounceTests() => _debounce = new VolumeDebounce(_time);

    private static CharacterRow Row(int id, string name)
        => new(id, name, Genders.Male, NpcRaces.Elezen, ClientLanguage.English, "NPC001", 0, 0, false);

    [Fact]
    public void Due_299ms_IsNotDue_300ms_ReturnsTheRowAndValue()
    {
        _debounce.Set(A, 0.8f);

        _time.Advance(TimeSpan.FromMilliseconds(299));
        Assert.Null(_debounce.Due());

        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal((A, 0.8f), _debounce.Due());
        Assert.Null(_debounce.Due());
    }

    [Fact]
    public void Set_SameRowAgain_RestartsTheWindowAndKeepsTheLatestValue()
    {
        _debounce.Set(A, 0.5f);
        _time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Null(_debounce.Set(A, 0.6f));

        _time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Null(_debounce.Due());

        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal((A, 0.6f), _debounce.Due());
    }

    [Fact]
    public void Set_AnotherRowWhileOneIsPending_ReturnsThePendingOneAndKeepsOnlyTheNew()
    {
        _debounce.Set(A, 0.4f);

        var flushed = _debounce.Set(B, 1.5f);

        Assert.Equal((A, 0.4f), flushed);
        Assert.Equal((B, 1.5f), _debounce.Flush());
        Assert.Null(_debounce.Flush());
    }

    [Fact]
    public void Flush_ReturnsThePendingValueOnce_ThenNothing()
    {
        _debounce.Set(A, 1.2f);

        Assert.True(_debounce.HasPending);
        Assert.Equal((A, 1.2f), _debounce.Flush());
        Assert.False(_debounce.HasPending);
        Assert.Null(_debounce.Flush());

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(_debounce.Due());
    }

    [Fact]
    public void Flush_NothingSet_IsNull() => Assert.Null(_debounce.Flush());
}
