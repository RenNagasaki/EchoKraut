using System;
using System.Globalization;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Windows.E2eUi;
using Echotools.UI;

namespace Echokraut.Windows.Native;

/// <summary>
/// What the E2E stage <c>ui</c> runs on the Characters tab (registered in <c>NativeConfigWindow.E2eSweep.cs</c>):
/// level-selecting view steps, read-only page fields and the stage-owned actions. The set actions go the page's own
/// path (the pending pick the dropdown callback stores, the slider handler), never the service directly.
/// Framework thread (the probe runs there).
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private void SelectCharactersTab() => SelectTop(DeveloperModeView.CharactersTab);

    private void ShowCharactersListForSweep()
    {
        SelectCharactersTab();
        ShowCharactersList();
    }

    private IListScrollView? CharactersListScroll() =>
        _charListView == null ? null : new LevelScrollView(_charListView, ShowCharactersListForSweep);

    private IListScrollView? CharacterClipsScroll() =>
        _pageClipListView == null ? null : new LevelScrollView(_pageClipListView, ShowPageForSweep);

    private void ShowPageForSweep() => ShowCharacterPageForSweep();

    private void OpenShowDropDown()
    {
        ShowCharactersListForSweep();
        _charShowDropDown?.Uncollapse(false);
    }

    private void OpenQuestsDropDown()
    {
        ShowCharactersListForSweep();
        _charQuestsDropDown?.Uncollapse(false);
    }

    private void CloseCharacterFilterDropDowns()
    {
        CollapseDropDown(_charShowDropDown);
        CollapseDropDown(_charQuestsDropDown);
    }

    /// <summary>Selects the tab and shows a page: the shown one, else the first listed character's. False for an empty list.</summary>
    private bool ShowCharacterPageForSweep()
    {
        SelectCharactersTab();
        if (ShownCharacter != null) return true;
        return _charFiltered.Count > 0 && OpenCharacterPage(_charFiltered[0], _charFiltered);
    }

    private bool BackToCharactersForSweep()
    {
        if (!ShowCharacterPageForSweep()) return false;
        ShowCharactersList();
        return true;
    }

    private bool PreviousCharacterForSweep() => NeighborForSweep(-1);

    private bool NextCharacterForSweep() => NeighborForSweep(1);

    private bool NeighborForSweep(int delta)
    {
        if (!ShowCharacterPageForSweep()) return false;
        ShowPageNeighbor(delta);
        return ShownCharacter != null;
    }

    /// <summary>Refused until the page's clip groups are loaded (they load off the frame thread after the page opens).</summary>
    private bool ToggleFirstGroupForSweep()
    {
        if (!ShowCharacterPageForSweep() || _pageCollapsed == null || _pageGroups.Count == 0) return false;
        TogglePageGroup(_pageGroups[0].QuestType);
        return true;
    }

    private bool ToggleAdvancedForSweep()
    {
        if (!ShowCharacterPageForSweep()) return false;
        _pageAdvanced = !_pageAdvanced;
        LayoutPageLeft(DeveloperModeView.ShowsDevControls(_config));
        return true;
    }

    private bool OpenFirstClipTextForSweep()
    {
        if (!ShowCharacterPageForSweep() || _pageClipList == null || _pageClipListView == null) return false;
        var options = _pageClipList.Options;
        for (var i = Math.Max(0, _pageClipListView.FirstVisible); i < options.Count; i++)
        {
            if (options[i].Clip is not { } clip) continue;
            OnPageClipFullText(clip);
            return true;
        }
        return false;
    }

    // ── Read-only page fields ────────────────────────────────────────────────

    private bool PageShown() => ShownCharacter != null;

    private bool PageVoiceEnabled() => PageShown() && NodeState.IsEnabled(_pageVoiceDropDown);

    private bool PageIdentityEnabled() => PageShown() && NodeState.IsEnabled(_pageRaceDropDown);

    /// <summary>The voice dropdown's label (what the set-voice action takes).</summary>
    private string? ShownVoice() => PageShown() ? _pageVoiceDropDown?.SelectedOption : null;

    /// <summary>The effective race as enum name (what the set-race action takes), not the "(game)"-marked label.</summary>
    private string? ShownRace() => PageShown() ? _pageRaceOptions?.ValueFor(_pageRaceDropDown?.SelectedOption)?.ToString() : null;

    private string? ShownGender() => PageShown() ? _pageGenderOptions?.ValueFor(_pageGenderDropDown?.SelectedOption)?.ToString() : null;

    private string? ShownVolume() => PageShown() ? _pageVolumeSlider?.Value.ToString(CultureInfo.InvariantCulture) : null;

    private string? ShownEnabled() => PageShown() && _pageEnabledCheck != null ? (_pageEnabledCheck.IsChecked ? "on" : "off") : null;

    // ── Stage-owned actions ──────────────────────────────────────────────────

    /// <summary>Opens the page of the mapped NPC of that name (client language) the way Home's button does.</summary>
    private bool OpenCharacterByName(string name)
    {
        var language = _clientState.ClientLanguage;
        var npc = _npcData.MappedNpcs.FirstOrDefault(n => n.Name == name && n.Language == language);
        if (npc == null) return false;
        _openCharacter(new CharacterTarget(npc, false, name), MainWindowOpener.HomeEditCharacter);
        return true;
    }

    private bool SetCharacterVoiceForStage(string label)
    {
        if (!PageShown() || !_config.HasLiveGeneration || _pageVoiceOptions?.Labels.Contains(label) != true) return false;
        OnPageVoicePicked(label);
        return true;
    }

    private bool SetCharacterRaceForStage(string name)
    {
        if (!PageShown() || !_config.HasLiveGeneration || _pageRaceOptions is not { } options
            || !Enum.TryParse<NpcRaces>(name, out var race) || !options.Values.Contains(race)) return false;
        OnPageRacePicked(options.LabelFor(race));
        return true;
    }

    private bool SetCharacterGenderForStage(string name)
    {
        if (!PageShown() || !_config.HasLiveGeneration || _pageGenderOptions is not { } options
            || !Enum.TryParse<Genders>(name, out var gender) || !options.Values.Contains(gender)) return false;
        OnPageGenderPicked(options.LabelFor(gender));
        return true;
    }

    /// <summary>The slider path with the value, then the debounce flushed so the stage reads the stored value.</summary>
    private bool SetCharacterVolumeForStage(string arg)
    {
        if (!PageShown() || _pageVolumeSlider == null
            || !int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent)
            || percent is < 0 or > 200) return false;
        _pageVolumeSlider.SetValueSilent(percent);
        OnPageVolumeChanged(percent);
        FlushPageVolume();
        return true;
    }

    /// <summary>
    /// The Talk toolbar path for a line of that speaker: a mapped NPC or player of the client language, else an
    /// unknown NPC (the list then searches for the name).
    /// </summary>
    private bool OpenToolbarCharacterForStage(string name)
    {
        var language = _clientState.ClientLanguage;
        var speaker = _npcData.MappedNpcs.FirstOrDefault(n => n.Name == name && n.Language == language)
                      ?? _npcData.MappedPlayers.FirstOrDefault(n => n.Name == name && n.Language == language)
                      ?? new NpcMapData(ObjectKind.EventNpc) { Name = name, Language = language };
        _openCharacterFor(new VoiceMessage { Speaker = speaker, Language = language });
        return true;
    }
}
