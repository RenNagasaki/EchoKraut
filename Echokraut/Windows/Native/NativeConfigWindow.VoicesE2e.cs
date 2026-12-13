using System;
using System.Globalization;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Windows.E2eUi;
using Echotools.UI;
using KamiToolKit.UI.Nodes.ComponentNode;

namespace Echokraut.Windows.Native;

/// <summary>
/// What the E2E stage <c>ui</c> runs on the Voices tab (ids in <c>NativeConfigWindow.E2eSweep.cs</c>): level-selecting
/// view steps, read-only voice page fields, the sample button state and the stage-owned actions. The set action goes
/// the page's own handlers, never the service directly. Framework thread (the probe runs there).
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private void AddVoicesSweep(E2eSweepSteps steps)
    {
        steps.Add(VoicesTabStep, SelectVoicesTab);
        steps.List(VoicesListName, VoicesListScroll());
        steps.Type(VoiceSearchControl, _vsUnifiedSearch);
        steps.Guarded(VoicePageStep, ShowVoicePageForSweep);
        steps.Guarded(VoiceBackStep, BackToVoicesForSweep);
        steps.Guarded(VoicePreviousStep, () => VoiceNeighborForSweep(-1));
        steps.Guarded(VoiceNextStep, () => VoiceNeighborForSweep(1));
        steps.Add(VoiceSourcesStep, ShowVoiceSourcesForSweep);
        steps.Add(VoiceSourcesBackStep, BackFromVoiceSourcesForSweep);
        steps.Add(VoiceSourcesScrollEndStep, () => ScrollVoiceSourcesForSweep(int.MaxValue));
        steps.Add(VoiceSourcesScrollStartStep, () => ScrollVoiceSourcesForSweep(0));

        steps.ReadOnly(VoicePageHeaderControl, () => VoicePageShown() ? _vpgHeaderFull : null, VoicePageShown)
            .ReadOnly(VoicePagePositionControl, () => VoicePageShown() ? _vpgPositionShown : null, VoicePageShown)
            .ReadOnly(VoicePageKeyControl, () => ShownVoiceKey, VoicePageShown)
            .ReadOnly(VoicePageEnabledControl, () => ShownCheck(_vpgEnabledCheck), () => VoicePageEnabled(_vpgEnabledCheck))
            .ReadOnly(VoicePageRandomControl, () => ShownCheck(_vpgRandomCheck), () => VoicePageEnabled(_vpgRandomCheck))
            .ReadOnly(VoicePageNarratorControl, () => ShownCheck(_vpgNarratorCheck), () => VoicePageEnabled(_vpgNarratorCheck))
            .ReadOnly(VoicePageAdultControl, () => ShownCheck(_vpgAdultCheck), () => VoicePageEnabled(_vpgAdultCheck))
            .ReadOnly(VoicePageChildControl, () => ShownCheck(_vpgChildCheck), () => VoicePageEnabled(_vpgChildCheck))
            .ReadOnly(VoicePageElderControl, () => ShownCheck(_vpgElderCheck), () => VoicePageEnabled(_vpgElderCheck))
            .ReadOnly(VoicePageAllRacesControl, () => ShownCheck(_vpgAllRacesCheck), () => VoicePageEnabled(_vpgAllRacesCheck))
            .ReadOnly(VoicePageNoteControl, () => VoicePageShown() ? _vpgNoteInput?.String.ExtractText() : null, VoicePageShown)
            .ReadOnly(VoicePageVolumeControl,
                () => VoicePageShown() ? _vpgVolumeSlider?.Value.ToString(CultureInfo.InvariantCulture) : null, VoicePageShown)
            .ReadOnly(VoicePageGendersControl, () => VoicePageShown() ? CheckedNames(Constants.GENDERLIST, _vpgGenderChecks) : null, VoicePageShown)
            .ReadOnly(VoicePageRacesControl, () => VoicePageShown() ? CheckedNames(Constants.RACELIST, _vpgRaceChecks) : null, VoicePageShown);
        steps.Button(VoiceSampleControl, _vpgSample?.Node);

        // The build button's state is read after a reload (plan › C3).
        steps.Button("gv-build", _gvBuildButton);
        steps.Button(VoicePackButtonControl, _vpButton);
        steps.Action(VoicePackDownloadStep, OnVoicePackClick);
        steps.GuardedAction(VoicePackConfirmStep, () =>
        {
            if (_vpConfirmWindow is not { IsOpen: true } confirm) return false;
            confirm.RequestConfirm();
            return true;
        });

        steps.GuardedCommand(Services.OwnedWindowActions.VoicePageOpenPrefix, OpenVoicePageForStage);
        steps.GuardedCommand(Services.OwnedWindowActions.VoicePageSetPrefix, SetVoicePageFieldForStage);
    }

    private void SelectVoicesTab() => SelectTop(DeveloperModeView.VoicesTab);

    private void ShowVoicesListForSweep()
    {
        SelectVoicesTab();
        ShowVoicesList();
        // A search typed while another tab was shown rebuilds on the next frame and would reset a scroll made now.
        BuildVoicesIfPending();
    }

    private IListScrollView? VoicesListScroll() =>
        _vsVoiceListView == null ? null : new LevelScrollView(_vsVoiceListView, ShowVoicesListForSweep);

    /// <summary>Selects the tab and shows a voice page: the shown one, else the first listed voice's. False for an empty list.</summary>
    private bool ShowVoicePageForSweep()
    {
        SelectVoicesTab();
        if (ShownVoiceKey != null) return true;
        var keys = ShownVoiceKeys();
        return keys.Count > 0 && OpenVoicePage(keys[0], keys);
    }

    private bool BackToVoicesForSweep()
    {
        if (!ShowVoicePageForSweep()) return false;
        ShowVoicesList();
        return true;
    }

    private bool VoiceNeighborForSweep(int delta)
    {
        if (!ShowVoicePageForSweep()) return false;
        ShowVoiceNeighbor(delta);
        return ShownVoiceKey != null;
    }

    private void ShowVoiceSourcesForSweep()
    {
        SelectVoicesTab();
        OpenVoiceSources();
    }

    private void BackFromVoiceSourcesForSweep()
    {
        ShowVoiceSourcesForSweep();
        ShowVoicesList();
    }

    private void ScrollVoiceSourcesForSweep(int position)
    {
        ShowVoiceSourcesForSweep();
        ScrollVoiceSources(position);
    }

    // ── Read-only page fields ────────────────────────────────────────────────

    private bool VoicePageShown() => ShownVoiceKey != null;

    private bool VoicePageEnabled(CheckboxNode? node) => VoicePageShown() && NodeState.IsEnabled(node);

    private string? ShownCheck(CheckboxNode? node) => VoicePageShown() && node != null ? (node.IsChecked ? "on" : "off") : null;

    /// <summary>The ticked values as enum names in list order, comma-joined (the format of <see cref="VoicePageView.GendersText"/>).</summary>
    private static string CheckedNames<T>(System.Collections.Generic.IReadOnlyList<T> values, CheckboxNode?[] checks)
        => string.Join(",", values.Where((_, i) => i < checks.Length && checks[i]?.IsChecked == true));

    // ── Stage-owned actions ──────────────────────────────────────────────────

    /// <summary>Opens the voice's page from the list with the search cleared; previous/next walk the whole list.</summary>
    private bool OpenVoicePageForStage(string key)
    {
        var keys = VoiceListView.Filter(_npcData.GetEchokrautVoices(), "").Select(v => v.BackendVoice).ToList();
        if (VoicePageView.IndexOf(keys, key) < 0) return false;
        SelectVoicesTab();
        _vsUnifiedSearch?.SetValueSilent("");
        _vsUnifiedFilter = "";
        _vsVoicesNeedRebuild = true;
        return OpenVoicePage(key, keys);
    }

    /// <summary><c>&lt;field&gt;=&lt;value&gt;</c> through the page's own handler, then the debounces flushed so the value is stored.</summary>
    private bool SetVoicePageFieldForStage(string arg)
    {
        var split = arg.IndexOf('=');
        if (!VoicePageShown() || split <= 0) return false;
        var field = arg[..split];
        var value = arg[(split + 1)..];
        var ran = field switch
        {
            "note" => RunNoteForStage(value),
            "volume" => RunVolumeForStage(value),
            _ => bool.TryParse(value, out var on) && RunCheckForStage(field, on),
        };
        if (ran) FlushVoiceEdits();
        return ran;
    }

    private bool RunCheckForStage(string field, bool on)
    {
        if (field.StartsWith("gender:", StringComparison.Ordinal))
            return Enum.TryParse<Genders>(field["gender:".Length..], out var gender)
                   && Click(CheckAt(Constants.GENDERLIST, _vpgGenderChecks, gender), on, v => OnVoicePageGender(gender, v));
        if (field.StartsWith("race:", StringComparison.Ordinal))
            return Enum.TryParse<NpcRaces>(field["race:".Length..], out var race)
                   && Click(CheckAt(Constants.RACELIST, _vpgRaceChecks, race), on, v => OnVoicePageRace(race, v));
        return field switch
        {
            "enabled" => Click(_vpgEnabledCheck, on, OnVoicePageEnabled),
            "random" => Click(_vpgRandomCheck, on, OnVoicePageRandom),
            "narrator" => Click(_vpgNarratorCheck, on, OnVoicePageNarrator),
            "adult" => Click(_vpgAdultCheck, on, v => OnVoicePageBodyType(BodyType.Adult, v)),
            "child" => Click(_vpgChildCheck, on, v => OnVoicePageBodyType(BodyType.Child, v)),
            "elder" => Click(_vpgElderCheck, on, v => OnVoicePageBodyType(BodyType.Elder, v)),
            "all-races" => Click(_vpgAllRacesCheck, on, OnVoicePageAllRaces),
            _ => false,
        };
    }

    private static CheckboxNode? CheckAt<T>(System.Collections.Generic.IReadOnlyList<T> values, CheckboxNode?[] checks, T value)
    {
        for (var i = 0; i < values.Count && i < checks.Length; i++)
            if (Equals(values[i], value)) return checks[i];
        return null;
    }

    /// <summary>What a click on the checkbox does: the box shows the value, then its handler runs.</summary>
    private static bool Click(CheckboxNode? node, bool on, Action<bool> handler)
    {
        if (node == null) return false;
        node.SetValueSilent(on);
        handler(on);
        return true;
    }

    private bool RunNoteForStage(string text)
    {
        if (_vpgNoteInput == null || text.Length > Services.VoiceEditService.MaxNoteLength) return false;
        _vpgNoteInput.SetValueSilent(text);
        OnVoicePageNoteInput(text);
        return true;
    }

    private bool RunVolumeForStage(string arg)
    {
        if (_vpgVolumeSlider == null
            || !int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent)
            || percent is < 0 or > VoiceListView.SliderMax) return false;
        _vpgVolumeSlider.SetValueSilent(percent);
        OnVoicePageVolumeChanged(percent);
        return true;
    }
}
