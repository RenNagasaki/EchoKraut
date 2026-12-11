using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;
using KamiToolKit.UI.Nodes.Layout;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// Settings › Storage › "Audio package": export/import of <c>*.ekpack</c> packages (moved out of Game Data Tools, so it
/// works without developer mode and in every mode, None included). One service serialises both directions, so a run of
/// either dims both buttons. Own progress bar and output line.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private TextButtonNode? _pkgToggle;
    private TextInputNode? _pkgPathInput;
    private StringDropDownNode? _pkgLanguageDropDown;
    private string[] _pkgLanguageLabels = [];
    private int _pkgLanguageIndex;
    private int _pendingPkgLanguageIndex = -1;
    private TextButtonNode? _pkgExportButton;
    private TextButtonNode? _pkgImportButton;
    private StatusProgressBar? _pkgProgress;
    private TextNode? _pkgOutput;
    private CancellationTokenSource? _pkgCts;

    // Written by the progress event and the continuations (any thread), drained in UpdateAudioPackage.
    private readonly object _pkgLock = new();
    private string _pkgProgressLabel = "";
    private volatile int _pkgCurrent;
    private volatile int _pkgTotal = 1;
    private string? _pkgOutputText;
    private string? _pkgTerminalStatus;

    private void BuildAudioPackageSection(ScrollingListNode list, float w)
    {
        var innerW = w - ScrollbarWidth;
        var description = WrappedLabel(
            Loc.S("Pack all your generated audio into a single file you can pass on, or read such " +
                  "a package from someone else. The package carries the NPC, language and voice of " +
                  "every file, so the receiving installation assigns them correctly. Clips that " +
                  "speak your own character's name are never exported — their shareable " +
                  "\"Adventurer\" variants are."),
            innerW);
        description.Size = new Vector2(innerW, 72);

        _pkgPathInput = Input(Loc.S("Package file"), innerW, 260, PackagePaths.DefaultPackagePath(_config.LocalSaveLocation), _ => { });

        _pkgLanguageLabels =
        [
            Loc.S("All languages"), Loc.S("Japanese"), Loc.S("English"), Loc.S("German"), Loc.S("French"),
        ];
        _pkgLanguageIndex = 0;
        _pendingPkgLanguageIndex = -1;
        var languageDropDown = _pkgLanguageDropDown = new StringDropDownNode
        {
            Size = new Vector2(180, 28),
            MaxListOptions = 5,
            Options = new List<string>(_pkgLanguageLabels),
        };
        languageDropDown.SelectedOption = _pkgLanguageLabels[0];
        languageDropDown.LabelNode.String = _pkgLanguageLabels[0];
        // Reading the dropdown inside its own callback crashes; the index is applied next frame.
        languageDropDown.OnOptionSelected = selected => _pendingPkgLanguageIndex = Array.IndexOf(_pkgLanguageLabels, selected);

        _pkgExportButton = Button(Loc.S("Export Package"), 160, OnPackageExportClick);
        _pkgImportButton = Button(Loc.S("Import Package"), 160, OnPackageImportClick);
        var row = new HorizontalListNode { Size = new Vector2(innerW, 28), ItemSpacing = 6 };
        row.AddNode(_pkgExportButton);
        row.AddNode(_pkgImportButton);
        row.AddNode(languageDropDown);

        _pkgProgress = new StatusProgressBar { Size = new Vector2(innerW, 24) };
        _pkgProgress.ActionText = Loc.S("Idle");
        _pkgProgress.SetProgress(0f, string.Empty);

        _pkgOutput = Label(Loc.S("No package operation run yet."), innerW);
        _pkgOutput.AddTextFlags(TextFlags.WordWrap | TextFlags.MultiLine);
        _pkgOutput.Size = new Vector2(innerW, 36);

        _pkgToggle = CreateCollapsibleSection(list, Loc.S("Audio package"), w, true,
            [description, _pkgPathInput, row, _pkgProgress, _pkgOutput]);
    }

    /// <summary>Dropdown index → <c>ClientLanguage</c> value (0=JP, 1=EN, 2=DE, 3=FR), null = all.</summary>
    private int? PackageLanguageFilter() => _pkgLanguageIndex <= 0 ? null : _pkgLanguageIndex - 1;

    private string PackagePathInput() => (_pkgPathInput?.String.ToString() ?? string.Empty).Trim();

    private void OnPackageExportClick()
    {
        if (_audioPackage.IsRunning) return;
        var path = PackagePathInput();
        if (string.IsNullOrWhiteSpace(path))
        {
            SetPackageOutput(Loc.S("Enter a target file for the package first."));
            return;
        }

        var ct = StartPackageRun(Loc.S("Exporting audio package"), Loc.S("Export running..."));
        _audioPackage.ExportAsync(path, PackageLanguageFilter(), ct).ContinueWith(t =>
        {
            if (FinishedBadly(t, "Export failed", r => r.Error)) return;
            var r = t.Result;
            FinishPackageRun(
                $"{Loc.S("Package written")}: {r.PackagePath}\n" +
                $"{Loc.S("Files")}: {r.Exported} · {Loc.S("Missing on disk")}: {r.SkippedMissingFile} · " +
                $"{Loc.S("Personal clips skipped")}: {r.SkippedPersonal} · " +
                $"{Loc.S("Size")}: {r.BytesWritten / (1024 * 1024)} MB",
                Loc.S("Done"));
        }, TaskScheduler.Default);
    }

    private void OnPackageImportClick()
    {
        if (_audioPackage.IsRunning) return;
        var path = PackagePathInput();
        if (string.IsNullOrWhiteSpace(path))
        {
            SetPackageOutput(Loc.S("Enter the package file to import first."));
            return;
        }

        var ct = StartPackageRun(Loc.S("Importing audio package"), Loc.S("Import running..."));
        _audioPackage.ImportAsync(path, ct).ContinueWith(t =>
        {
            if (FinishedBadly(t, "Import failed", r => r.Error)) return;
            var r = t.Result;
            FinishPackageRun(
                $"{Loc.S("Package imported")}\n" +
                $"{Loc.S("Clips")}: {r.Imported} · {Loc.S("New characters")}: {r.CreatedCharacters} · " +
                $"{Loc.S("New dialogues")}: {r.CreatedClips} · " +
                $"{Loc.S("Already present")}: {r.SkippedExistingFile} · {Loc.S("Failed")}: {r.Failed}",
                Loc.S("Done"));
        }, TaskScheduler.Default);
    }

    private CancellationToken StartPackageRun(string progressLabel, string output)
    {
        _pkgCts?.Dispose();
        _pkgCts = new CancellationTokenSource();
        SetPackageProgress(progressLabel, 0, 0);
        SetPackageOutput(output);
        return _pkgCts.Token;
    }

    /// <summary>Reports a cancelled or failed run; true when the caller has nothing left to report.</summary>
    private bool FinishedBadly<T>(Task<T> t, string failedKey, Func<T, string?> errorOf)
    {
        if (t.IsCanceled)
        {
            FinishPackageRun(Loc.S("Cancelled"), Loc.S("Cancelled"));
            return true;
        }
        var error = t.IsFaulted ? t.Exception?.GetBaseException().Message : errorOf(t.Result);
        if (!t.IsFaulted && error == null) return false;
        FinishPackageRun($"{Loc.S(failedKey)}: {error}", Loc.S(PlayerStatusFailed));
        return true;
    }

    private void FinishPackageRun(string output, string status)
    {
        lock (_pkgLock)
        {
            _pkgOutputText = output;
            _pkgTerminalStatus = status;
        }
    }

    private void OnPackageProgress(string label, int current, int total) => SetPackageProgress(label, current, total);

    private void SetPackageProgress(string label, int current, int total)
    {
        lock (_pkgLock) _pkgProgressLabel = label;
        _pkgCurrent = current;
        _pkgTotal = total > 0 ? total : 1;
    }

    private void SetPackageOutput(string text)
    {
        lock (_pkgLock) _pkgOutputText = text;
    }

    /// <summary>Per-frame sync; node writes only when something changed.</summary>
    private void UpdateAudioPackage()
    {
        if (_pendingPkgLanguageIndex >= 0)
        {
            _pkgLanguageIndex = _pendingPkgLanguageIndex;
            _pendingPkgLanguageIndex = -1;
        }

        var running = _audioPackage.IsRunning;
        Dim(_pkgExportButton, !running);
        Dim(_pkgImportButton, !running);

        string? output, terminal, label;
        lock (_pkgLock)
        {
            output = _pkgOutputText;
            _pkgOutputText = null;
            label = _pkgProgressLabel;
            terminal = running ? null : _pkgTerminalStatus;
            if (!running) _pkgTerminalStatus = null;
        }

        if (output != null && _pkgOutput != null)
        {
            _pkgOutput.String = output;
            var measured = _pkgOutput.GetTextDrawSize(false).Y;
            if (measured > 0 && Math.Abs(measured + 6 - _pkgOutput.Size.Y) > 0.5f)
            {
                _pkgOutput.Size = new Vector2(_pkgOutput.Size.X, measured + 6);
                _settingsPanels[3]?.RecalculateLayout();
            }
        }

        if (_pkgProgress == null) return;
        if (running)
        {
            var total = _pkgTotal;
            var current = _pkgCurrent;
            _pkgProgress.ActionText = label;
            _pkgProgress.SetProgress(total > 0 ? (float)current / total : 0f, total > 0 ? $"{current}/{total}" : string.Empty);
        }
        else if (terminal != null)
        {
            _pkgProgress.ActionText = terminal;
        }
    }

    private void DisposeAudioPackage()
    {
        _pkgCts?.Cancel();
        _pkgCts?.Dispose();
        _pkgCts = null;
    }
}
