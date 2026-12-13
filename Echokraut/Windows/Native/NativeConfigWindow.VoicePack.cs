using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.UI.Nodes;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// Voices tab › voice sources page › "Voice pack": the curated, freely-licensed voice pack download (moved out of Game
/// Data Tools so it needs no developer mode). Its own panel above the game voice panel, as high as its controls
/// (<c>NativeConfigWindow.VoiceSources.cs</c>). Own progress bar and status line; the target comes from <see cref="VoicePackTarget"/>.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    /// <summary>Terminal status of a failed run; Game Data Tools' "see logs" points to a log only developers have.</summary>
    internal const string PlayerStatusFailed = "Failed - details in the Dalamud log (/xllog).";

    private ScrollingListNode? _vpPanel;
    private TextNode? _vpTargetLabel;
    private string _vpTargetText = "";
    private TextButtonNode? _vpButton;
    private bool? _vpRunningShown;
    private StatusProgressBar? _vpProgress;
    private TextNode? _vpStatusLabel;
    private NativeConfirmWindow? _vpConfirmWindow;
    private CancellationTokenSource? _vpCts;

    // Written by the progress event and the download continuation (any thread), drained in UpdateVoicePack.
    private readonly object _vpLock = new();
    private string _vpProgressLabel = "";
    private volatile int _vpCurrent;
    private volatile int _vpTotal = 1;
    private string? _vpTerminalStatus;
    private volatile bool _vpRemapVoices;

    /// <summary>The "replace the voices?" popup while open; part of the dialogue-advance hit test.</summary>
    internal KamiToolKit.Core.Primitives.NativeAddon.NativeAddon? VoicePackConfirmWindow => _vpConfirmWindow;

    /// <summary>The panel at <paramref name="position"/>, its height the sum of its controls (it never scrolls).</summary>
    private void SetupVoicePackPanel(Vector2 position, float w)
    {
        _vpPanel = Panel(position, new Vector2(w, 0));
        var nodes = BuildVoicePackSection(_vpPanel, w - ScrollbarWidth);
        _vpPanel.Size = new Vector2(w, nodes.Sum(n => n.Height) + _vpPanel.ItemSpacing * (nodes.Count - 1));
        _vpPanel.RecalculateLayout();
    }

    private List<NodeBase> BuildVoicePackSection(ScrollingListNode list, float w)
    {
        var description = WrappedLabel(
            Loc.S("Download a curated set of freely-licensed reference voices (male, female and " +
                  "child) from the internet and install them into your TTS engine's voice folder. " +
                  "Every voice comes from a source whose license permits redistribution; the pack " +
                  "ships the license and attribution files alongside the samples."),
            w);
        _vpTargetText = "";
        _vpTargetLabel = WrappedLabel("", w);
        _vpTargetLabel.IsVisible = false;
        _vpRunningShown = null;
        _vpButton = Button(Loc.S("Download Voice Pack"), 220, OnVoicePackClick);
        _vpProgress = new StatusProgressBar { Size = new Vector2(w, StatusProgressBarHeight) };
        _vpProgress.ActionText = Loc.S("Idle");
        _vpProgress.SetProgress(0f, string.Empty);
        _vpStatusLabel = Label("", w);

        List<NodeBase> nodes = [description, _vpTargetLabel, _vpButton, _vpProgress, _vpStatusLabel];
        foreach (var node in nodes) list.AddNode(node);
        return nodes;
    }

    private void OnVoicePackClick()
    {
        // Stop stays usable during the batch dim: the running download is the batch.
        if (_voicePack.IsRunning)
        {
            _vpCts?.Cancel();
            return;
        }
        if (_batchMode.IsActive) return;

        var target = VoicePackTarget.For(_config);
        if (!VoicePackTarget.NeedsConfirm(target, VoicePackTarget.FolderHasFiles(target.EngineFolder)))
        {
            StartVoicePackDownload(target);
            return;
        }

        var replaces = string.Format(Loc.S("Replaces the voices in {0}."), target.EngineFolder);
        _vpConfirmWindow?.Dispose();
        _vpConfirmWindow = new NativeConfirmWindow(
            [Loc.S("Replace the voices?"), replaces,
             Loc.S("The voices in this folder are deleted first; the voice pack takes their place.")],
            Loc.S("Download Voice Pack"), Loc.S("Cancel"),
            () =>
            {
                // The world may have moved while the popup was open.
                if (!_voicePack.IsRunning && !_batchMode.IsActive) StartVoicePackDownload(VoicePackTarget.For(_config));
            },
            () => { })
        {
            InternalName = VoicePackConfirmId,
            Title = Loc.S("Replace the voices?"),
            Size = new Vector2(520, 300),
        };
        _vpConfirmWindow.Open();
    }

    private void StartVoicePackDownload(VoicePackTarget target)
    {
        _vpCts?.Dispose();
        _vpCts = new CancellationTokenSource();
        SetVoicePackProgress(Loc.S("Starting..."), 0, 0);
        lock (_vpLock) _vpTerminalStatus = "";

        _voicePack.DownloadAsync(_vpCts.Token, target.Root, target.Subfolder).ContinueWith(t =>
        {
            var status = t.IsFaulted ? Loc.S(PlayerStatusFailed)
                : t.IsCanceled ? Loc.S("Cancelled")
                : Loc.S("Done");
            if (t.IsFaulted)
                _log.Error(nameof(StartVoicePackDownload), t.Exception?.ToString() ?? "failed",
                    new Echokraut.DataClasses.EKEventId(0, Echotools.Logging.Enums.TextSource.None));
            lock (_vpLock) _vpTerminalStatus = status;
            if (t.Status == TaskStatus.RanToCompletion) _vpRemapVoices = true;
        }, TaskScheduler.Default);
    }

    private void OnVoicePackProgress(string label, int current, int total) => SetVoicePackProgress(label, current, total);

    private void SetVoicePackProgress(string label, int current, int total)
    {
        lock (_vpLock) _vpProgressLabel = label;
        _vpCurrent = current;
        _vpTotal = total > 0 ? total : 1;
    }

    /// <summary>Per-frame sync; every node write is gated on a change.</summary>
    private void UpdateVoicePack()
    {
        if (_vpButton == null) return;

        // Nothing remaps after a manual download: the engine lists its new samples only after a remap, whose
        // VoicesMapped then rebuilds the voice list.
        if (_vpRemapVoices)
        {
            _vpRemapVoices = false;
            _vsVoicesNeedRebuild = true;
            Task.Run(() => _backend.RefreshBackend());
        }

        var target = VoicePackTarget.For(_config);
        var targetText = target.EngineFolder is { } folder ? string.Format(Loc.S("Replaces the voices in {0}."), folder) : "";
        if (!string.Equals(targetText, _vpTargetText, StringComparison.Ordinal) && _vpTargetLabel != null)
        {
            var shownChanged = (targetText.Length > 0) != (_vpTargetText.Length > 0);
            _vpTargetText = targetText;
            _vpTargetLabel.String = targetText;
            if (shownChanged)
            {
                _vpTargetLabel.IsVisible = targetText.Length > 0;
                _vpPanel?.RecalculateLayout();
            }
        }

        var running = _voicePack.IsRunning;
        if (_vpRunningShown != running)
        {
            _vpRunningShown = running;
            _vpButton.String = running ? Loc.S("Stop") : Loc.S("Download Voice Pack");
        }
        Dim(_vpButton, running || !_batchMode.IsActive);

        if (_vpProgress == null) return;
        if (running)
        {
            string label;
            lock (_vpLock) label = _vpProgressLabel;
            var total = _vpTotal;
            var current = _vpCurrent;
            _vpProgress.ActionText = label;
            _vpProgress.SetProgress(total > 0 ? (float)current / total : 0f, total > 0 ? $"{current}/{total}" : string.Empty);
            return;
        }

        string? terminal;
        lock (_vpLock)
        {
            terminal = _vpTerminalStatus;
            _vpTerminalStatus = null;
        }
        if (terminal == null) return;
        _vpProgress.ActionText = Loc.S("Idle");
        if (_vpStatusLabel != null) _vpStatusLabel.String = terminal;
    }

    private void DisposeVoicePack()
    {
        _vpCts?.Cancel();
        _vpCts?.Dispose();
        _vpCts = null;
        _vpConfirmWindow?.Close();
        _vpConfirmWindow?.Dispose();
        _vpConfirmWindow = null;
    }
}
