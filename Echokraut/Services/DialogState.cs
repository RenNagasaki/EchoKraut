using System;
using System.Collections.Concurrent;
using System.Numerics;
using Echokraut.DataClasses;

namespace Echokraut.Services;

public static class DialogState
{
    public static VoiceMessage? CurrentVoiceMessage;
    public static bool IsVoiced;
    public static Func<Vector2, bool>? IsInsideOwnedWindow;

    /// <summary>
    /// Character IDs that have already been resolved via the DB speaker-alias lookup
    /// during the current dialog session. Used by <c>VoiceMessageProcessor</c>'s alias
    /// resolver to prefer NPCs that haven't spoken yet when a fakename like <c>???</c>
    /// matches multiple physically-present characters in the same cutscene. Cleared by
    /// <c>AddonTalkHelper.HandleAddonClosed</c> when the AddonTalk window closes.
    ///
    /// <para>Concurrent, and reachable only through the three methods below: it is written
    /// from <c>ProcessSpeechAsync</c> (async, thread-pool) and cleared from the addon
    /// lifecycle callbacks (framework thread). A plain <see cref="HashSet{T}"/> — which
    /// this used to be, exposed as a public field — can corrupt or throw when those two
    /// overlap.</para>
    /// </summary>
    private static readonly ConcurrentDictionary<int, byte> _speakersResolvedThisDialog = new();

    /// <summary>Records that <paramref name="characterId"/> has spoken in this dialog session.</summary>
    public static void MarkSpeakerResolved(int characterId)
        => _speakersResolvedThisDialog.TryAdd(characterId, 0);

    /// <summary>True if <paramref name="characterId"/> was already resolved this dialog session.</summary>
    public static bool WasSpeakerResolved(int characterId)
        => _speakersResolvedThisDialog.ContainsKey(characterId);

    /// <summary>Forgets every speaker — call when the dialog closes.</summary>
    public static void ClearResolvedSpeakers()
        => _speakersResolvedThisDialog.Clear();
}
