using System;
using System.Numerics;
using Echokraut.DataClasses;

namespace Echokraut.Services;

/// <summary>
/// Cross-cutting dialogue state shared by the addon hooks, the speech pipeline and the in-dialog
/// toolbar. Was a static class (<c>DialogState</c>); injected now so it is testable and doesn't
/// leak between plugin reloads (SonarQube S2696).
/// </summary>
public interface IDialogStateService
{
    /// <summary>
    /// The line currently being spoken, or the one just resolved. Published early by
    /// <c>VoiceMessageProcessor</c> — before the mute / no-voice / volume checks — because the
    /// in-dialog toolbar needs a speaker to offer a voice dropdown for. See the dialog-lifecycle
    /// section in docs/claude/services/dialog-pipeline.md.
    /// </summary>
    VoiceMessage? CurrentVoiceMessage { get; set; }

    /// <summary>True while the game itself voices the current line (its own VO is playing).</summary>
    bool IsVoiced { get; set; }

    /// <summary>
    /// Whether a dialogue-advancing click (its position) or confirm input (null) belongs to the
    /// plugin's own UI: an owned window, the Talk toolbar or its voice dropdown. Registered by
    /// <c>DialogTalkController</c>, read by <c>AddonTalkHelper</c>, which then neither advances
    /// nor cancels the dialogue underneath.
    /// </summary>
    Func<Vector2?, bool>? ConsumesTalkClick { get; set; }

    /// <summary>Records that a character has been resolved via the alias lookup this dialog.</summary>
    void MarkSpeakerResolved(int characterId);

    /// <summary>
    /// Whether a character was already resolved this dialog session. Drives the tie-breaker when a
    /// fakename like <c>???</c> matches several physically-present characters.
    /// </summary>
    bool WasSpeakerResolved(int characterId);

    /// <summary>
    /// The dialog closed: forgets every resolved speaker and counts up <see cref="DialogNumber"/>.
    /// </summary>
    void EndDialog();

    /// <summary>
    /// Counts closed dialogs. A line processed off the framework thread compares the value it saw at
    /// its start, so a line of a dialog that has closed meanwhile neither becomes the current speaker
    /// nor marks a resolved speaker of the next one.
    /// </summary>
    long DialogNumber { get; }
}
