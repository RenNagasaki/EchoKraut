using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echotools.Logging.Enums;
using Echokraut.Localization;
using Echokraut.Services;
using Echotools.Logging.Services;
using Echotools.UI;
using Echokraut.Windows.E2eUi;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;
using KamiToolKit.UI.Nodes.Layout;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// Bulk data-pipeline window (developer mode): quest dialog harvest, NPC attribution repair,
/// quest Lua debug and game-voice assignment. Lives separately from <see cref="NativeConfigWindow"/> so Settings stays
/// focused on per-feature toggles. See <c>plans/game-data-tools-window.md</c>.
/// </summary>
public sealed unsafe class NativeGameDataToolsWindow : NativeAddon, E2eUi.IE2eSweepable
{
    // Terminal status texts shared by every section's completion handler. They are also the
    // Loc keys — see Localization/Loc.cs.
    private const string StatusCancelled = "Cancelled";
    private const string StatusFailed = "Failed — see logs";
    private const string StatusDone = "Done";

    private readonly IDialogHarvestService _dialogHarvest;
    private readonly INpcAttributionRepairService _repair;
    private readonly IClientState _clientState;
    private readonly ILogService _log;
    private readonly Configuration _config;
    private readonly IGameVoiceCharacterService _gameVoiceCharacters;
    private readonly Action _toggleGameVoiceCharacters;

    // ── Assign game voices (plan game-voice-reference §11.5) ─────────────────
    private GameVoiceAssignmentSession? _gvaSession;
    private TextNode? _gvaEntryLabel;
    private TextInputNode? _gvaNameInput;
    private TextNode? _gvaStatusLabel;
    private string _gvaTypedName = string.Empty;

    // ── Quest Dialog Harvest section ─────────────────────────────────────────
    private TextButtonNode? _harvestButton;
    private CancellationTokenSource? _harvestCts;
    private TextInputNode? _debugQuestIdInput;
    private TextButtonNode? _debugExportButton;
    private StringDropDownNode? _questTypeDropDown;

    /// <summary>
    /// E2E stage <c>ui</c>: both dropdowns opened and closed (every button here starts a job); their picks are controls
    /// (plan › C1) — each only sets what the next button press reads.
    /// </summary>
    E2eUi.E2eSweepSteps E2eUi.IE2eSweepable.SweepSteps() => new E2eUi.E2eSweepSteps()
        // No tab or page hides it; its section fold collapses it, but the open popup covers the fold, so no declared switch.
        .DropDownCase(DropDownNames.QuestType, _questTypeDropDown, () => true)
        .Pick(DropDownNames.QuestType, _questTypeDropDown)
        // Collapsed by default: a stage that reads inside it expands it first (view state only).
        .Action(AssignToggleStep, _assignToggle?.OnClick)
        // The maintenance walk (stage game-voice, part assign-window): its own buttons, the stage owns the outcome.
        .Type("gva-name", _gvaNameInput)
        .Action(OwnedWindowActions.AssignLoad, OnGameVoiceReportLoad)
        .Action(OwnedWindowActions.AssignAssign, () => GameVoiceStep(s => s.Assign(_gvaTypedName)))
        .Action(OwnedWindowActions.AssignExport, OnGameVoiceExport);

    internal const string AssignToggleStep = "section:assign:toggle";
    private TextButtonNode? _assignToggle;
    private string[]? _questTypeLabels;
    // Maps dropdown index → questTypeFilter passed to RunAsync.
    //   index 0 (All)      → null  (everything)
    //   index 1..6         → 1..6  (specific QuestType)
    //   index 7 (Non-Quest)→ 0     (QuestType.None — DefaultTalk etc.)
    private int _selectedQuestTypeIndex;
    private int _pendingQuestTypeSelection = -1;

    // ── Progress bar (harvest) ───────────────────────────────────────────────
    // Drives harvest progress and idle status; the Characters tab has its own bar for generation.
    private StatusProgressBar? _progressBar;

    // ── NPC Attribution Repair section ───────────────────────────────────────
    // Walks character_instances + Lumina to detect mis-attributed instances (e.g. Alisaie's
    // dialog landing under "???" or another NPC because the live alias resolver picked the
    // wrong candidate before the BaseId-first fix). Dry-run renders a report; apply executes
    // the moves and merges.
    private TextButtonNode? _repairDryRunButton;
    private TextButtonNode? _repairApplyButton;
    private TextNode? _repairOutput;
    private NpcAttributionRepairReport? _lastRepairReport;
    private CancellationTokenSource? _repairCts;
    private volatile bool _repairBusy;

    /// <summary>
    /// True while an operation of this window runs that closing it would cut off. Harvest is covered by
    /// <see cref="IBatchModeService"/>; Lua debug export and assignment steps run synchronously in one frame.
    /// </summary>
    internal bool IsBusy => _repairBusy;
    private string _repairOutputText = string.Empty;
    private volatile bool _repairOutputDirty;

    // ── Bottom row: shortcuts to other plugin windows ────────────────────────
    private DynamicIconButtonNode? _configButton;
    private DynamicIconButtonNode? _charactersButton;
    private readonly Action _openMainWindow;
    private readonly Action _openCharactersList;

    // Volatile snapshots written by event handlers (any thread) and drained in OnUpdate.
    private string _harvestLabel = string.Empty;
    private volatile int _harvestCurrent;
    private volatile int _harvestTotal = 1;
    /// <summary>One-shot terminal status (Done/Cancelled/Failed) shown once the active run ends.</summary>
    private string _terminalStatus = string.Empty;
    private bool _terminalStatusDirty;
    private readonly object _statusLock = new();
    private readonly DropDownRegistry _dropDowns;

    public NativeGameDataToolsWindow(
        IDialogHarvestService dialogHarvest,
        INpcAttributionRepairService repair,
        IClientState clientState,
        ILogService log,
        Configuration config,
        IGameVoiceCharacterService gameVoiceCharacters,
        Action openMainWindow,
        Action openCharactersList,
        Action toggleGameVoiceCharacters,
        DropDownRegistry dropDowns)
    {
        _dropDowns = dropDowns;
        _gameVoiceCharacters = gameVoiceCharacters;
        _toggleGameVoiceCharacters = toggleGameVoiceCharacters;
        _dialogHarvest = dialogHarvest;
        _repair = repair;
        _clientState = clientState;
        _log = log;
        _config = config;
        _openMainWindow = openMainWindow;
        _openCharactersList = openCharactersList;

        _dialogHarvest.ProgressChanged += OnHarvestLabel;
        _dialogHarvest.ProgressCountChanged += OnHarvestCount;
    }

    public override void Dispose()
    {
        try { _dialogHarvest.ProgressChanged -= OnHarvestLabel; } catch { }
        try { _dialogHarvest.ProgressCountChanged -= OnHarvestCount; } catch { }
        _harvestCts?.Cancel();
        _harvestCts?.Dispose();
        _repairCts?.Cancel();
        _repairCts?.Dispose();
        base.Dispose();
    }

    protected override void OnSetup(AtkUnitBase* addon, Span<AtkValue> atkValueSpan)
    {
        _dropDowns.Forget(this);
        var pos = ContentStartPosition;
        var size = ContentSize;
        var w = size.X;

        // Layout: progress bar pinned at the very top, action sections in a scrollable
        // middle area, shortcut buttons pinned at the bottom-left. The progress bar is
        // primary feedback, so it gets the most prominent slot.
        const float progressBarHeight = 28f;
        const float gap = 4f;
        const float bottomBtnSize = 28f;
        var progressBarY = pos.Y;
        var listY = pos.Y + progressBarHeight + gap;
        var bottomRowY = pos.Y + size.Y - bottomBtnSize;
        var listHeight = size.Y - progressBarHeight - gap - bottomBtnSize - gap;

        var list = new ScrollingListNode
        {
            Position = new Vector2(pos.X, listY),
            Size = new Vector2(size.X, listHeight),
            FitWidth = true,
            ItemSpacing = 4,
        };

        // ── Quest Dialog Harvest ─────────────────────────────────────────────
        var questDesc = WrappedLabel(
            Loc.S("Scan game data for NPC dialog text and persist linked entries to the database. " +
                  "Use this to populate or refresh your voice clip catalog after a game patch."),
            w);

        _harvestButton = Button(Loc.S("Start Harvest"), 160, OnHarvestClick);

        // Quest type filter — mirrors the dropdown in the VC Manager so the user can scope
        // the harvest to a single quest category (or non-quest dialog only).
        _questTypeLabels = new[]
        {
            Loc.S("All"), Loc.S("Main Scenario"), Loc.S("Side Quest"),
            Loc.S("Unlock / Class Quest"), Loc.S("Beast Tribe"),
            Loc.S("Repeatable"), Loc.S("Seasonal Event"), Loc.S("Non-Quest Dialog")
        };
        _questTypeDropDown = new StringDropDownNode
        {
            Size = new Vector2(180, 28),
            MaxListOptions = 8,
            Options = new System.Collections.Generic.List<string>(_questTypeLabels),
        };
        _dropDowns.Register(this, DropDownNames.QuestType, _questTypeDropDown);
        _questTypeDropDown.SelectedOption = _questTypeLabels[0];
        _questTypeDropDown.LabelNode.String = _questTypeLabels[0];
        _questTypeDropDown.OnOptionSelected = selected => _pendingQuestTypeSelection = Array.IndexOf(_questTypeLabels, selected);

        var harvestRow = new HorizontalListNode { Size = new Vector2(w, 28), ItemSpacing = 6 };
        harvestRow.AddNode(_harvestButton);
        harvestRow.AddNode(_questTypeDropDown);

        var harvestToggle = CreateCollapsibleSection(list, Loc.S("Quest Dialog Harvest"), w, false,
            [questDesc, harvestRow]);
        var foldHarvest = harvestToggle.OnClick;
        harvestToggle.OnClick = () =>
        {
            if (harvestRow.IsVisible) _dropDowns.CollapseOpen(this);
            foldHarvest?.Invoke();
        };

        list.AddNode(Separator(w));


        // ── NPC Attribution Repair ───────────────────────────────────────────
        var repairDesc = WrappedLabel(
            Loc.S("Walk the database and fix NPC dialogues that ended up under the wrong character " +
                  "(e.g. anonymous \"???\" speakers attributed to the first match instead of the real NPC). " +
                  "Dry-Run shows what would change; Apply moves the dialogues to the correct character " +
                  "and deletes empty character rows. No audio files are deleted."),
            w);

        _repairDryRunButton = Button(Loc.S("Dry Run"), 140, OnRepairDryRunClick);
        _repairApplyButton = Button(Loc.S("Apply Repair"), 160, OnRepairApplyClick);
        // Apply stays disabled until a dry-run produced a non-empty report.
        _repairApplyButton.IsEnabled = false;

        var repairRow = new HorizontalListNode { Size = new Vector2(w, 28), ItemSpacing = 6 };
        repairRow.AddNode(_repairDryRunButton);
        repairRow.AddNode(_repairApplyButton);

        _repairOutput = new TextNode
        {
            Size = new Vector2(w, 140),
            String = Loc.S("Press Dry Run to scan the database."),
            FontType = FontType.Axis,
            FontSize = 12,
            TextColor = LabelColor,
        };
        _repairOutput.AddTextFlags(TextFlags.WordWrap | TextFlags.MultiLine);

        CreateCollapsibleSection(list, Loc.S("NPC Attribution Repair"), w, true,
            [repairDesc, repairRow, _repairOutput]);

        list.AddNode(Separator(w));

        // ── Quest Lua Debug ──────────────────────────────────────────────────
        // Developer / power-user tool — emits the disassembled Lua script + bytecode trace
        // for a single quest so its ACTOR→text mapping can be inspected. Collapsed by default.
        var luaDebugDesc = WrappedLabel(
            Loc.S("Export the disassembled Lua script and bytecode trace for a single quest. " +
                  "Used to investigate why a quest's NPC dialog isn't getting matched."),
            w);

        _debugQuestIdInput = Input("Quest ID", 120, 10, "65614", _ => { });
        _debugExportButton = Button(Loc.S("Export Quest Lua Debug"), 200, OnDebugExportClick);

        var luaDebugRow = new HorizontalListNode { Size = new Vector2(w, 28), ItemSpacing = 6 };
        luaDebugRow.AddNode(_debugQuestIdInput);
        luaDebugRow.AddNode(_debugExportButton);

        CreateCollapsibleSection(list, Loc.S("Quest Lua Debug"), w, true,
            [luaDebugDesc, luaDebugRow]);

        list.AddNode(Separator(w));

        // ── Assign game voices: maintainer tool for the base file of the game-voice characters ─────
        var gvaDesc = WrappedLabel(
            Loc.S("For maintainers: walk through the speaker tokens the game-voice index could not match to an NPC " +
                  "(report of the last index build). Decisions apply at once on this PC; \"Export for the repo\" writes " +
                  "all game voice characters as the base file to hand in, so every user gets the same matching."),
            w);
        gvaDesc.Size = new Vector2(w, 52);
        _gvaEntryLabel = WrappedLabel(Loc.S("No report loaded."), w);
        _gvaEntryLabel.Size = new Vector2(w, 110);
        _gvaNameInput = Input(Loc.S("English NPC name"), w - 16, 80, string.Empty, v => _gvaTypedName = v);
        _gvaStatusLabel = WrappedLabel(string.Empty, w);

        var gvaLoadRow = new HorizontalListNode { Size = new Vector2(w, 28), ItemSpacing = 6 };
        gvaLoadRow.AddNode(Button(Loc.S("Load report"), 140, OnGameVoiceReportLoad));
        gvaLoadRow.AddNode(Button(Loc.S("Export for the repo"), 160, OnGameVoiceExport));
        gvaLoadRow.AddNode(Button(Loc.S("Game voice characters..."), 180, _toggleGameVoiceCharacters));
        var gvaActionRow = new HorizontalListNode { Size = new Vector2(w, 28), ItemSpacing = 6 };
        gvaActionRow.AddNode(Button(Loc.S("Assign"), 100, () => GameVoiceStep(s => s.Assign(_gvaTypedName))));
        gvaActionRow.AddNode(Button(Loc.S("No game voice"), 140, () => GameVoiceStep(s => s.Disable())));
        gvaActionRow.AddNode(Button(Loc.S("Skip"), 90, () => GameVoiceStep(s => { s.Skip(); return true; })));
        gvaActionRow.AddNode(Button(Loc.S("Back"), 90, () => GameVoiceStep(s => { s.Back(); return true; })));

        _assignToggle = CreateCollapsibleSection(list, Loc.S("Assign game voices"), w, true,
            [gvaDesc, gvaLoadRow, _gvaEntryLabel, _gvaNameInput, gvaActionRow, _gvaStatusLabel]);

        AddNode(list);

        // ── Progress bar (harvest) — pinned at the very top ──────────────────
        _progressBar = new StatusProgressBar
        {
            Position = new Vector2(pos.X, progressBarY),
            Size = new Vector2(size.X, progressBarHeight),
        };
        _progressBar.ActionText = Loc.S("Idle");
        _progressBar.SetProgress(0f, string.Empty);
        AddNode(_progressBar);

        // ── Bottom row: Config + Characters list shortcuts ───────────────────
        // ImageNode-routed events are mandatory in NativeAddon
        // contexts (only those fire reliably; ButtonClick is silent here).
        _configButton = new DynamicIconButtonNode
        {
            Position = new Vector2(pos.X, bottomRowY),
            Size = new Vector2(bottomBtnSize, bottomBtnSize),
            Icon = CircleButtonIcon.GearCog,
            Tooltip = Loc.S("Open the Echokraut window"),
            OnClick = () => _openMainWindow(),
        };
        WireIconButtonHover(_configButton, () => _configButton != null,
            _configButton.ShowTooltip, _configButton.HideTooltip);
        AddNode(_configButton);

        // Characters list button — UV (112, 28) on Character.tex = CircleButtonIcon.MusicNote.
        _charactersButton = new DynamicIconButtonNode
        {
            Position = new Vector2(pos.X + bottomBtnSize + gap, bottomRowY),
            Size = new Vector2(bottomBtnSize, bottomBtnSize),
            Icon = CircleButtonIcon.MusicNote,
            Tooltip = Loc.S("Open the Characters list"),
            OnClick = _openCharactersList,
        };
        WireIconButtonHover(_charactersButton, () => _charactersButton != null,
            _charactersButton.ShowTooltip, _charactersButton.HideTooltip);
        AddNode(_charactersButton);
    }

    protected override void OnUpdate(AtkUnitBase* addon)
    {
        _log.UpdateMainThreadLogs();

        // Process deferred quest-type dropdown selection (TextDropDownNode crashes if we read
        // it inside its own OnOptionSelected callback — defer to the next frame).
        if (_pendingQuestTypeSelection >= 0)
        {
            _selectedQuestTypeIndex = _pendingQuestTypeSelection;
            _pendingQuestTypeSelection = -1;
        }

        UpdateProgressBar();
        UpdateRepairOutput();
        ClampToScreen(addon);
    }

    private void UpdateRepairOutput()
    {
        if (!_repairOutputDirty || _repairOutput == null) return;
        string text;
        lock (_statusLock)
        {
            text = _repairOutputText;
            _repairOutputDirty = false;
        }
        _repairOutput.String = text ?? string.Empty;
        // Resize the node so wrapped multi-line content stays fully visible.
        var measured = _repairOutput.GetTextDrawSize(false).Y;
        if (measured > 0)
            _repairOutput.Size = new Vector2(_repairOutput.Size.X, measured + 6);

        // Enable/disable Apply based on whether the latest report has actionable rows.
        if (_repairApplyButton != null)
            _repairApplyButton.IsEnabled = !_repairBusy && _lastRepairReport != null && _lastRepairReport.Actions.Count > 0;
        if (_repairDryRunButton != null)
            _repairDryRunButton.IsEnabled = !_repairBusy;
    }

    /// <summary>Translates the dropdown selection into the <c>questTypeFilter</c> argument
    /// of <see cref="IDialogHarvestService.RunAsync"/>.</summary>
    private int? GetQuestTypeFilter()
    {
        // 0 → All (no filter), 1..6 → specific QuestType, 7 → None / non-quest only
        var idx = _selectedQuestTypeIndex;
        if (idx <= 0) return null;        // All
        if (idx == 7) return 0;           // QuestType.None
        return idx;                       // 1..6
    }

    /// <summary>
    /// Drive the progress bar from the harvest run state. Idle state shows the last terminal
    /// status (Done/Cancelled/Failed) until the next run starts.
    /// </summary>
    private void UpdateProgressBar()
    {
        if (_progressBar == null) return;

        string harvestLabel;
        lock (_statusLock) harvestLabel = _harvestLabel;

        if (ShowRunProgress(_dialogHarvest.IsRunning, harvestLabel, _harvestCurrent, _harvestTotal)) return;

        // Idle: surface the most recent terminal status (or default Idle text) and freeze the
        // bar at its last value so the user sees what the last run accomplished.
        if (_terminalStatusDirty)
        {
            string text;
            lock (_statusLock)
            {
                text = _terminalStatus;
                _terminalStatusDirty = false;
            }
            _progressBar.ActionText = string.IsNullOrEmpty(text) ? Loc.S("Idle") : text;
        }
    }

    /// <summary>
    /// Drives the bar for one run. Returns true when that run owns the bar.
    /// </summary>
    private bool ShowRunProgress(bool isRunning, string label, int current, int total)
    {
        if (!isRunning || _progressBar == null) return false;

        _progressBar.ActionText = label;
        var fraction = total > 0 ? (float)current / total : 0f;
        _progressBar.SetProgress(fraction, total > 0 ? $"{current}/{total}" : string.Empty);
        return true;
    }

    private static unsafe void ClampToScreen(AtkUnitBase* addon)
    {
        if (addon == null) return;
        var stage = FFXIVClientStructs.FFXIV.Component.GUI.AtkStage.Instance();
        if (stage == null) return;
        var screen = stage->ScreenSize;
        var w = addon->GetScaledWidth(true);
        var h = addon->GetScaledHeight(true);
        var minX = (short)(-w / 2);
        var maxX = (short)(screen.Width - w / 2);
        var minY = (short)(-h / 2);
        var maxY = (short)(screen.Height - h / 2);
        if (addon->X < minX) addon->X = minX;
        if (addon->X > maxX) addon->X = maxX;
        if (addon->Y < minY) addon->Y = minY;
        if (addon->Y > maxY) addon->Y = maxY;
    }

    // ── Quest Harvest handlers ───────────────────────────────────────────────

    private void OnHarvestClick()
    {
        if (_dialogHarvest.IsRunning)
        {
            _harvestCts?.Cancel();
            if (_harvestButton != null)
                _harvestButton.String = Loc.S("Start Harvest");
        }
        else
        {
            _harvestCts?.Dispose();
            _harvestCts = new CancellationTokenSource();
            if (_harvestButton != null)
                _harvestButton.String = Loc.S("Stop Harvest");
            // Reset bar so we don't start with stale extract counts.
            lock (_statusLock) _harvestLabel = Loc.S("Starting...");
            _harvestCurrent = 0;
            _harvestTotal = 1;
            var filter = GetQuestTypeFilter();
            _ = _dialogHarvest.RunAsync(_clientState.ClientLanguage, _harvestCts.Token, filter).ContinueWith(t =>
            {
                if (_harvestButton != null)
                    _harvestButton.String = Loc.S("Start Harvest");
                SetTerminalStatus(t.IsFaulted ? Loc.S(StatusFailed)
                    : t.IsCanceled ? Loc.S(StatusCancelled)
                    : Loc.S(StatusDone));
            });
        }
    }

    private void OnDebugExportClick()
    {
        var questIdStr = _debugQuestIdInput?.String ?? string.Empty;
        if (uint.TryParse(questIdStr, out var qid))
            _dialogHarvest.ExportQuestLuaDebug(qid);
    }


    private void OnHarvestLabel(string label)
    {
        lock (_statusLock) _harvestLabel = label;
    }

    private void OnHarvestCount(int current, int total)
    {
        _harvestCurrent = current;
        _harvestTotal = total > 0 ? total : 1;
    }

    private void SetTerminalStatus(string text)
    {
        lock (_statusLock)
        {
            _terminalStatus = text;
            _terminalStatusDirty = true;
        }
    }

    // ── NPC Attribution Repair handlers ──────────────────────────────────────

    private void OnRepairDryRunClick()
    {
        RunRepairOperation(
            Loc.S("Scanning database — please wait..."),
            Loc.S("Dry run cancelled."),
            Loc.S("Dry run failed: {0}"),
            ct =>
            {
                var report = _repair.BuildDryRunReport(ct);
                _lastRepairReport = report;
                SetRepairOutput(FormatRepairReport(report));
            });
    }

    private void OnRepairApplyClick()
    {
        var report = _lastRepairReport;
        if (report == null || report.Actions.Count == 0) return;

        RunRepairOperation(
            string.Format(Loc.S("Applying repair to {0} entries..."), report.Actions.Count),
            Loc.S("Apply cancelled."),
            Loc.S("Apply failed: {0}"),
            ct =>
            {
                var result = _repair.Apply(report, ct);
                SetRepairOutput(FormatRepairResult(result));
                // Clear the report — applying it consumes it; a fresh dry-run is required
                // to surface anything that's now drifted.
                _lastRepairReport = null;
            });
    }

    /// <summary>
    /// Shared scaffolding for the repair handlers: guards against re-entrancy, shows the start
    /// message, runs <paramref name="body"/> on a background task with a fresh cancellation token,
    /// and reports cancellation/failure uniformly. <paramref name="failFormat"/> is a "{0}"
    /// format string for the exception message.
    /// </summary>
    private void RunRepairOperation(string startMessage, string cancelMessage, string failFormat, Action<CancellationToken> body)
    {
        if (_repairBusy) return;
        _repairBusy = true;
        SetRepairOutput(startMessage);
        _repairCts?.Dispose();
        _repairCts = new CancellationTokenSource();
        var ct = _repairCts.Token;

        Task.Run(() =>
        {
            try
            {
                body(ct);
            }
            catch (OperationCanceledException)
            {
                SetRepairOutput(cancelMessage);
            }
            catch (Exception ex)
            {
                SetRepairOutput(string.Format(failFormat, ex.Message));
            }
            finally
            {
                _repairBusy = false;
            }
        }, ct);
    }

    private void SetRepairOutput(string text)
    {
        lock (_statusLock)
        {
            _repairOutputText = text;
            _repairOutputDirty = true;
        }
    }

    private static string FormatRepairReport(NpcAttributionRepairReport report)
    {
        if (report.Actions.Count == 0)
        {
            return string.Format(
                Loc.S("Scanned {0} instances. No repairs needed — every dialog is attributed to its canonical NPC. Skipped: {1} without Lumina row, {2} without a canonical character row in the DB."),
                report.TotalInstancesScanned, report.SkippedNoLuminaRow, report.SkippedNoCanonicalInDb);
        }

        // Cap the per-action preview so the multi-line text stays readable; surface aggregate
        // counts for the rest. Apply still processes the full list.
        const int previewCount = 15;
        var preview = string.Join("\n", report.Actions
            .Take(previewCount)
            .Select(a => string.Format(
                "  {0} #{1} (clips~{2}) -> {3} #{4} [baseId={5}, lang={6}]",
                a.OldCharacterName, a.OldCharacterId, a.VoiceClipCount,
                a.CanonicalName, a.NewCharacterId, a.NpcBaseId, a.Language)));

        var rest = report.Actions.Count - previewCount;
        var more = rest > 0 ? "\n" + string.Format(Loc.S("...and {0} more."), rest) : string.Empty;

        return string.Format(
            Loc.S("Found {0} mis-attributed instances out of {1} scanned. Skipped: {2} without Lumina row, {3} without canonical character row.\n\n{4}{5}\n\nPress Apply Repair to move the dialogues to the correct characters."),
            report.Actions.Count, report.TotalInstancesScanned, report.SkippedNoLuminaRow, report.SkippedNoCanonicalInDb,
            preview, more);
    }

    private static string FormatRepairResult(NpcAttributionRepairResult result)
    {
        return string.Format(
            Loc.S("Repair applied. Reassigned {0} instances, moved {1} voice clips, merged-and-deleted {2} duplicate clips, deleted {3} emptied character rows. Re-open the Characters tab to see the cleaned view."),
            result.InstancesReassigned, result.VoiceClipsMoved, result.VoiceClipsMergedAndDeleted, result.CharactersDeleted);
    }

    // ── Local node factories ─────────────────────────────────────────────────


    /// <summary>Multi-line word-wrapped label sized for a row width.</summary>
    private string GameVoiceHarvestDir() => GameVoiceReferenceService.HarvestDirectoryOf(_config);

    private void OnGameVoiceReportLoad()
    {
        var path = System.IO.Path.Combine(GameVoiceHarvestDir(), GameVoiceReferenceService.UnmatchedReportFile(_clientState.ClientLanguage));
        var report = GameVoiceAssignmentSession.Load(path);
        if (report == null)
        {
            _gvaSession = null;
            SetGameVoiceStatus(string.Format(Loc.S("No report at {0} — build the game-voice index first (Backend tab)."), path));
            ShowGameVoiceEntry();
            return;
        }
        _gvaSession = new GameVoiceAssignmentSession(_gameVoiceCharacters, report);
        SetGameVoiceStatus(string.Format(Loc.S("{0} token(s) to check (report of {1:yyyy-MM-dd HH:mm})."), _gvaSession.Count, report.CreatedUtc.ToLocalTime()));
        ShowGameVoiceEntry();
    }

    private void GameVoiceStep(Func<GameVoiceAssignmentSession, bool> action)
    {
        if (_gvaSession == null) return;
        try
        {
            if (!action(_gvaSession)) return;
        }
        catch (Exception ex)
        {
            _log.Error(nameof(GameVoiceStep), ex.ToString(), new EKEventId(0, TextSource.None));
            SetGameVoiceStatus(Loc.S(StatusFailed));
            return;
        }
        SetGameVoiceStatus(string.Format(Loc.S("Assigned {0}, no game voice {1} (saved locally, effective now)."), _gvaSession.Assigned, _gvaSession.Disabled));
        ShowGameVoiceEntry();
    }

    private void ShowGameVoiceEntry()
    {
        if (_gvaEntryLabel == null || _gvaNameInput == null) return;
        var entry = _gvaSession?.Current;
        if (_gvaSession == null || entry == null)
        {
            _gvaEntryLabel.String = _gvaSession == null ? Loc.S("No report loaded.") : Loc.S("All tokens of the report handled.");
            return;
        }
        var suggestions = entry.Suggestions.Count == 0 ? "-" : string.Join(", ", entry.Suggestions.Select(c => $"{c.NpcName} ({c.Score:0.00})"));
        _gvaEntryLabel.String =
            $"{_gvaSession.Index + 1}/{_gvaSession.Count}  {entry.Token.ToUpperInvariant()} · {string.Format(Loc.S("{0} clip(s)"), entry.Clips)}\n" +
            string.Join("\n", entry.Samples.Select(t => "„" + (t.Length > 110 ? t[..110] + "…" : t) + "“")) + "\n" +
            Loc.S("Suggestions") + ": " + suggestions;
        _gvaTypedName = _gvaSession.SuggestedName;
        _gvaNameInput.String = _gvaTypedName;
    }

    private void OnGameVoiceExport()
    {
        try
        {
            var path = NativeGameVoiceCharactersWindow.RepoExportPath(_config);
            SetGameVoiceStatus(NativeGameVoiceCharactersWindow.ExportStatus(_gameVoiceCharacters.ExportForRepo(path), path));
        }
        catch (Exception ex)
        {
            _log.Error(nameof(OnGameVoiceExport), ex.ToString(), new EKEventId(0, TextSource.None));
            SetGameVoiceStatus(Loc.S(StatusFailed));
        }
    }

    private void SetGameVoiceStatus(string text)
    {
        if (_gvaStatusLabel != null) _gvaStatusLabel.String = text;
    }

    private static TextNode WrappedLabel(string text, float width)
    {
        var node = new TextNode
        {
            Size = new Vector2(width, 36),
            String = text,
            FontType = FontType.Axis,
            FontSize = 12,
            TextColor = LabelColor,
        };
        node.AddTextFlags(TextFlags.WordWrap | TextFlags.MultiLine);
        // Estimate height after wrapping; KamiToolKit doesn't auto-resize TextNode height.
        var measured = node.GetTextDrawSize(false).Y;
        if (measured > 0)
            node.Size = new Vector2(width, measured + 6);
        return node;
    }




}
