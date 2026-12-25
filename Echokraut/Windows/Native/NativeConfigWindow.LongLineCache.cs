using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.Logging.Enums;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.Components;

using static Echokraut.Windows.Native.NativeNodeFactory;

namespace Echokraut.Windows.Native;

/// <summary>
/// Settings > Storage and sharing > "Discard cached long lines": removes the generations whose WAV has a legacy truncated
/// stem (two long lines of one NPC could share it) after a confirm window with the clip count. Count and discard run
/// off the frame thread; their results are drained in <see cref="UpdateLongLineCache"/>.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private const string LongLineConfirmId = "EKLongLineDiscardConfirm";

    private TextButtonNode? _llDiscardButton;
    private TextNode? _llResultLabel;
    private NativeConfirmWindow? _longLineConfirmWindow;

    // Written by the background count / discard, drained on the frame thread; -1 = nothing new.
    private volatile bool _llRunning;
    private volatile bool _llFailed;
    private int _llCounted = -1;
    private int _llDiscarded = -1;

    /// <summary>The discard question while open: part of the dialogue-advance hit test.</summary>
    internal KamiToolKit.Core.Primitives.NativeAddon? LongLineConfirmWindow => _longLineConfirmWindow;

    private void BuildLongLineCacheSection(string page, float w)
    {
        var innerW = w - ScrollbarWidth;
        var explanation = WrappedLabel(Loc.S(LongLineCacheText.Explanation), innerW);
        explanation.Size = new Vector2(innerW, 72);
        _llDiscardButton = Button(Loc.S(LongLineCacheText.Button), 220, OnLongLineDiscardClick);
        _llResultLabel = WrappedLabel("", innerW);
        _llResultLabel.Size = new Vector2(innerW, 24);

        AddSettingsNode(page, Separator(w));
        AddSettingsNode(page, explanation);
        AddSettingsNode(page, _llDiscardButton);
        AddSettingsNode(page, _llResultLabel);
    }

    // Dim does not block a click, so the handlers check the same condition.
    private bool LongLineDiscardBlocked() => _batchMode.IsActive || _llRunning;

    private void OnLongLineDiscardClick()
    {
        if (LongLineDiscardBlocked()) return;
        _llRunning = true;
        Task.Run(() =>
        {
            try
            {
                Interlocked.Exchange(ref _llCounted, _voiceClipManager.CountLegacyTruncatedClips());
            }
            catch (Exception ex)
            {
                _log.Error(nameof(OnLongLineDiscardClick), ex.ToString(), new EKEventId(0, TextSource.None));
                _llFailed = true;
            }
            finally
            {
                _llRunning = false;
            }
        });
    }

    private void OpenLongLineConfirm(int clips) =>
        OpenConfirm(ref _longLineConfirmWindow, LongLineConfirmId, new Vector2(520, 300),
            [Loc.S(LongLineCacheText.ConfirmTitle), LongLineCacheText.Body(clips)],
            Loc.S(LongLineCacheText.Confirm), Loc.S(LongLineCacheText.Cancel),
            StartLongLineDiscard, () => { });

    private void StartLongLineDiscard()
    {
        if (LongLineDiscardBlocked()) return;
        _llRunning = true;
        SetLongLineResult(Loc.S(LongLineCacheText.Running));
        Task.Run(() =>
        {
            try
            {
                Interlocked.Exchange(ref _llDiscarded, _voiceClipManager.DiscardLegacyTruncatedClips());
            }
            catch (Exception ex)
            {
                _log.Error(nameof(StartLongLineDiscard), ex.ToString(), new EKEventId(0, TextSource.None));
                _llFailed = true;
            }
            finally
            {
                _llRunning = false;
            }
        });
    }

    /// <summary>Per-frame sync; node writes only when something changed.</summary>
    private void UpdateLongLineCache()
    {
        Dim(_llDiscardButton, !LongLineDiscardBlocked());

        var counted = Interlocked.Exchange(ref _llCounted, -1);
        if (counted == 0) SetLongLineResult(Loc.S(LongLineCacheText.NoneFound));
        else if (counted > 0) OpenLongLineConfirm(counted);

        var discarded = Interlocked.Exchange(ref _llDiscarded, -1);
        if (discarded >= 0) SetLongLineResult(LongLineCacheText.Result(discarded));

        if (_llFailed)
        {
            _llFailed = false;
            SetLongLineResult(Loc.S(PlayerStatusFailed));
        }
    }

    private void SetLongLineResult(string text)
    {
        if (_llResultLabel == null) return;
        _llResultLabel.String = text;
        if (FitWrappedHeight(_llResultLabel))
            SettingsPanel(SettingsPageView.Storage)?.RecalculateLayout();
    }

    private void DisposeLongLineCache() => CloseConfirm(ref _longLineConfirmWindow);
}
