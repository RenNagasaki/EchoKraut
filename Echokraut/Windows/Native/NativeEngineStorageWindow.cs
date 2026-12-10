using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;
using KamiToolKit.UI.Nodes.Layout;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// Engines and disk space of the local EchokrauTTS (plan <c>2026-12-07-engine-uninstall</c>): one row per engine
/// (name, state, what removing it frees, Remove, why not), the status hint, the trash, the last uninstall's result and
/// "Restart EchokrauTTS" / "Refresh". All texts come from <see cref="EngineStorageView"/> and
/// <see cref="EngineUninstallText"/>; every request runs in <c>Task.Run</c>. <see cref="IEchokrauTtsEngineStorageService.Changed"/>
/// only marks the window dirty, the nodes are rewritten in <c>OnUpdate</c>.
/// </summary>
public sealed unsafe class NativeEngineStorageWindow : NativeAddon, E2eUi.IE2eSweepable, E2eUi.IE2eVerbatimTexts
{
    private const float ButtonRowH = 30f;
    private const float RowH = 26f;
    private const float WhyNotH = 18f;
    private const float ScrollbarReserve = 20f;

    private readonly IEchokrauTtsEngineStorageService _storage;
    private readonly IEchokrauTtsInstanceService _instance;
    private readonly ILogService _log;
    private readonly Action _onChanged;
    private readonly Action _onInstanceReady;

    private ScrollingListNode? _rowList;
    private ScrollingListNode? _infoList;
    private readonly List<RowNodes> _rowPool = [];
    private readonly List<TextNode> _resultPool = [];
    private TextNode? _hintLabel;
    private TextNode? _refusalLabel;
    private TextNode? _trashLabel;
    private TextNode? _restartHintLabel;
    private HorizontalListNode? _buttonRow;
    private TextButtonNode? _refreshButton;
    private TextButtonNode? _restartButton;
    private NativeConfirmWindow? _confirmWindow;
    private float _rowWidth;
    private float _infoWidth;

    private volatile bool _dirty = true;
    private volatile bool _shown;
    private IReadOnlyList<EngineStorageRowView> _rows = [];
    private bool _loaded;
    private bool _restartShown;

    private sealed class RowNodes
    {
        public required HorizontalListNode Line;
        public required TextNode Name;
        public required TextNode State;
        public required TextNode Frees;
        public required TextButtonNode Remove;
        public required TextNode WhyNot;
        public string Id = string.Empty;
    }

    public NativeEngineStorageWindow(IEchokrauTtsEngineStorageService storage, IEchokrauTtsInstanceService instance, ILogService log)
    {
        _storage = storage;
        _instance = instance;
        _log = log;
        _onChanged = () => _dirty = true;
        _onInstanceReady = () =>
        {
            if (_shown) RunInBackground(_storage.RefreshAsync, nameof(_storage.RefreshAsync));
        };
        // Subscribed for the window's lifetime: OnFinalize runs on every close.
        _storage.Changed += _onChanged;
        _instance.OnInstanceReady += _onInstanceReady;
    }

    /// <summary>The "Remove engine?" popup while it exists, part of the dialogue-advance hit test and the probe.</summary>
    internal KamiToolKit.Core.Primitives.NativeAddon.NativeAddon? ConfirmWindow => _confirmWindow;

    E2eUi.E2eSweepSteps E2eUi.IE2eSweepable.SweepSteps()
    {
        var steps = E2eUi.EngineStorageE2eSteps.Add(new E2eUi.E2eSweepSteps(),
            _rows.Select(r => r.Id).ToList(), OnRemoveClicked, RequestConfirm, Refresh, Restart);
        foreach (var row in _rowPool.Where(r => r.Line.IsVisible))
            steps.Button(OwnedWindowActions.EngineRowControl(row.Id), row.Remove);
        steps.Button("refresh", _refreshButton);
        if (_restartShown) steps.Button("restart", _restartButton);
        return steps;
    }

    /// <summary>Engine names, the reasons with their protected paths and the result lines are data, not labels.</summary>
    IReadOnlySet<nint> E2eUi.IE2eVerbatimTexts.VerbatimRoots()
    {
        var roots = new HashSet<nint>();
        foreach (var row in _rowPool)
        {
            roots.Add((nint)(AtkResNode*)row.Name);
            roots.Add((nint)(AtkResNode*)row.WhyNot);
        }
        foreach (var line in _resultPool) roots.Add((nint)(AtkResNode*)line);
        return roots;
    }

    protected override void OnSetup(AtkUnitBase* addon, Span<AtkValue> atkValueSpan)
    {
        // The window object outlives a close, its nodes do not.
        _rowPool.Clear();
        _resultPool.Clear();
        _rows = [];
        _restartShown = false;
        _dirty = true;
        _shown = true;

        var pos = ContentStartPosition;
        var size = ContentSize;
        var w = size.X;
        var listsH = size.Y - ButtonRowH - 8;
        var rowsH = (float)Math.Floor(listsH * 0.55f);
        _rowWidth = w - ScrollbarReserve;
        _infoWidth = w - ScrollbarReserve;

        _rowList = new ScrollingListNode
        {
            Position = pos,
            Size = new Vector2(w, rowsH),
            FitWidth = true,
            ItemSpacing = 2,
        };
        AddNode(_rowList);

        _infoList = new ScrollingListNode
        {
            Position = new Vector2(pos.X, pos.Y + rowsH + 4),
            Size = new Vector2(w, listsH - rowsH - 4),
            FitWidth = true,
            ItemSpacing = 4,
        };
        _hintLabel = InfoLabel();
        _refusalLabel = InfoLabel();
        _trashLabel = InfoLabel();
        _restartHintLabel = InfoLabel();
        _infoList.AddNode(_hintLabel);
        _infoList.AddNode(_refusalLabel);
        _infoList.AddNode(_trashLabel);
        _infoList.AddNode(_restartHintLabel);
        AddNode(_infoList);

        _refreshButton = Button(Loc.S(EngineStorageView.RefreshButton), 100, () => Refresh());
        _restartButton = Button(Loc.S(EngineStorageView.RestartButton), 160, () => Restart());
        _restartButton.IsVisible = false;
        _buttonRow = new HorizontalListNode
        {
            Position = new Vector2(pos.X, pos.Y + size.Y - ButtonRowH),
            Size = new Vector2(w, ButtonRowH),
            ItemSpacing = 8,
        };
        _buttonRow.AddNode(_refreshButton);
        _buttonRow.AddNode(_restartButton);
        AddNode(_buttonRow);

        RunInBackground(_storage.RefreshAsync, nameof(_storage.RefreshAsync));
    }

    protected override void OnUpdate(AtkUnitBase* addon)
    {
        ScreenClampHelper.ClampToScreen(addon, Size);
        if (!_dirty) return;
        _dirty = false;
        Rebuild();
    }

    protected override void OnFinalize(AtkUnitBase* addon) => _shown = false;

    private void Rebuild()
    {
        if (_rowList == null || _infoList == null) return;
        var state = _storage.State;
        var inventory = _storage.Inventory;
        var busy = _storage.Busy;
        var refusal = _storage.LastRefusal;
        var result = _storage.LastResult;
        var before = _storage.TrashBytesBeforeRestart;
        _loaded = state == EngineStorageState.Loaded;

        _rows = inventory != null && RowsShown(state) ? EngineStorageView.Rows(inventory, busy) : [];
        WriteRows();

        SetText(_hintLabel, busy ? Loc.S(EngineStorageView.Removing) : EngineStorageView.StatusHint(state, refusal));
        // A failed refresh already names its reason in the hint.
        SetText(_refusalLabel, refusal != null && state != EngineStorageState.Failed ? EngineUninstallText.Refusal(refusal) : "");
        var trash = inventory != null && RowsShown(state) ? inventory.trash_bytes : 0;
        SetText(_trashLabel, EngineStorageView.TrashLine(trash));
        SetText(_restartHintLabel, EngineStorageView.RestartHint(trash, before));
        WriteResult(result, inventory);
        _infoList.RecalculateLayout();

        var showRestart = RowsShown(state) && EngineStorageView.ShowRestart(result, trash, before);
        if (_restartButton != null && _buttonRow != null && showRestart != _restartShown)
        {
            _restartShown = showRestart;
            _restartButton.IsVisible = showRestart;
            _buttonRow.UpdateLayout();
        }
        Dim(_restartButton, !busy);
        Dim(_refreshButton, !busy);
    }

    /// <summary>Rows only for a wrapper that answered <c>GET /engines</c>: a stopped or too old one has none to show.</summary>
    private static bool RowsShown(EngineStorageState state) =>
        state is EngineStorageState.Loaded or EngineStorageState.NotManaged or EngineStorageState.Loading or EngineStorageState.Failed;

    private void WriteRows()
    {
        while (_rowPool.Count < _rows.Count) _rowPool.Add(NewRow());
        for (var i = 0; i < _rowPool.Count; i++)
        {
            var nodes = _rowPool[i];
            var shown = i < _rows.Count;
            SetVisible(nodes.Line, shown);
            if (!shown)
            {
                SetVisible(nodes.WhyNot, false);
                continue;
            }
            var row = _rows[i];
            nodes.Id = row.Id;
            nodes.Name.String = row.Name;
            nodes.State.String = row.State;
            nodes.Frees.String = row.Frees;
            Dim(nodes.Remove, CanRemoveNow(row));
            nodes.WhyNot.String = row.WhyNot;
            SetVisible(nodes.WhyNot, row.WhyNot.Length > 0);
        }
        _rowList!.RecalculateLayout();
    }

    private RowNodes NewRow()
    {
        var remove = Button(Loc.S(EngineStorageView.RemoveButton), 90, () => { });
        var textW = _rowWidth - remove.Width - 3 * 6;
        var nodes = new RowNodes
        {
            Line = new HorizontalListNode { Size = new Vector2(_rowWidth, RowH), ItemSpacing = 6 },
            Name = RowLabel(textW * 0.42f),
            State = RowLabel(textW * 0.26f),
            Frees = RowLabel(textW * 0.32f),
            Remove = remove,
            WhyNot = RowLabel(_rowWidth),
        };
        nodes.Remove.OnClick = () => OnRemoveClicked(nodes.Id);
        nodes.WhyNot.Size = new Vector2(_rowWidth, WhyNotH);
        nodes.Line.AddNode(nodes.Name);
        nodes.Line.AddNode(nodes.State);
        nodes.Line.AddNode(nodes.Frees);
        nodes.Line.AddNode(nodes.Remove);
        _rowList!.AddNode(nodes.Line);
        _rowList.AddNode(nodes.WhyNot);
        return nodes;
    }

    private static TextNode RowLabel(float width)
    {
        var label = Label("", width);
        label.Size = new Vector2(width, RowH - 2);
        label.AddTextFlags(TextFlags.Ellipsis);
        return label;
    }

    private TextNode InfoLabel()
    {
        var label = Label("", _infoWidth);
        label.AddTextFlags(TextFlags.WordWrap | TextFlags.MultiLine);
        label.IsVisible = false;
        return label;
    }

    private void WriteResult(EchokrauTtsUninstallResult? result, EchokrauTtsEnginesResponse? inventory)
    {
        IReadOnlyList<string> lines = [];
        if (result != null)
        {
            var row = inventory?.engines.FirstOrDefault(r => r.id == result.engine);
            lines = EngineUninstallText.ResultLines(result, row != null ? EngineStorageView.DisplayName(row) : result.engine);
        }
        while (_resultPool.Count < lines.Count)
        {
            var label = InfoLabel();
            _resultPool.Add(label);
            _infoList!.AddNode(label);
        }
        for (var i = 0; i < _resultPool.Count; i++)
            SetText(_resultPool[i], i < lines.Count ? lines[i] : "");
    }

    /// <summary>Word-wrapped text with its measured height; hidden when empty, so the list closes the gap.</summary>
    private void SetText(TextNode? node, string text)
    {
        if (node == null) return;
        SetVisible(node, text.Length > 0);
        if (text.Length == 0 || node.String == text) return;
        node.Size = new Vector2(_infoWidth, 18);
        node.String = text;
        node.Size = new Vector2(_infoWidth, node.GetTextDrawSize(false).Y + 4);
    }

    private bool CanRemoveNow(EngineStorageRowView row) => row.CanRemove && _loaded;

    /// <summary>Re-checks the row: a dimmed button still receives its click.</summary>
    private void OnRemoveClicked(string id)
    {
        var row = _rows.FirstOrDefault(r => r.Id == id);
        if (row == null || !CanRemoveNow(row) || _storage.Busy) return;
        AskRemove(row);
    }

    private void AskRemove(EngineStorageRowView row)
    {
        try { if (_confirmWindow?.IsOpen == true) _confirmWindow.Close(); } catch { }
        _confirmWindow?.Dispose();
        var id = row.Id;
        _confirmWindow = new NativeConfirmWindow(
            EngineUninstallText.ConfirmParagraphs(row.Name, row.FreesBytes),
            Loc.S(EngineStorageView.RemoveButton), Loc.S("Cancel"),
            () => RunInBackground(() => _storage.UninstallAsync(id), nameof(_storage.UninstallAsync)),
            () => { })
        {
            InternalName = OwnedWindowIds.EngineStorageConfirm,
            Title = Loc.S(EngineStorageView.WindowTitle),
            Size = new Vector2(520, 260),
        };
        _confirmWindow.Open();
    }

    private bool RequestConfirm()
    {
        if (_confirmWindow is not { IsOpen: true } confirm) return false;
        confirm.RequestConfirm();
        return true;
    }

    private void Refresh()
    {
        if (_storage.Busy) return;
        RunInBackground(_storage.RefreshAsync, nameof(_storage.RefreshAsync));
    }

    /// <summary>The list reloads once the wrapper is ready again (<see cref="IEchokrauTtsInstanceService.OnInstanceReady"/>).</summary>
    private bool Restart()
    {
        if (!_restartShown || _storage.Busy) return false;
        RunInBackground(_instance.RestartInstanceAsync, nameof(_instance.RestartInstanceAsync));
        return true;
    }

    // No await in this unsafe class: the failure is logged from a continuation.
    private void RunInBackground(Func<Task> work, string method) => Task.Run(work).ContinueWith(
        t => _log.Error(method, t.Exception!.ToString(), new EKEventId(0, TextSource.Backend)),
        TaskContinuationOptions.OnlyOnFaulted);

    public override void Dispose()
    {
        try { _storage.Changed -= _onChanged; } catch { }
        try { _instance.OnInstanceReady -= _onInstanceReady; } catch { }
        try { if (_confirmWindow?.IsOpen == true) _confirmWindow.Close(); } catch { }
        try { _confirmWindow?.Dispose(); } catch { }
        _confirmWindow = null;
        base.Dispose();
    }
}
