using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Echokraut.Services;
using KamiToolKit.UI.Nodes.ComponentNode;

namespace Echokraut.Windows.E2eUi;

/// <summary>
/// A window that offers the E2E stage <c>ui</c> a set of named steps it may run like clicks (plan
/// <c>docs/plans/ingame-e2e.md</c> › B5). Only steps WITHOUT a side effect belong here (user decision
/// 2026-11-25): tabs, dropdown open/close (never a pick), list end/start, a full-text popup, buttons that only show or test something.
/// Built on request, so the nodes the steps reach exist (after <c>OnSetup</c>).
/// </summary>
internal interface IE2eSweepable
{
    E2eSweepSteps SweepSteps();
}

/// <summary>
/// A window that shows data as it is (log rows in English by rule): the texts below these nodes are no labels of its
/// own, so the E2E check for missing translations skips them. Framework thread only, like the snapshot.
/// </summary>
internal interface IE2eVerbatimTexts
{
    IReadOnlySet<nint> VerbatimRoots();
}

/// <summary>One declared switch of a dropdown case: <see cref="Run"/> false = refused (nothing to switch to).</summary>
internal sealed record DropDownSwitch(string Id, Func<bool> Run)
{
    public static DropDownSwitch Of(string id, Action run) => new(id, () => { run(); return true; });
}

/// <summary>What a sweep case needs from a dropdown; the probe reads the two native node pointers.</summary>
internal interface ISweepDropDown
{
    void Open();
    void Close();
    /// <summary>The dropdown's own native node (0 once disposed).</summary>
    nint Node { get; }
    /// <summary>Its full-window <c>DropDownFocusCollisionNode</c> (0 once disposed).</summary>
    nint FocusCollisionNode { get; }
}

internal sealed class SweepDropDown<T>(DropDownNode<T> node) : ISweepDropDown
{
    public void Open() => node.Uncollapse(false);
    public void Close() => node.Collapse(false);
    public nint Node => node;
    public nint FocusCollisionNode => node.DropDownFocusCollisionNode;
}

/// <summary>Ordered name → action list with helpers for the node kinds the sweep presses.</summary>
internal sealed class E2eSweepSteps
{
    private readonly List<(string Name, Func<bool> Run)> _steps = [];
    private readonly List<(string Name, Func<bool> Run)> _actions = [];
    private readonly List<(Func<OwnedWindowControl> Control, Func<string, bool> Run)> _controls = [];
    private readonly List<(string Prefix, Func<string, bool> Run)> _commands = [];
    private readonly List<OwnedWindowDropDownCase> _cases = [];
    private readonly List<OwnedWindowDropDownSkip> _skips = [];
    private readonly Dictionary<string, ISweepDropDown> _dropDowns = new(StringComparer.Ordinal);

    public const string PickPrefix = "pick:";
    public const string SlidePrefix = "slide:";
    public const string TypePrefix = "type:";

    /// <summary>The dropdowns that may be picked, the sliders, inputs, buttons and lists (probe <c>Controls</c>, plan › C1).</summary>
    public IReadOnlyList<OwnedWindowControl> Controls => _controls.ConvertAll(c => c.Control());

    public static string PickStep(string name, int index) => $"{PickPrefix}{name}:{index.ToString(CultureInfo.InvariantCulture)}";
    public static string TypeStep(string name, string text) => $"{TypePrefix}{name}={text}";
    public static string SlideStep(string name, int value) => $"{SlidePrefix}{name}={value.ToString(CultureInfo.InvariantCulture)}";

    public IReadOnlyList<string> Names => _steps.ConvertAll(s => s.Name);

    public E2eSweepSteps Add(string name, Action? run)
    {
        if (run != null) _steps.Add((name, () => { run(); return true; }));
        return this;
    }

    /// <summary>
    /// A side-effect-free step like <see cref="Add"/> (listed in <see cref="Names"/>) that may refuse: false makes
    /// <see cref="Run"/> report it as not run (a page step while the list it opens from is empty).
    /// </summary>
    public E2eSweepSteps Guarded(string name, Func<bool>? run)
    {
        if (run != null) _steps.Add((name, run));
        return this;
    }

    /// <summary>
    /// A step WITH a side effect (a click that changes something), runnable by name like a step but never listed in
    /// <see cref="Names"/>, so the sweep never presses it. Only stages that own the consequence call it by name
    /// (<c>wrapper-mixed</c>, plan › B8).
    /// </summary>
    public E2eSweepSteps Action(string name, Action? run)
    {
        if (run != null) _actions.Add((name, () => { run(); return true; }));
        return this;
    }

    /// <summary>Like <see cref="Action(string, System.Action?)"/>, but the click may refuse: false makes <see cref="Run"/> report the step as not run.</summary>
    public E2eSweepSteps GuardedAction(string name, Func<bool>? run)
    {
        if (run != null) _actions.Add((name, run));
        return this;
    }

    /// <summary>
    /// A registered dropdown as a sweep case: <c>dropdown:&lt;name&gt;:open</c> runs <paramref name="navigate"/> (brings the
    /// window to where the dropdown is shown, by setting state, never toggling; false = cannot, the step is refused)
    /// and then opens it; <c>dropdown:&lt;name&gt;:close</c> collapses it; never selects. Each switch is a runnable but
    /// unlisted step <c>switch:&lt;name&gt;:&lt;id&gt;</c> that hides the dropdown while the window stays open.
    /// </summary>
    public E2eSweepSteps DropDownCase<T>(string name, DropDownNode<T>? node, Func<bool> navigate, params DropDownSwitch[] switches) =>
        DropDownCase(name, node == null ? null : new SweepDropDown<T>(node), navigate, switches);

    internal E2eSweepSteps DropDownCase(string name, ISweepDropDown? dropDown, Func<bool> navigate, IReadOnlyList<DropDownSwitch> switches)
    {
        if (dropDown == null) return this;
        Guarded(DropDownSteps.Open(name), () =>
        {
            if (!navigate()) return false;
            dropDown.Open();
            return true;
        });
        Add(DropDownSteps.Close(name), dropDown.Close);
        foreach (var s in switches) GuardedAction(DropDownSteps.Switch(name, s.Id), s.Run);
        _cases.Add(new OwnedWindowDropDownCase(name, switches.Select(s => s.Id).ToList()));
        _dropDowns[name] = dropDown;
        return this;
    }

    /// <summary>A registered dropdown the current config does not show: listed in <see cref="Skips"/>, no step at all.</summary>
    public E2eSweepSteps SkipDropDown<T>(string name, DropDownNode<T>? node, string reason) =>
        SkipDropDown(name, node == null ? null : new SweepDropDown<T>(node), reason);

    internal E2eSweepSteps SkipDropDown(string name, ISweepDropDown? dropDown, string reason)
    {
        _skips.Add(new OwnedWindowDropDownSkip(name, reason));
        if (dropDown != null) _dropDowns[name] = dropDown;
        return this;
    }

    public IReadOnlyList<OwnedWindowDropDownCase> DropDownCases => _cases;

    public IReadOnlyList<OwnedWindowDropDownSkip> Skips => _skips;

    /// <summary>The nodes of every case and skip by name, for the probe's native read.</summary>
    internal IReadOnlyDictionary<string, ISweepDropDown> DropDowns => _dropDowns;

    /// <summary>
    /// A dropdown whose pick has no lasting effect (a view filter, a value only the next button press reads, a field
    /// that waits for Save). Never swept: only the stage's <c>controls</c> part runs <see cref="PickStep"/>, the way
    /// a click on a list entry does it (selected option + label, then the window's own handler, then collapse).
    /// </summary>
    public E2eSweepSteps Pick<T>(string name, DropDownNode<T>? node)
    {
        if (node == null) return this;
        var options = node.Options.ToList();
        var labels = options.ConvertAll(o => o?.ToString() ?? "");
        var control = new OwnedWindowControl(name, OwnedWindowControlKind.Pick, labels, node.SelectedOption?.ToString(), 0, labels.Count - 1, -1);
        _controls.Add((() => control, arg =>
        {
            if (!int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) || index < 0 || index >= options.Count) return false;
            var option = options[index];
            node.Uncollapse(false);
            node.SelectedOption = option;
            node.OnOptionSelected?.Invoke(option);
            node.RefreshLabel();
            node.Collapse(false);
            return true;
        }));
        return this;
    }

    /// <summary>
    /// A slider, moved like a drag: the game's component takes the value (clamped to its range), then the window's
    /// handler runs. Never swept; the stage's <c>controls</c> part sets values and puts the original back.
    /// </summary>
    public E2eSweepSteps Slide(string name, SliderNode? node)
    {
        if (node == null) return this;
        var control = new OwnedWindowControl(name, OwnedWindowControlKind.Slider, [], null, node.Min, node.Max, node.Value);
        _controls.Add((() => control, arg =>
        {
            if (!int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return false;
            node.Value = value;
            node.OnValueUpdate?.Invoke(node.Value);
            return true;
        }));
        return this;
    }

    /// <summary>
    /// A search/filter field, typed into like the keyboard does it: the text goes into the game's component, then the
    /// window's text-changed handler runs. Never swept; only view filters belong here (parts <c>search</c>, plan › C4).
    /// </summary>
    public E2eSweepSteps Type(string name, TextInputNode? node)
    {
        if (node == null) return this;
        var control = new OwnedWindowControl(name, OwnedWindowControlKind.Input, [], node.String.ExtractText(), 0, 0, 0);
        _controls.Add((() => control, text =>
        {
            node.String = text;
            node.OnInputReceived?.Invoke(node.String);
            return true;
        }));
        return this;
    }

    /// <summary>
    /// A button whose enabled state the stage reads (<see cref="Echotools.UI.NodeState.IsEnabled"/>: what the window's
    /// <c>Dim</c> last applied) — never pressed by the sweep or by this control.
    /// </summary>
    public E2eSweepSteps Button(string name, TextButtonNode? node)
    {
        if (node == null) return this;
        var enabled = Echotools.UI.NodeState.IsEnabled(node) ? 1 : 0;
        var control = new OwnedWindowControl(name, OwnedWindowControlKind.Button, [], node.String.ExtractText(), 0, 1, enabled);
        _controls.Add((() => control, _ => false));
        return this;
    }

    /// <summary>
    /// A field the stage only reads (<c>Selected</c> = the shown value, <c>Value</c> 1 = enabled), read when the probe
    /// asks. Reported as a <see cref="OwnedWindowControlKind.Button"/>, so no part picks, slides or types into it:
    /// the field writes at once, changes go through the window's own actions.
    /// </summary>
    public E2eSweepSteps ReadOnly(string name, Func<string?> shown, Func<bool> enabled)
    {
        _controls.Add((() => new OwnedWindowControl(name, OwnedWindowControlKind.Button, [], shown(), 0, 1, enabled() ? 1 : 0),
            _ => false));
        return this;
    }

    /// <summary>
    /// A click with a side effect that needs an argument (<c>&lt;prefix&gt;:&lt;arg&gt;</c>, e.g. the NPC whose edit window
    /// opens). Like <see cref="Action"/> never listed and never swept.
    /// </summary>
    public E2eSweepSteps Command(string prefix, Action<string>? run)
    {
        if (run != null) _commands.Add((prefix, arg => { run(arg); return true; }));
        return this;
    }

    /// <summary>Like <see cref="Command(string, Action{string}?)"/>, but an argument the window does not know is refused (false).</summary>
    public E2eSweepSteps GuardedCommand(string prefix, Func<string, bool>? run)
    {
        if (run != null) _commands.Add((prefix, run));
        return this;
    }

    public static string ListEndStep(string name) => $"list:{name}:end";
    public static string ListStartStep(string name) => $"list:{name}:start";

    public const string TextStepPrefix = "text:";

    /// <summary>Opens the full text of the list's first visible row in the text-view popup (a view, no side effect).</summary>
    public static string TextOpenFirstStep(string list) => $"{TextStepPrefix}{list}:open-first";

    /// <summary>
    /// A recycled list: the control reads first visible row, total and visible rows from the view when the probe asks;
    /// the steps scroll it to the end and back to the start.
    /// </summary>
    public E2eSweepSteps List(string name, IListScrollView? list)
    {
        if (list == null) return this;
        _controls.Add((() => new OwnedWindowControl(name, OwnedWindowControlKind.List, [], null, list.FirstVisible, list.Total, list.VisibleRows),
            _ => false));
        Add(ListEndStep(name), () => list.ScrollTo(int.MaxValue));
        Add(ListStartStep(name), () => list.ScrollTo(0));
        return this;
    }

    /// <summary>Runs the step; false when the window has no step of that name or a guarded one refused.</summary>
    public bool Run(string name)
    {
        foreach (var (n, run) in _steps)
            if (string.Equals(n, name, StringComparison.Ordinal)) return run();
        foreach (var (n, run) in _actions)
            if (string.Equals(n, name, StringComparison.Ordinal)) return run();
        foreach (var (prefix, run) in _commands)
            if (name.StartsWith(prefix + ":", StringComparison.Ordinal)) return run(name[(prefix.Length + 1)..]);
        return RunControl(name);
    }

    private bool RunControl(string step)
    {
        var (control, arg) = ParseControlStep(step);
        if (control == null) return false;
        foreach (var (read, run) in _controls)
        {
            var c = read();
            if (c.Kind is not (OwnedWindowControlKind.Button or OwnedWindowControlKind.List)
                && string.Equals(c.Name, control, StringComparison.Ordinal))
                return run(arg!);
        }
        return false;
    }

    /// <summary>Name and argument of a <see cref="PickStep"/> or <see cref="SlideStep"/>; (null, null) for anything else.</summary>
    internal static (string? Control, string? Arg) ParseControlStep(string step)
    {
        if (step.StartsWith(PickPrefix, StringComparison.Ordinal))
        {
            var rest = step[PickPrefix.Length..];
            var colon = rest.LastIndexOf(':');
            return colon > 0 ? (rest[..colon], rest[(colon + 1)..]) : (null, null);
        }
        foreach (var prefix in new[] { SlidePrefix, TypePrefix })
        {
            if (!step.StartsWith(prefix, StringComparison.Ordinal)) continue;
            // Control names carry no '=', a typed text may: split at the first one.
            var rest = step[prefix.Length..];
            var eq = rest.IndexOf('=');
            return eq > 0 ? (rest[..eq], rest[(eq + 1)..]) : (null, null);
        }
        return (null, null);
    }
}
