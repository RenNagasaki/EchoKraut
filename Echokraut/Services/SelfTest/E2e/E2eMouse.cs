using System;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>One real left click into the game window, through the operating system's input.</summary>
public interface IE2eMouse
{
    /// <summary>
    /// Clicks <paramref name="gamePoint"/> (pixels of <paramref name="gameScreen"/>), only while the game's hit test names
    /// <paramref name="addon"/> there (internal name).
    /// </summary>
    Task<E2eClickResult> ClickAsync(string addon, Vector2 gamePoint, Vector2 gameScreen, CancellationToken ct);
}

public enum E2eClickOutcome
{
    /// <summary>Pressed and released on the target.</summary>
    Clicked,
    /// <summary>The target was not pressed: the click may be repeated.</summary>
    Refused,
    /// <summary>A button went down and something went wrong after it: never repeat the click.</summary>
    Failed,
}

/// <summary>What became of a click; <see cref="Problem"/> is null exactly when it was made.</summary>
public sealed record E2eClickResult
{
    private E2eClickResult(E2eClickOutcome outcome, string? problem)
    {
        Outcome = outcome;
        Problem = problem;
    }

    public E2eClickOutcome Outcome { get; }
    public string? Problem { get; }

    public static readonly E2eClickResult Clicked = new(E2eClickOutcome.Clicked, null);
    public static E2eClickResult Refused(string problem) => new(E2eClickOutcome.Refused, problem);
    public static E2eClickResult Failed(string problem) => new(E2eClickOutcome.Failed, problem);
}

/// <summary>A pixel in the coordinates of the operating system's desktop.</summary>
public readonly record struct DesktopPoint(int X, int Y);

public enum PhysicalMouseButton { Left, Right }

/// <summary>What <see cref="E2eMouse"/> asks of the operating system; windows are top-level handles, 0 = none.</summary>
public interface IE2eMouseNative
{
    nint GameWindow();
    nint ForegroundWindow();
    nint WindowAt(DesktopPoint point);
    string ClassOf(nint window);

    /// <summary>Size of the client area; zero for a minimized window.</summary>
    Vector2 ClientSize(nint window);
    DesktopPoint? ClientToDesktop(nint window, DesktopPoint client);

    DesktopPoint? Cursor();
    bool MoveCursor(DesktopPoint point);
    bool IsDown(int virtualKey);
    bool ButtonsSwapped();

    /// <summary>False when the system did not take the input.</summary>
    bool SendButton(PhysicalMouseButton button, bool down);
}

/// <summary>
/// The mouse belongs to a person: a button goes down only while the game is in front, nothing covers the target, the
/// game's own hit test names the expected addon there, the cursor was not moved away and no modifier or button is held.
/// The button is always released and the cursor put back, also on cancel. A game in the background is brought to the
/// front by one equally guarded click on the title of Echokraut's main window.
/// </summary>
public sealed class E2eMouse : IE2eMouse
{
    internal const int HoverFrames = 10;
    internal const int HoldFrames = 4;
    internal const int SettleFrames = 4;
    internal const int ActivationTries = 10;
    internal const int ReleaseTries = 5;
    /// <summary>A game that draws no frame for this long must not keep the button down.</summary>
    internal static readonly TimeSpan FrameLimit = TimeSpan.FromSeconds(3);

    private const string MouseButton = "a mouse button";
    private static readonly (int VirtualKey, string Name)[] MustBeUp =
        [(0x10, "Shift"), (0x11, "Ctrl"), (0x12, "Alt"), (0x01, MouseButton), (0x02, MouseButton), (0x04, MouseButton)];

    private readonly IE2eMouseNative _native;
    private readonly string _titleAddon;
    private readonly Func<Task<string?>> _addonUnderCursor;
    private readonly Func<Task<Vector2?>> _titlePoint;
    private readonly Func<int, CancellationToken, Task> _waitFrames;
    private readonly TimeProvider _time;

    /// <param name="titleAddon">Internal name of the window whose title brings the game to the front.</param>
    /// <param name="addonUnderCursor">Name of the addon the game's hit test finds under the cursor.</param>
    /// <param name="titlePoint">A free point of that window's title area in game pixels; null = not shown.</param>
    /// <param name="waitFrames">Waits that many frames of the game.</param>
    public E2eMouse(IE2eMouseNative native, string titleAddon, Func<Task<string?>> addonUnderCursor, Func<Task<Vector2?>> titlePoint,
        Func<int, CancellationToken, Task> waitFrames, TimeProvider? time = null)
    {
        _native = native;
        _titleAddon = titleAddon;
        _addonUnderCursor = addonUnderCursor;
        _titlePoint = titlePoint;
        _waitFrames = waitFrames;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The mouse in the running game; Echokraut's main window brings it to the front.</summary>
    public static E2eMouse ForGame(E2eUiDriver ui, Func<Action, Task> onFramework, Func<int, CancellationToken, Task> waitFrames)
    {
        // A plugin window drawn over the game belongs to the game window and is no addon.
        async Task<string?> AddonUnderCursor()
        {
            string? name = null;
            await onFramework(() => name = ImGui.GetIO().WantCaptureMouse ? "a Dalamud window" : IntersectingAddonName()).ConfigureAwait(false);
            return name;
        }
        async Task<Vector2?> Title() => TitlePoint(await ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false));
        return new E2eMouse(new Win32Mouse(), OwnedWindowIds.Config, AddonUnderCursor, Title, waitFrames);
    }

    public async Task<E2eClickResult> ClickAsync(string addon, Vector2 gamePoint, Vector2 gameScreen, CancellationToken ct)
    {
        var game = _native.GameWindow();
        if (game == 0) return E2eClickResult.Refused("not judged, no game window found");
        try
        {
            if (_native.ForegroundWindow() != game
                && await ActivateAsync(game, gameScreen, ct).ConfigureAwait(false) is { } notInFront)
                return notInFront;
            return await PressAsync(game, addon, gamePoint, gameScreen, mustBeInFront: true, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return E2eClickResult.Refused(NoFrame);
        }
    }

    private static string NoFrame => $"not judged, the game drew no frame within {FrameLimit.TotalSeconds:0} s";

    /// <summary>Null = the game is in front.</summary>
    private async Task<E2eClickResult?> ActivateAsync(nint game, Vector2 gameScreen, CancellationToken ct)
    {
        if (await _titlePoint().ConfigureAwait(false) is not { } title)
            return E2eClickResult.Refused($"{InFront(_native.ForegroundWindow())}, and {_titleAddon} shows no title to click");
        var press = await PressAsync(game, _titleAddon, title, gameScreen, mustBeInFront: false, ct).ConfigureAwait(false);
        if (press.Problem != null) return press;
        for (var i = 0; i < ActivationTries && _native.ForegroundWindow() != game; i++)
            await FramesAsync(SettleFrames, ct).ConfigureAwait(false);
        var front = _native.ForegroundWindow();
        return front == game ? null : E2eClickResult.Refused(InFront(front));
    }

    private async Task<E2eClickResult> PressAsync(nint game, string addon, Vector2 gamePoint, Vector2 gameScreen, bool mustBeInFront, CancellationToken ct)
    {
        if (ToClient(gamePoint, gameScreen, _native.ClientSize(game)) is not { } client
            || _native.ClientToDesktop(game, client) is not { } target)
            return E2eClickResult.Refused("not judged, the target is outside the game's client area");
        if (Blocker(game, target, mustBeInFront) is { } blocked) return E2eClickResult.Refused(blocked);
        if (_native.Cursor() is not { } origin) return E2eClickResult.Refused("not judged, the cursor position is not readable");

        ct.ThrowIfCancellationRequested();
        try
        {
            if (!_native.MoveCursor(target)) return E2eClickResult.Refused("not judged, the cursor could not be moved");
            await FramesAsync(HoverFrames, ct).ConfigureAwait(false);
            var hit = await _addonUnderCursor().WaitAsync(FrameLimit, _time, ct).ConfigureAwait(false);
            if (hit != addon)
                return E2eClickResult.Refused($"not judged, the game's hit test finds {hit ?? "no window"} under the cursor instead of {addon}");
            // Asked last and without an await before the press: the person may have acted during the hover.
            if (Blocker(game, target, mustBeInFront) is { } late) return E2eClickResult.Refused(late);
            if (!IsAt(_native.Cursor(), target)) return E2eClickResult.Refused("not judged, the mouse was moved meanwhile");
            ct.ThrowIfCancellationRequested();
            return await PressAndReleaseAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _native.MoveCursor(origin);
        }
    }

    private async Task<E2eClickResult> PressAndReleaseAsync(CancellationToken ct)
    {
        var button = _native.ButtonsSwapped() ? PhysicalMouseButton.Right : PhysicalMouseButton.Left;
        if (!_native.SendButton(button, down: true)) return E2eClickResult.Refused("not judged, the system did not take the button press");
        try
        {
            bool released;
            try
            {
                await FramesAsync(HoldFrames, ct).ConfigureAwait(false);
            }
            finally
            {
                released = await ReleaseAsync(button).ConfigureAwait(false);
            }
            if (!released) return E2eClickResult.Failed("the system did not take the button release");
            await FramesAsync(SettleFrames, ct).ConfigureAwait(false);
            return E2eClickResult.Clicked;
        }
        catch (TimeoutException)
        {
            return E2eClickResult.Failed(NoFrame);
        }
    }

    private async Task<bool> ReleaseAsync(PhysicalMouseButton button)
    {
        for (var i = 0; i < ReleaseTries; i++)
        {
            if (_native.SendButton(button, down: false)) return true;
            try
            {
                await FramesAsync(1, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The next try must run whatever the game does.
            }
        }
        return false;
    }

    private string? Blocker(nint game, DesktopPoint target, bool mustBeInFront)
    {
        var front = _native.ForegroundWindow();
        if (mustBeInFront && front != game) return InFront(front);
        var covering = _native.WindowAt(target);
        if (covering != game) return InFront(covering);
        return MustBeUp.FirstOrDefault(k => _native.IsDown(k.VirtualKey)).Name is { } held ? $"not judged, {held} is held" : null;
    }

    private string InFront(nint window) => $"not judged, {(window == 0 ? "no window" : _native.ClassOf(window))} in front";

    private Task FramesAsync(int frames, CancellationToken ct) => _waitFrames(frames, ct).WaitAsync(FrameLimit, _time, ct);

    // One pixel of slack: the system rounds a set position on a scaled desktop.
    private static bool IsAt(DesktopPoint? cursor, DesktopPoint target) =>
        cursor is { } c && Math.Abs(c.X - target.X) <= 1 && Math.Abs(c.Y - target.Y) <= 1;

    /// <summary>A point in the game's pixel space as a client pixel of its window; null outside the client area.</summary>
    internal static DesktopPoint? ToClient(Vector2 gamePoint, Vector2 gameScreen, Vector2 clientSize)
    {
        if (gameScreen.X <= 0 || gameScreen.Y <= 0) return null;
        var scaled = gamePoint * clientSize / gameScreen;
        return scaled.X >= 0 && scaled.Y >= 0 && scaled.X < clientSize.X && scaled.Y < clientSize.Y
            ? new DesktopPoint((int)scaled.X, (int)scaled.Y)
            : null;
    }

    /// <summary>
    /// The middle between the title text and the window's right edge, on the title's line: the header's buttons sit in the
    /// corner. Null when the window is closed or draws no title.
    /// </summary>
    internal static Vector2? TitlePoint(OwnedWindowState? window)
    {
        if (window is not { IsOpen: true } || window.Title.Length == 0) return null;
        var title = window.Texts.Where(t => t.Text == window.Title).OrderBy(t => t.ScreenY).FirstOrDefault();
        if (title == null) return null;
        var rect = title.Rect;
        return new Vector2((rect.Right + window.Position.X + window.Size.X) / 2, rect.Y + rect.Height / 2);
    }

    /// <summary>Framework thread only.</summary>
    private static unsafe string? IntersectingAddonName()
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->AtkCollisionManager == null) return null;
        var addon = stage->AtkCollisionManager->IntersectingAddon;
        return addon == null ? null : addon->NameString;
    }

    internal sealed class Win32Mouse : IE2eMouseNative
    {
        private const string GameWindowClass = "FFXIVGAME";
        private const uint RootAncestor = 2;
        private const int SwapButtonMetric = 23;
        private const uint LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010;

        public nint GameWindow()
        {
            nint window = 0;
            while ((window = FindWindowExW(0, window, GameWindowClass, null)) != 0)
            {
                _ = GetWindowThreadProcessId(window, out var process);
                if (process == Environment.ProcessId) return window;
            }
            return 0;
        }

        public nint ForegroundWindow() => Root(GetForegroundWindow());

        public nint WindowAt(DesktopPoint point) => Root(WindowFromPoint(new NativePoint { X = point.X, Y = point.Y }));

        private static nint Root(nint window) => window == 0 ? 0 : GetAncestor(window, RootAncestor);

        public string ClassOf(nint window)
        {
            var name = new StringBuilder(256);
            return GetClassNameW(window, name, name.Capacity) > 0 ? name.ToString() : "an unknown window";
        }

        public Vector2 ClientSize(nint window) =>
            GetClientRect(window, out var rect) ? new Vector2(rect.Right - rect.Left, rect.Bottom - rect.Top) : Vector2.Zero;

        public DesktopPoint? ClientToDesktop(nint window, DesktopPoint client)
        {
            var point = new NativePoint { X = client.X, Y = client.Y };
            return ClientToScreen(window, ref point) ? new DesktopPoint(point.X, point.Y) : null;
        }

        public DesktopPoint? Cursor() => GetCursorPos(out var point) ? new DesktopPoint(point.X, point.Y) : null;

        public bool MoveCursor(DesktopPoint point) => SetCursorPos(point.X, point.Y);

        public bool IsDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

        public bool ButtonsSwapped() => GetSystemMetrics(SwapButtonMetric) != 0;

        public bool SendButton(PhysicalMouseButton button, bool down)
        {
            var flags = (button, down) switch
            {
                (PhysicalMouseButton.Left, true) => LeftDown,
                (PhysicalMouseButton.Left, false) => LeftUp,
                (_, true) => RightDown,
                (_, false) => RightUp,
            };
            Input[] inputs = [new Input { Mouse = new MouseInput { Flags = flags } }];
            return SendInput(1, inputs, Marshal.SizeOf<Input>()) == 1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInput
        {
            public int X;
            public int Y;
            public uint Data;
            public uint Flags;
            public uint Time;
            public nint ExtraInfo;
        }

        /// <summary>The mouse case of <c>INPUT</c> (type 0), the largest member of its union.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Input
        {
            public uint Type;
            public MouseInput Mouse;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern nint FindWindowExW(nint parent, nint after, string className, string? title);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

        [DllImport("user32.dll")]
        private static extern nint GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern nint WindowFromPoint(NativePoint point);

        [DllImport("user32.dll")]
        private static extern nint GetAncestor(nint window, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(nint window, StringBuilder name, int capacity);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(nint window, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(nint window, ref NativePoint point);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] inputs, int size);
    }
}
