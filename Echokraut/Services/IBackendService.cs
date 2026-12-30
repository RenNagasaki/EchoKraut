using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echokraut.Enums;
using Echotools.Logging.Enums;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Services;

public interface IBackendService
{
    /// <summary>Fired after voices are mapped/refreshed so the UI can refresh its voice list.</summary>
    event Action? VoicesMapped;

    /// <summary>Fired when a new NPC/player/bubble mapping is added so the UI can refresh its lists.</summary>
    event Action? CharacterMapped;

    /// <summary>
    /// Config-only check — returns true as long as a backend is configured (URL set, instance type chosen).
    /// Does NOT verify the backend is actually responding. Use <see cref="IsBackendReachableAsync"/> for that.
    /// </summary>
    bool IsBackendAvailable();

    /// <summary>
    /// True health check — pings the backend (HTTP GET on AllTalk's ready endpoint, or queries the local
    /// instance status). Result is cached for 30 seconds so callers may invoke freely. For UI polling
    /// without forcing a network round-trip, use <see cref="CachedReachability"/>.
    /// </summary>
    Task<bool> IsBackendReachableAsync();

    /// <summary>
    /// Last cached reachability result, or null if no check has been performed within the cache TTL.
    /// Sync, no network calls. Intended for per-frame UI polling.
    /// </summary>
    bool? CachedReachability { get; }

    /// <summary>Force the next reachability check to bypass the cache (e.g. after a config change).</summary>
    void InvalidateReachabilityCache();
    void ProcessVoiceMessage(VoiceMessage voiceMessage);
    Task<bool> GenerateVoice(VoiceMessage message);

    /// <summary>
    /// Generation for the Voice Clip Manager (bulk and single clips). Live dialogue comes first: it
    /// waits until the live queue has been idle for a moment, and on EchokrauTTS a live line that
    /// arrives meanwhile cancels the request (<see cref="VoiceClipGenerationResult.Preempted"/>, no
    /// audio — the wrapper ends a cancelled stream cleanly, so a truncated clip would look complete).
    /// On <see cref="VoiceClipGenerationResult.Generated"/> <c>message.Stream</c> holds the whole
    /// clip in memory. Never goes through the voice message queue: its cancellation and epochs
    /// belong to live lines.
    /// </summary>
    Task<VoiceClipGenerationResult> GenerateBatchVoiceAsync(VoiceMessage message, CancellationToken ct = default);

    /// <summary>True while a <see cref="GenerateBatchVoiceAsync"/> call is waiting for live dialogue to finish.</summary>
    bool BatchWaitingForLive { get; }
    Task<string> CheckReady(EKEventId eventId);
    void CancelAll();
    void GetVoiceOrRandom(EKEventId eventId, NpcMapData npcData);
    /// <summary>
    /// Pure voice resolution: picks a voice for the given NPC from the supplied voice list
    /// without writing to the database, refreshing caches, or emitting log entries.
    /// Used by bulk operations (harvest) where the caller persists the result itself.
    /// The stored key is resolved against <paramref name="voices"/>.
    /// </summary>
    EchokrautVoice? PickVoice(NpcMapData npcData, IList<EchokrautVoice> voices);

    /// <summary>
    /// The voice behind the entry's stored key, looked up in the current voice store (not the
    /// entry's own <see cref="NpcMapData.Voices"/> list). Null for an empty or unknown key.
    /// </summary>
    EchokrautVoice? ResolveVoice(NpcMapData npcData);

    /// <summary>
    /// True iff the voice's race/gender/body-type constraints accept the NPC.
    /// Doesn't consider name-substring or default-fallback paths.
    /// </summary>
    bool IsVoiceFittingForNpc(EchokrautVoice? voice, NpcMapData npc);

    /// <summary>
    /// Ensures the NPC has a voice assigned that actually fits its race/gender/body-type. If the
    /// current assignment is missing (also: its key is not in the voice store), disabled or no
    /// longer fits, re-picks via <see cref="PickVoice"/>
    /// and persists the new assignment to the character. Returns true if a change was made.
    /// </summary>
    bool EnsureFittingVoice(NpcMapData npcData, EKEventId eventId);

    /// <summary>
    /// Loads the voice list of the active connection and applies it. Blocks until the first try ended or a newer
    /// load took over, so call it off the framework thread. A failed load keeps the stored voices and is
    /// repeated in the background; a list whose connection is no longer the chosen one is dropped.
    /// </summary>
    void RefreshBackend();

    /// <summary>Same as <see cref="RefreshBackend"/>; the engine is read from the configuration.</summary>
    void SetBackendType(TTSBackends backendType);

    /// <summary>
    /// Local / Remote / None for the active engine — the one switch the Backend tab and the E2E run
    /// share (plan ingame-e2e › Stages row 7 [BLK-3]). Fixed order: leaving Local first stops the
    /// local instance this plugin started (blocking, so on the thread pool), only then the mode (and
    /// <paramref name="baseUrl"/>, when given) is written and saved. Ends a voice list load of the former
    /// connection and starts one for the new connection on the thread pool without waiting for it
    /// (none for None); <see cref="VoicesMapped"/> tells when its voices are there.
    /// </summary>
    Task SwitchInstanceTypeAsync(AlltalkInstanceType type, string? baseUrl, EKEventId eventId);

    /// <summary>Called by NpcDataHelper when a new character mapping is created.</summary>
    void NotifyCharacterMapped();
}
