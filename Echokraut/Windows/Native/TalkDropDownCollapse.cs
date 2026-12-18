using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using Echotools.UI;

namespace Echokraut.Windows.Native;

/// <summary>
/// Collapses the Talk toolbar's open dropdowns before the game's <c>Talk</c> addon hides or finalizes (plan
/// 2026-12-13-dropdown-collapse-on-hide): an open dropdown keeps its popup and collision node on the Talk root.
/// KamiToolKit's <c>AddonController</c> runs its own PreFinalize listener (the toolbar's node disposal) before this
/// one, so the disposal collapses as well. Framework thread (lifecycle events run there).
/// </summary>
public sealed class TalkDropDownCollapse : IDisposable
{
    public const string AddonName = "Talk";

    private readonly IAddonLifecycle _lifecycle;
    private readonly DropDownRegistry _dropDowns;
    private readonly object _owner;
    private readonly Action<DropDownCollapseResult> _collapsedByHide;

    /// <param name="collapsedByHide">Runs after a collapse this listener caused, with its result (the toolbar's hide side effects).</param>
    public TalkDropDownCollapse(IAddonLifecycle lifecycle, DropDownRegistry dropDowns, object owner,
        Action<DropDownCollapseResult> collapsedByHide)
    {
        _lifecycle = lifecycle;
        _dropDowns = dropDowns;
        _owner = owner;
        _collapsedByHide = collapsedByHide;
        _lifecycle.RegisterListener(AddonEvent.PreHide, AddonName, OnLifecycle);
        _lifecycle.RegisterListener(AddonEvent.PreFinalize, AddonName, OnLifecycle);
    }

    public void Dispose()
    {
        _lifecycle.UnregisterListener(AddonEvent.PreHide, AddonName, OnLifecycle);
        _lifecycle.UnregisterListener(AddonEvent.PreFinalize, AddonName, OnLifecycle);
    }

    private void OnLifecycle(AddonEvent type, AddonArgs args) => Handle(type);

    internal void Handle(AddonEvent type)
    {
        if (type is not (AddonEvent.PreHide or AddonEvent.PreFinalize)) return;
        if (_dropDowns.Open(_owner).Count == 0) return;
        _collapsedByHide(_dropDowns.CollapseOpen(_owner));
    }
}

/// <summary>
/// The Talk toolbar's dropdown flags: open, a click to swallow, audio paused while open. Pure transitions of a collapse.
/// </summary>
internal readonly record struct TalkDropDownState(bool IsOpen, bool SuppressNextAdvance, bool PausedForDropDown)
{
    /// <summary>A pick or outside click collapsed it: the click that did it must not advance the dialogue.</summary>
    public TalkDropDownState AfterClickCollapse() => this with { IsOpen = false, SuppressNextAdvance = true };

    /// <summary>
    /// The Talk addon hid or finalized: no click is pending, so the next dialogue's first click advances; paused audio
    /// belongs to the line that is gone and is stopped, not resumed.
    /// </summary>
    public TalkHideCollapse AfterHideCollapse() =>
        new(new TalkDropDownState(false, false, false), StopPausedAudio: PausedForDropDown);

    /// <summary>
    /// The toolbar row was switched off while the Talk addon stays: no click is pending, and paused audio belongs to the
    /// line still shown, so it resumes.
    /// </summary>
    public TalkRowHideCollapse AfterRowHideCollapse() =>
        new(new TalkDropDownState(false, false, false), ResumePausedAudio: PausedForDropDown);

    /// <summary>
    /// A dialogue-advancing click or confirm input on the Talk addon. Consumed = it belongs to our own UI: it must
    /// neither advance the dialogue nor cancel the line. An open dropdown collapses on a click outside the toolbar,
    /// and that click is consumed too.
    /// </summary>
    public TalkClickRoute RouteClick(bool insideOwnedWindow, bool toolbarVisible, bool onToolbar)
    {
        if (insideOwnedWindow) return new(this, Consumed: true, CollapseDropDown: false);
        if (!toolbarVisible) return new(this, Consumed: false, CollapseDropDown: false);

        var collapse = IsOpen && !SuppressNextAdvance && !onToolbar;
        var after = collapse ? AfterClickCollapse() : this;
        var consumed = onToolbar || after.SuppressNextAdvance || after.IsOpen;
        return new(consumed ? after with { SuppressNextAdvance = false } : after, consumed, collapse);
    }
}

internal readonly record struct TalkClickRoute(TalkDropDownState State, bool Consumed, bool CollapseDropDown);

internal readonly record struct TalkHideCollapse(TalkDropDownState State, bool StopPausedAudio);

internal readonly record struct TalkRowHideCollapse(TalkDropDownState State, bool ResumePausedAudio);
