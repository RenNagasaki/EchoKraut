using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Windows.Native;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// The main window's Engine tab (code name Backend) as the E2E stages reach it (plan › B5, B8): open the tab, open the
/// EchokrauTTS local block's Advanced fold (collapsed on every window setup), read the TTS model dropdown open and closed
/// (it sits outside the fold), close the fold again. Shared by the stages <c>ui</c>, <c>engine</c> and <c>wrapper-mixed</c>.
/// </summary>
public sealed class E2eBackendTab
{
    public const string TabStep = NativeConfigWindow.EngineTabStep;
    public const string AdvancedOpenStep = NativeEchokrauTtsBuilder.LocalInstanceNodes.AdvancedOpenStep;
    public const string AdvancedCloseStep = NativeEchokrauTtsBuilder.LocalInstanceNodes.AdvancedCloseStep;
    public const string CollapsedMark = "[+]";
    public const string ExpandedMark = "[-]";

    private readonly E2eUiDriver _ui;
    private readonly Configuration _config;

    public E2eBackendTab(E2eUiDriver ui, Configuration config)
    {
        _ui = ui;
        _config = config;
    }

    public sealed record Opened(OwnedWindowState? State, string? Error, bool Expanded);

    public sealed record EngineDropdown(OwnedWindowState? Closed, OwnedWindowState? Open, string? Error);

    /// <summary>The EchokrauTTS local block (and with it the Advanced fold) is on the Engine tab.</summary>
    private bool EkLocalShown =>
        _config.BackendSelection == TTSBackends.EchokrauTTS && _config.EchokrauTts.InstanceType == AlltalkInstanceType.Local;

    /// <summary>
    /// Config window → Engine tab; with <paramref name="expand"/> the collapsed Advanced fold is opened
    /// (Expanded = the caller did it and closes it with <see cref="FoldBackAsync"/>).
    /// </summary>
    public async Task<Opened> OpenAsync(bool expand, CancellationToken ct)
    {
        if (await _ui.OpenAsync(OwnedWindowIds.Config, ct).ConfigureAwait(false) is { } openError) return new(null, openError, false);
        if (await _ui.StepAsync(OwnedWindowIds.Config, TabStep, ct).ConfigureAwait(false) is { } stepError) return new(null, stepError, false);
        var state = await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false);
        if (state is not { IsOpen: true }) return new(null, "config window not open", false);
        if (!expand || !EkLocalShown || Header(state, CollapsedMark) == null)
            return new(state, null, false);
        if (await _ui.StepAsync(OwnedWindowIds.Config, AdvancedOpenStep, ct).ConfigureAwait(false) is { } foldError)
            return new(null, foldError, false);
        state = await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false);
        return state is { IsOpen: true }
            ? new(state, null, true)
            : new(null, "config window closed after opening the Advanced fold", true);
    }

    /// <summary>
    /// Closes the Advanced fold when the caller opened it. A closed window needs nothing: every setup builds the fold
    /// collapsed, and the close step is set-style, so it is also right after a reopen.
    /// </summary>
    public async Task FoldBackAsync(bool expandedByCaller, CancellationToken ct)
    {
        if (!expandedByCaller) return;
        if (await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false) is not { IsOpen: true }) return;
        await _ui.StepAsync(OwnedWindowIds.Config, AdvancedCloseStep, ct).ConfigureAwait(false);
    }

    public sealed record StepsDropdown(OwnedWindowState? AtEnd, OwnedWindowState? Open, string? Error);

    /// <summary>
    /// The Advanced fold opened and the tab scrolled to its end (where the engine options sit), read as it stands (AtEnd)
    /// and with the OmniVoice diffusion steps dropdown opened; then closed, scrolled back and the fold closed as it was.
    /// Open is null without an error when the dropdown step does not exist (engine not omnivoice).
    /// </summary>
    public async Task<StepsDropdown> ReadOmniVoiceStepsAsync(CancellationToken ct)
    {
        var opened = await OpenAsync(expand: true, ct).ConfigureAwait(false);
        if (opened.Error != null) return new(null, null, opened.Error);
        var dropdown = $"dropdown:{NativeConfigWindow.OmniVoiceStepsDropDown}";
        try
        {
            if (await _ui.StepAsync(OwnedWindowIds.Config, NativeConfigWindow.EngineScrollEndStep, ct).ConfigureAwait(false) is { } scrollError)
                return new(null, null, scrollError);
            var atEnd = await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false);
            if (atEnd is not { IsOpen: true }) return new(null, null, "config window closed after scrolling");
            if (await _ui.StepAsync(OwnedWindowIds.Config, dropdown + ":open", ct).ConfigureAwait(false) is { } openError)
                return new(atEnd, null, openError);
            var open = await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false);
            await _ui.StepAsync(OwnedWindowIds.Config, dropdown + ":close", ct).ConfigureAwait(false);
            return open is { IsOpen: true }
                ? new(atEnd, open, null)
                : new(atEnd, null, "config window closed while the steps dropdown was open");
        }
        finally
        {
            await _ui.StepAsync(OwnedWindowIds.Config, NativeConfigWindow.EngineScrollStartStep, ct).ConfigureAwait(false);
            await FoldBackAsync(opened.Expanded, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The Advanced toggle "[+] Advanced" / "[-] Advanced" with the given mark, null when not shown.</summary>
    public static OwnedWindowText? Header(OwnedWindowState state, string mark)
        => state.Texts.FirstOrDefault(t => t.Text == AdvancedText(mark));

    public static string AdvancedText(string mark) => NativeEchokrauTtsBuilder.LocalInstanceNodes.AdvancedToggleText(mark == ExpandedMark);

    /// <summary>
    /// The TTS model dropdown as the user sees it (outside the Advanced fold, so the fold stays as it is): closed list =
    /// the selected label, then opened (every entry) and closed again.
    /// </summary>
    public async Task<EngineDropdown> ReadEngineDropdownAsync(CancellationToken ct)
    {
        var closed = await OpenAsync(expand: false, ct).ConfigureAwait(false);
        if (closed.Error != null) return new(null, null, closed.Error);
        if (await _ui.StepAsync(OwnedWindowIds.Config, "dropdown:engine:open", ct).ConfigureAwait(false) is { } openError)
            return new(closed.State, null, openError);
        var open = await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false);
        await _ui.StepAsync(OwnedWindowIds.Config, "dropdown:engine:close", ct).ConfigureAwait(false);
        return open is { IsOpen: true }
            ? new(closed.State, open, null)
            : new(closed.State, null, "config window closed while the dropdown was open");
    }
}
