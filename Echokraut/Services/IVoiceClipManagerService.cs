using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;

namespace Echokraut.Services;

public interface IVoiceClipManagerService
{
    bool IsGenerating { get; }
    /// <summary>True while a generation waits for live dialogue to finish (live lines come first).</summary>
    bool IsWaitingForLive { get; }
    VoiceMessage BuildVoiceMessage(VoiceClipEntity voiceClip);
    Task<VoiceClipGenerationResult> GenerateForVoiceClip(VoiceClipEntity voiceClip, CancellationToken ct = default);
    bool DeleteAudioForVoiceClip(VoiceClipEntity voiceClip);
    bool HasLocalAudio(VoiceClipEntity voiceClip);
    void PlayVoiceClip(VoiceClipEntity voiceClip);
    void StopPlayback();
    string GetAudioPath(VoiceClipEntity voiceClip);
    /// <summary>Generates every clip without local audio; the summary says per reason what did not work.
    /// A stop via <paramref name="ct"/> ends the run with <see cref="BulkGenerationSummary.Stopped"/>, it does not throw.</summary>
    Task<BulkGenerationSummary> GenerateAllUnsaved(IEnumerable<VoiceClipEntity> voiceClips,
        Action<int, int>? onProgress = null, CancellationToken ct = default);
    void DeleteAllSaved(IEnumerable<VoiceClipEntity> voiceClips,
        Action<int, int>? onProgress = null);
    /// <summary>True when the clip's current audio was generated from a game-voice reference (VCM marker, plan §3/§6).</summary>
    bool IsGameVoiceClip(VoiceClipEntity voiceClip);

    /// <summary>
    /// Deletes every clip generated from a game-voice reference — files and generation rows
    /// (feature switched off, plan game-voice-reference §6). Returns the number of rows removed.
    /// </summary>
    int DeleteGameVoiceClips();

    /// <summary>Number of distinct clips with a generation whose WAV has a legacy truncated stem.</summary>
    int CountLegacyTruncatedClips();

    /// <summary>
    /// Discards every generation whose WAV has a legacy truncated stem: deletes the file unless a remaining
    /// generation row still names it, deletes the rows and clears the clip rows that pointed at a deleted
    /// file. Returns the number of distinct clips.
    /// </summary>
    int DiscardLegacyTruncatedClips();

    /// <summary>
    /// One row per mapped character of the query's kind and language, sorted by name. Without a quest filter
    /// characters without clips are included (0 / 0); with one only characters that have clips of that type,
    /// and both counts cover only that type. Saved = clips with local audio. Runs off the calling thread;
    /// a cancelled token ends it with <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<IReadOnlyList<CharacterRow>> LoadCharacterRows(CharacterRowQuery query, CancellationToken ct = default);

    /// <summary>
    /// The character's clips grouped by quest type: Main Scenario first, then ascending, Non-Quest Dialog last;
    /// a player has one group (<see cref="QuestType.None"/>) with all clips. Clips ordered by text source,
    /// timestamp, text. Runs off the calling thread.
    /// </summary>
    Task<IReadOnlyList<ClipGroup>> LoadClipGroups(CharacterRow row, CancellationToken ct = default);

    /// <summary>Clips without local audio of the given characters (row order, then group and clip order),
    /// restricted to <paramref name="questType"/> when set. Runs off the calling thread.</summary>
    Task<IReadOnlyList<VoiceClipEntity>> MissingClips(IEnumerable<CharacterRow> rows, int? questType,
        CancellationToken ct = default);

    /// <summary>Clips with local audio of one character over all its groups, in group and clip order.
    /// Runs off the calling thread.</summary>
    Task<IReadOnlyList<VoiceClipEntity>> SavedClips(CharacterRow row, CancellationToken ct = default);

    event Action? VoiceClipUpdated;
}
