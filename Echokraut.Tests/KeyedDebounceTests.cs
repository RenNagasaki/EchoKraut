using System;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Echokraut.Tests;

public class KeyedDebounceTests
{
    private static readonly CharacterRow A = Row(1, "Alphinaud");
    private static readonly CharacterRow B = Row(2, "Alisaie");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly KeyedDebounce<CharacterRow, float> _debounce;

    public KeyedDebounceTests()
        => _debounce = new KeyedDebounce<CharacterRow, float>(DebounceView.VolumeDelay, _time, CharacterListView.ByCharacterId);

    private static CharacterRow Row(int id, string name, int saved = 0)
        => new(id, name, Genders.Male, NpcRaces.Elezen, ClientLanguage.English, "NPC001", saved, 0, false);

    private KeyedDebounce<string, string> NoteDebounce()
        => new(DebounceView.SearchDelay, _time, StringComparer.OrdinalIgnoreCase);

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
    public void Set_SameCharacterIdWithOtherCounters_IsTheSameCharacter_NoHandBack()
    {
        var reloaded = Row(1, "Alphinaud", saved: 5);
        _debounce.Set(A, 0.4f);

        Assert.Null(_debounce.Set(reloaded, 0.7f));
        Assert.Equal((reloaded, 0.7f), _debounce.Flush());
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

    [Fact]
    public void StringKeys_DueAfterTheSearchDelay_NotBefore()
    {
        var note = NoteDebounce();
        note.Set("Male_Hyur_Alphinaud", "calm");

        _time.Advance(TimeSpan.FromMilliseconds(249));
        Assert.Null(note.Due());

        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(("Male_Hyur_Alphinaud", "calm"), note.Due());
    }

    [Fact]
    public void StringKeys_OtherCaseIsTheSameKey_AnotherKeyHandsBackTheOldValue()
    {
        var note = NoteDebounce();
        note.Set("Male_Hyur_Alphinaud", "calm");

        Assert.Null(note.Set("male_hyur_alphinaud", "calmer"));
        Assert.Equal(("male_hyur_alphinaud", "calmer"), note.Set("Female_Elezen_Ysayle", "bright"));
        Assert.Equal(("Female_Elezen_Ysayle", "bright"), note.Flush());
    }

    [Fact]
    public void IsPendingFor_OnlyThePendingKeyAndOnlyUntilFlushed()
    {
        var note = NoteDebounce();
        Assert.False(note.IsPendingFor("Male_Hyur_Alphinaud"));

        note.Set("Male_Hyur_Alphinaud", "calm");

        Assert.True(note.IsPendingFor("MALE_HYUR_ALPHINAUD"));
        Assert.False(note.IsPendingFor("Female_Elezen_Ysayle"));

        note.Flush();
        Assert.False(note.IsPendingFor("Male_Hyur_Alphinaud"));
    }
}
