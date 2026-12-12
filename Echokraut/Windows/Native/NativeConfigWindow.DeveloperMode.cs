using System.Numerics;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.UI.Nodes;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;
using KamiToolKit.UI.Nodes.Layout;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// Settings › Developer › "Developer mode" and what the config window hides without it (rule:
/// <see cref="DeveloperModeView"/>). Hidden settings keep their value and keep working; only the controls go.
/// Visibility changes run once per mode transition, each with the re-flow call of the panel that holds the control;
/// the Settings pages' dev-only nodes go through <see cref="ApplySettingsNodeConditions"/>.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private CheckboxNode? _devModeCheck;
    private bool? _devControlsSnapshot;

    private void AddDeveloperModeCheckbox(string page, float w)
    {
        _devModeCheck = Check(Loc.S(DeveloperModeView.CheckboxLabel), w, _config.DeveloperMode, OnDeveloperModeToggled);
        AddSettingsNode(page, _devModeCheck);
        AddSettingsNode(page, Label(Loc.S(DeveloperModeView.CheckboxHint), w));
    }

    private void OnDeveloperModeToggled(bool on)
    {
        // Turning the mode off would close the window that owns a running job. UpdateDeveloperMode puts the tick back.
        if (_devOperationRunning()) return;
        _config.DeveloperMode = on;
        _config.Save();
    }

    /// <summary>Per frame: checkbox state and dimming; the control visibility only on a transition.</summary>
    private void UpdateDeveloperMode(bool dev)
    {
        if (_devModeCheck != null)
        {
            if (_devModeCheck.IsChecked != dev) _devModeCheck.IsChecked = dev;
            Dim(_devModeCheck, !_devOperationRunning());
        }

        if (_devControlsSnapshot == dev) return;
        _devControlsSnapshot = dev;
        ApplyDevControls(dev);
    }

    private void ApplyDevControls(bool dev)
    {
        if (_gameDataToolsButton != null && !dev) _gameDataToolsButton.HideTooltip();
        SetVisible(_gameDataToolsButton, dev);

        LayoutVoicesToggleRow(dev);

        SetVisible(_gvAsrCheck, dev);
        SetVisible(_gvDetectCheck, dev);
        _gvPanel?.RecalculateLayout();

        ApplySettingsNodeConditions();
    }

    /// <summary>
    /// The Voices tab's toggle row: "Game voice reference" and "Voice pack" share the width; with developer mode the
    /// "Game voice characters..." button takes its own width at the right end.
    /// </summary>
    private void LayoutVoicesToggleRow(bool dev)
    {
        if (_gvToggle == null || _vpToggle == null || _gvCharactersButton == null) return;
        const float gap = 4f;
        var charactersW = dev ? _gvCharactersButton.Width + gap : 0f;
        var toggleW = (_contentWidth - charactersW - gap) / 2;

        _gvToggle.Size = new Vector2(toggleW, _gvToggle.Height);
        _gvToggle.Position = _topContentPos;
        _vpToggle.Size = new Vector2(toggleW, _vpToggle.Height);
        _vpToggle.Position = _topContentPos + new Vector2(toggleW + gap, 0);
        _gvCharactersButton.Position = _topContentPos + new Vector2(_contentWidth - _gvCharactersButton.Width, 0);
    }
}
