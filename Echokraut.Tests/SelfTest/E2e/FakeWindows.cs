using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Windows.Native;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>The window manager's side: windows that open, close, move, show texts and run steps.</summary>
internal sealed class FakeWindows
{
    public sealed class Window
    {
        public bool Open;
        public Vector2 Position = new(100, 100);
        public Vector2 Size = new(400, 300);
        public bool Clamps = true;
        /// <summary>The own scale factor (probe <c>Scale</c>); the snapshot's size includes it.</summary>
        public float Scale = 1f;
        /// <summary>The own factor at each close: what KamiToolKit saves for the next open.</summary>
        public readonly List<float> SavedScales = [];
        public List<string> Texts = [];
        /// <summary>Texts with geometry (height, clip); used instead of <see cref="Texts"/> when set.</summary>
        public Func<List<OwnedWindowText>>? Items;
        public Dictionary<string, Action> Steps = new();
        /// <summary>Listed steps that may refuse (false = "not run"), like the window's guarded sweep steps.</summary>
        public Dictionary<string, Func<bool>> Guarded = new();
        /// <summary>Clicks with a side effect: runnable by name, never listed; false = refused.</summary>
        public Dictionary<string, Func<bool>> Actions = new();
        /// <summary>Clicks with an argument (<c>&lt;prefix&gt;:&lt;arg&gt;</c>), never listed; false = refused.</summary>
        public Dictionary<string, Func<string, bool>> Commands = new();
        /// <summary>What the <c>Controls</c> probe answers; when unset, <see cref="Extra"/> and every <see cref="Lists"/> entry.</summary>
        public Func<IReadOnlyList<OwnedWindowControl>>? Controls;
        /// <summary>Controls besides the lists (a dropdown that may be picked, a search field).</summary>
        public List<Func<OwnedWindowControl>> Extra = [];
        public readonly Dictionary<string, FakeList> Lists = new();
        /// <summary>Runs when the probe opens a closed window (a reopened window starts without its search, like the real one).</summary>
        public Action? OnOpen;
        /// <summary>Runs when a probe closes the open window, by either close path (a popup's <c>OnHide</c>).</summary>
        public Action? OnClosed;
        /// <summary>Every step the probe asked for, refused ones included.</summary>
        public readonly List<string> Asked = [];
        /// <summary>The dropdown cases and skips the <c>SweepSteps</c> probe answers (the window declares them per config).</summary>
        public Func<IReadOnlyList<OwnedWindowDropDownCase>> Cases = () => [];
        public Func<IReadOnlyList<OwnedWindowDropDownSkip>> Skips = () => [];
        /// <summary>Whether the window offers a step now (listed and runnable); unset = every step in <see cref="Steps"/>.</summary>
        public Func<string, bool>? Offers;

        internal bool HasStep(string step) => Steps.ContainsKey(step) && Offers?.Invoke(step) != false;

        internal IEnumerable<string> Listed() => Steps.Keys.Where(HasStep).Concat(Guarded.Keys);

        /// <summary>Runs <paramref name="step"/>; null when it ran, else the probe's error.</summary>
        internal string? Run(string step)
        {
            Asked.Add(step);
            if (HasStep(step)) { Steps[step](); return null; }
            if (Guarded.TryGetValue(step, out var guarded) || Actions.TryGetValue(step, out guarded))
                return guarded() ? null : $"step {step} refused";
            foreach (var (prefix, command) in Commands)
                if (step.StartsWith(prefix + ":", StringComparison.Ordinal))
                    return command(step[(prefix.Length + 1)..]) ? null : $"step {step} refused";
            return $"no step {step}";
        }

        /// <summary>
        /// A recycled list: offered as a <see cref="OwnedWindowControlKind.List"/> control, with the steps
        /// <c>list:&lt;name&gt;:end|start</c> moving its first row like the real list (clamped).
        /// </summary>
        public FakeList List(string name, int total, int visible)
        {
            var list = new FakeList { Total = total, Visible = visible };
            Lists[name] = list;
            Steps[$"list:{name}:end"] = () => list.ScrollTo(int.MaxValue);
            Steps[$"list:{name}:start"] = () => list.ScrollTo(0);
            return list;
        }

        internal void Close()
        {
            if (!Open) return;
            Open = false;
            SavedScales.Add(Scale);
            OnClosed?.Invoke();
        }

        internal IReadOnlyList<OwnedWindowControl> AllControls() =>
            Controls?.Invoke() ?? [.. Extra.Select(e => e()), .. Lists.Select(kv => kv.Value.Control(kv.Key))];
    }

    public sealed class FakeList
    {
        public int Total;
        public int Visible;
        public int First;
        /// <summary>When set, the row count is read from it (a list whose rows follow a filter) instead of <see cref="Total"/>.</summary>
        public Func<int>? CountOf;

        public int Count => CountOf?.Invoke() ?? Total;

        public void ScrollTo(int row) => First = Math.Clamp(row, 0, Math.Max(0, Count - Visible));

        public OwnedWindowControl Control(string name) =>
            new(name, OwnedWindowControlKind.List, [], null, First, Count, Math.Min(Visible, Count));

        /// <summary>The rows the list shows now, as the window draws them: one text per row, 28 px apart.</summary>
        public List<OwnedWindowText> Rows(IReadOnlyList<string> all) =>
            all.Skip(First).Take(Visible).Select((t, i) => new OwnedWindowText(t, 200, 60, false, 0, 40 + i * 28)).ToList();
    }

    public readonly Dictionary<string, Window> Windows = new();
    public readonly OwnedWindowsService Service = new();
    public readonly Vector2 Screen = new(1920, 1080);

    /// <summary>
    /// The mode the window manager reads, when set: like <c>NativeWindowManager</c> the probe refuses to open a dev-only
    /// window without it and closes open ones (the real manager does that every frame).
    /// </summary>
    public Func<bool>? DeveloperMode;

    public FakeWindows()
    {
        foreach (var id in new[] { OwnedWindowIds.Config, OwnedWindowIds.FirstTime, OwnedWindowIds.GameDataTools,
                     OwnedWindowIds.Changelog, OwnedWindowIds.TextView, OwnedWindowIds.GameVoiceCharacters,
                     OwnedWindowIds.GameVoiceCharacterDetail, OwnedWindowIds.EngineStorage, OwnedWindowIds.EngineStorageConfirm,
                     NativeConfigWindow.CharactersConfirmId })
            Windows[id] = new Window();
        Service.ProbeRequested += Handle;
    }

    /// <summary>What the probe <c>Dialogue</c> answers for the Talk addon.</summary>
    public Func<TalkDialogueState> Dialogue = () => TalkDialogueState.None;

    public Window this[string id] => Windows[id];

    /// <summary>
    /// Step <c>text:&lt;list&gt;:open-first</c> in <paramref name="windowId"/>: opens the text-view popup with what
    /// <paramref name="first"/> returns (the first visible row's title and full text), nothing when it returns null.
    /// </summary>
    public void TextOpenFirst(string windowId, string list, Func<(string Title, string Text)?> first) =>
        this[windowId].Steps[$"text:{list}:open-first"] = () =>
        {
            if (first() is { } shown) ShowFullText(shown.Title, shown.Text);
        };

    /// <summary>The popup as the real one draws it: its label, the title line and one body node per line (verbatim), Close.</summary>
    public void ShowFullText(string title, string text)
    {
        var popup = this[OwnedWindowIds.TextView];
        popup.Open = true;
        popup.Items = () =>
        [
            new OwnedWindowText("Full text", 200, 60, false, 0, 0),
            new OwnedWindowText(title, 500, 100, false, 10, 20, Verbatim: true),
            .. text.Split('\n').Select((line, i) => new OwnedWindowText(line, 500, 100, true, 10, 40 + i * 20, Verbatim: true)),
            new OwnedWindowText("Close", 80, 40, false, 10, 460),
        ];
    }

    private void Handle(OwnedWindowsProbe p)
    {
        p.Handled = true;
        var dev = DeveloperMode?.Invoke() ?? true;
        if (!dev)
            foreach (var (id, window) in Windows)
                if (DeveloperModeView.IsDevOnlyWindow(id)) window.Open = false;
        if (p.Kind == OwnedWindowProbeKind.Snapshot)
        {
            p.Windows = Windows.Select(kv => new OwnedWindowState(kv.Key, kv.Value.Open, kv.Value.Open, kv.Value.Position,
                kv.Value.Size * kv.Value.Scale, Screen, kv.Value.Open ? kv.Value.Items?.Invoke() ?? kv.Value.Texts.Select((t, i) => new OwnedWindowText(t, 300, 50, false, 0, i)).ToList() : [])).ToList();
            return;
        }
        p.Error = OwnedWindowProbeRoute.Of(p.Kind, p.WindowId).Error;
        if (p.Error != null) return;
        if (p.Kind == OwnedWindowProbeKind.Dialogue)
        {
            p.Dialogue = Dialogue();
            return;
        }
        var w = Windows[p.WindowId!];
        switch (p.Kind)
        {
            case OwnedWindowProbeKind.Open:
                if (!DeveloperModeView.CanOpen(p.WindowId, dev))
                {
                    p.Error = $"{p.WindowId} needs developer mode";
                    break;
                }
                // Like the window manager: an open window is left as it is.
                if (w.Open) break;
                w.Open = true;
                w.OnOpen?.Invoke();
                break;
            case OwnedWindowProbeKind.Close: w.Close(); break;
            case OwnedWindowProbeKind.CloseCallback:
                if (!w.Open) p.Error = $"{p.WindowId} is not open";
                w.Close();
                break;
            case OwnedWindowProbeKind.Move:
                w.Position = w.Clamps
                    ? Vector2.Clamp(p.Position, -w.Size / 2, Screen - w.Size / 2)
                    : p.Position;
                break;
            case OwnedWindowProbeKind.Scale:
                p.Error = !w.Open ? $"{p.WindowId} is not open" : p.Scale is { } factor ? OwnedWindowScale.Problem(factor) : null;
                if (p.Error != null) break;
                p.FormerScale = w.Scale;
                w.Scale = p.Scale ?? w.Scale;
                break;
            case OwnedWindowProbeKind.SweepSteps:
                p.Steps = w.Listed().ToList();
                p.DropDownCases = w.Cases();
                p.Skips = w.Skips();
                break;
            case OwnedWindowProbeKind.Controls: p.Controls = w.AllControls(); break;
            case OwnedWindowProbeKind.RunStep: p.Error = w.Run(p.Step!); break;
        }
    }
}
