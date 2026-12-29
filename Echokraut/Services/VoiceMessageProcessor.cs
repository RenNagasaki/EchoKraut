using Echotools.Logging.Services;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echotools.Logging.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Services;

/// <summary>
/// Orchestrates the complete voice message processing pipeline
/// Replaces the massive Plugin.Say() method with clean, testable architecture
/// </summary>
public class VoiceMessageProcessor : IVoiceMessageProcessor, IDisposable
{
    private readonly ILogService _log;
    private readonly ITextProcessingService _textProcessing;
    private readonly ICharacterDataService _characterData;
    private readonly ILuminaService _lumina;
    private readonly IVolumeService _volume;
    private readonly IBackendService _backend;
    private readonly IClientState _clientState;
    private readonly Configuration _config;
    private readonly ILanguageDetectionService _languageDetection;
    private readonly IJsonDataService _jsonData;
    private readonly INpcDataService _npcData;
    private readonly IGameObjectService _gameObjects;
    private readonly IDatabaseService _db;
    private readonly ILodestoneService _lodestone;
    private readonly IAudioFileService _audioFiles;
    private readonly Queue.IVoiceMessageQueue _queue;
    private readonly IDialogStateService _dialogState;
    private readonly ILineSubmissionService _lineSubmission;
    private readonly IDialogContinuationService _continuation;
    private readonly TaskScheduler _scheduler;
    private readonly object _laneLock = new();
    private readonly Dictionary<TextSource, Task> _laneTails = new();
    private volatile bool _disposed;

    /// <inheritdoc/>
    public event Action<EKEventId>? AlreadySpoken;

    public VoiceMessageProcessor(
        ILogService log,
        ITextProcessingService textProcessing,
        ICharacterDataService characterData,
        ILuminaService lumina,
        IVolumeService volume,
        IBackendService backend,
        IClientState clientState,
        Configuration config,
        ILanguageDetectionService languageDetection,
        IJsonDataService jsonData,
        INpcDataService npcData,
        IGameObjectService gameObjects,
        IDatabaseService db,
        ILodestoneService lodestone,
        IAudioFileService audioFiles,
        Queue.IVoiceMessageQueue queue,
        IDialogStateService dialogState,
        ILineSubmissionService lineSubmission,
        IDialogContinuationService continuation,
        TaskScheduler? scheduler = null)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _textProcessing = textProcessing ?? throw new ArgumentNullException(nameof(textProcessing));
        _characterData = characterData ?? throw new ArgumentNullException(nameof(characterData));
        _lumina = lumina ?? throw new ArgumentNullException(nameof(lumina));
        _volume = volume ?? throw new ArgumentNullException(nameof(volume));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _clientState = clientState ?? throw new ArgumentNullException(nameof(clientState));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _languageDetection = languageDetection ?? throw new ArgumentNullException(nameof(languageDetection));
        _jsonData = jsonData ?? throw new ArgumentNullException(nameof(jsonData));
        _npcData = npcData ?? throw new ArgumentNullException(nameof(npcData));
        _gameObjects = gameObjects ?? throw new ArgumentNullException(nameof(gameObjects));
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _lodestone = lodestone ?? throw new ArgumentNullException(nameof(lodestone));
        _audioFiles = audioFiles ?? throw new ArgumentNullException(nameof(audioFiles));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _dialogState = dialogState ?? throw new ArgumentNullException(nameof(dialogState));
        _lineSubmission = lineSubmission ?? throw new ArgumentNullException(nameof(lineSubmission));
        _continuation = continuation ?? throw new ArgumentNullException(nameof(continuation));
        _scheduler = scheduler ?? TaskScheduler.Default;
        if (_config.JoinSplitSentences) _ = _continuation.Prepare(_clientState.ClientLanguage);
    }

    /// <summary>
    /// Background enrichment for chat-only players (not currently visible).
    /// Looks up Race/Gender via Lodestone and persists if found. Best-effort, never throws to caller.
    /// </summary>
    private async Task TryEnrichPlayerFromLodestoneAsync(NpcMapData npcData, EKEventId eventId)
    {
        try
        {
            var result = await _lodestone.LookupAsync(npcData.Name, npcData.World);
            if (result == null) return;

            var oldName = npcData.Name;
            var oldGender = npcData.Gender;
            var oldRace = npcData.Race;

            npcData.Race = result.Race;
            npcData.RaceStr = result.RaceStr;
            npcData.Gender = result.Gender;

            _npcData.SaveCharacterWithOldIdentity(npcData, oldName, oldGender, oldRace);
            _log.Info(nameof(TryEnrichPlayerFromLodestoneAsync),
                $"Enriched player {npcData.Name}@{npcData.World}: Race={result.Race}, Gender={result.Gender}",
                eventId);
        }
        catch (Exception ex)
        {
            _log.Warning(nameof(TryEnrichPlayerFromLodestoneAsync),
                $"Enrichment failed for {npcData.Name}@{npcData.World}: {ex.Message}", eventId);
        }
    }

    public Task<bool> ProcessSpeechAsync(EKEventId eventId, IGameObject? speaker, SeString speakerName, string textValue,
        string worldEnglish = "")
    {
        SpeakerSnapshot snapshot;
        try
        {
            // Chat without 3D voices the line as the local player: swap before the capture, the
            // pipeline awaits the language detection and continues off the framework thread.
            if (eventId.TextSource == TextSource.Chat && !_config.VoiceChatIn3D)
                speaker = _gameObjects.LocalPlayer;
            snapshot = CaptureSpeaker(speaker, eventId);
        }
        catch (Exception ex)
        {
            _log.Error(nameof(ProcessSpeechAsync), $"Error while reading the speaker: {ex}", eventId);
            return Task.FromResult(false);
        }

        return ProcessSpeechAsync(eventId, snapshot, speaker, speakerName, textValue, worldEnglish);
    }

    public async Task<bool> ProcessSpeechAsync(EKEventId eventId, SpeakerSnapshot snapshot, IGameObject? speaker,
        SeString speakerName, string textValue, string worldEnglish = "")
        => (await ProcessCoreAsync(eventId, snapshot, speaker, speakerName, textValue, worldEnglish, selfTest: false).ConfigureAwait(false)).Queued != null;

    public Task<SelfTestSpeech> ProcessSelfTestSpeechAsync(EKEventId eventId, string speakerName, string text)
    {
        SpeakerSnapshot snapshot;
        try
        {
            snapshot = CaptureSpeaker(null, eventId);
        }
        catch (Exception ex)
        {
            _log.Error(nameof(ProcessSelfTestSpeechAsync), $"Error while reading the local player: {ex}", eventId);
            return Task.FromResult(new SelfTestSpeech(null, null, $"{ex.GetType().Name}: {ex.Message}"));
        }

        return ProcessCoreAsync(eventId, snapshot, null, speakerName, text, "", selfTest: true);
    }

    public SpeakerSnapshot CaptureSpeaker(IGameObject? speaker, EKEventId eventId)
    {
        var race = _characterData.GetSpeakerRace(eventId, speaker, out var raceStr, out var modelId);
        var gender = _characterData.GetCharacterGender(eventId, speaker, race, out var modelBody);
        var objectKind = speaker?.ObjectKind ?? ObjectKind.None;
        var localPlayer = _gameObjects.LocalPlayer;
        var (zoneName, map) = ReadZone();

        return new SpeakerSnapshot
        {
            ObjectKind = objectKind,
            BaseId = speaker?.BaseId ?? 0,
            Name = speaker?.Name.TextValue ?? "",
            Position = speaker?.Position,
            Race = race,
            RaceStr = raceStr,
            ModelId = modelId,
            Gender = gender,
            ModelBody = modelBody,
            LocalPlayer = localPlayer,
            LocalPlayerName = localPlayer?.Name.TextValue ?? "",
            LocalPlayerIsMale = _gameObjects.LocalPlayerIsMale,
            // Walks the object table on the framework thread for every line that can reach the
            // alias lookup; chat and player lines never do (GetOrCreateNpcDataAsync).
            SpawnedNpcBaseIds = eventId.TextSource != TextSource.Chat && objectKind != ObjectKind.Pc
                ? _gameObjects.GetSpawnedNpcBaseIds()
                : new HashSet<uint>(),
            GameVoiceVolume = _volume.GetVoiceVolume(eventId),
            ZoneName = zoneName,
            Map = map,
        };
    }

    private (string? ZoneName, MapParameters? Map) ReadZone()
    {
        try
        {
            var territory = _lumina.GetTerritory();
            return territory == null
                ? (null, null)
                : (territory.Value.PlaceName.Value.Name.ToString(), TalkTextHelper.MapParametersOf(territory));
        }
        catch
        {
            return (null, null); // Place name or map data missing for some territories.
        }
    }

    public void Dispose() => _disposed = true;

    // Synchronous and so ordered before the pipeline moved off the framework thread: lines of one of
    // these sources still run one after another (alias tie-break, voice re-pick, queue order).
    private static bool IsOrderedSource(TextSource source)
        => source is TextSource.AddonTalk or TextSource.AddonBattleTalk
            or TextSource.AddonSelectString or TextSource.AddonCutsceneSelectString;

    private sealed record LaneSlot(Task Previous, TaskCompletionSource Done);

    private LaneSlot? TakeLaneSlot(TextSource source)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_laneLock)
        {
            var previous = _laneTails.TryGetValue(source, out var tail) ? tail : Task.CompletedTask;
            _laneTails[source] = done.Task;
            return new LaneSlot(previous, done);
        }
    }

    /// <summary>
    /// The pipeline behind <see cref="ProcessSpeechAsync"/>. <paramref name="selfTest"/> marks the
    /// message (<see cref="VoiceMessage.IsSelfTest"/>: never saved to disk / Drive) and is otherwise
    /// the very same path, so the self-test proves what a real line goes through.
    /// Runs on the caller's thread (the framework thread for addon lines) only up to the sentence
    /// continuation; the rest (DB, voice pick, queue) runs on <see cref="_scheduler"/>.
    /// </summary>
    private Task<SelfTestSpeech> ProcessCoreAsync(EKEventId eventId, SpeakerSnapshot snapshot, IGameObject? speaker,
        SeString speakerName, string textValue, string worldEnglish, bool selfTest)
    {
        try
        {
            // Stamped as early as possible: the player may skip past this line while we're still
            // working on it. Whoever cancels the source bumps the epoch, so this message is then
            // recognised as belonging to a line already left behind.
            var cancelEpoch = _queue.GetEpoch(eventId.TextSource);

            // Boxes must reach the continuation in display order, it remembers what it appended to
            // this box to strip it from the next one. OriginalText stays the box text (DB key, WAV
            // name); only the spoken text changes.
            var continuation = _continuation.Apply(textValue, eventId.TextSource, _clientState.ClientLanguage);
            if (continuation.Changed)
                _log.Info(nameof(ProcessSpeechAsync),
                    $"Sentence continuation: {(continuation.StrippedHead ? "start already spoken by the previous box" : "")}{(continuation.StrippedHead && continuation.AppendedHead != null ? ", " : "")}{(continuation.AppendedHead != null ? $"appended \"{continuation.AppendedHead}\"" : "")}", eventId);

            // Step 1: Check backend availability
            var onlyRequest = false;
            if (!_backend.IsBackendAvailable())
            {
                if (_config.GoogleDriveRequestVoiceLine)
                    onlyRequest = true;
                else
                {
                    _log.Info(nameof(ProcessSpeechAsync), "No backend available yet, skipping!", eventId);
                    _log.End(nameof(ProcessSpeechAsync), eventId);
                    return Task.FromResult(new SelfTestSpeech(null, null));
                }
            }

            _log.Debug(nameof(ProcessSpeechAsync), $"Preparing for Inference: {speakerName} - {textValue} - {eventId.TextSource}", eventId);

            if (continuation.StrippedHead && string.IsNullOrWhiteSpace(continuation.Text))
            {
                _log.Info(nameof(ProcessSpeechAsync), "Box is only the end of the previous box's sentence, already spoken.", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                // No audio, so no playback end advances the box: its owner has to.
                if (!selfTest) AlreadySpoken?.Invoke(eventId);
                return Task.FromResult(new SelfTestSpeech(null, null));
            }

            var line = new PendingLine(eventId, snapshot, speaker, speakerName, textValue, worldEnglish, selfTest,
                cancelEpoch, _dialogState.DialogNumber, continuation, onlyRequest);
            var slot = !selfTest && IsOrderedSource(eventId.TextSource) ? TakeLaneSlot(eventId.TextSource) : null;
            try
            {
                return Task.Factory.StartNew(() => ProcessOffThreadAsync(line, slot), CancellationToken.None,
                    TaskCreationOptions.DenyChildAttach, _scheduler).Unwrap();
            }
            catch
            {
                slot?.Done.TrySetResult();
                throw;
            }
        }
        catch (Exception ex)
        {
            _log.Error(nameof(ProcessSpeechAsync), $"Error while starting voice inference: {ex}", eventId);
            return Task.FromResult(new SelfTestSpeech(null, null, $"{ex.GetType().Name}: {ex.Message}"));
        }
    }

    private sealed record PendingLine(EKEventId EventId, SpeakerSnapshot Snapshot, IGameObject? Speaker,
        SeString SpeakerName, string TextValue, string WorldEnglish, bool SelfTest, long CancelEpoch,
        long DialogNumber, ContinuationResult Continuation, bool OnlyRequest);

    private bool IsLeftBehind(PendingLine line) => _queue.GetEpoch(line.EventId.TextSource) != line.CancelEpoch;

    private async Task<SelfTestSpeech> ProcessOffThreadAsync(PendingLine line, LaneSlot? slot)
    {
        var eventId = line.EventId;
        var snapshot = line.Snapshot;
        var selfTest = line.SelfTest;
        var continuation = line.Continuation;
        var onlyRequest = line.OnlyRequest;

        // What the self-test needs to see and to clean up; ProcessSpeechAsync discards it.
        NpcMapData? resolvedSpeaker = null;
        SelfTestSpeech Stopped(string? error = null) => new(null, resolvedSpeaker, error);

        try
        {
            if (slot != null) await slot.Previous.ConfigureAwait(false);
            if (_disposed) return Stopped();

            var source = eventId.TextSource;
            var language = _clientState.ClientLanguage;

            // Step 2: Clean and normalize text. Chat lines can revise the language (detected from
            // the text), so it comes back out of this call.
            var originalText = line.TextValue;
            var cleaned = await CleanTextAsync(continuation.Text, source, eventId, language).ConfigureAwait(false);
            language = cleaned.Language;
            var cleanText = cleaned.Text;

            if (string.IsNullOrWhiteSpace(cleanText))
            {
                _log.Info(nameof(ProcessSpeechAsync), $"Text not speakable after cleaning", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            // Step 3: Get or create NPC data. Never null: INpcDataService.GetAddCharacterMapData
            // returns the freshly-added `data` when it finds no existing mapping.
            var (npcData, aliasCharacterId) = await GetOrCreateNpcDataAsync(snapshot, line.SpeakerName, source, eventId, line.WorldEnglish).ConfigureAwait(false);
            resolvedSpeaker = npcData;
            if (_disposed) return Stopped();

            // A line the player already skipped, or whose dialog closed meanwhile (also when closing does
            // not cancel it), must not become the toolbar's speaker or count for the alias tie-break of
            // the dialogue that is shown now.
            var leftBehind = IsLeftBehind(line) || _dialogState.DialogNumber != line.DialogNumber;
            if (aliasCharacterId is { } aliasId && !leftBehind)
                _dialogState.MarkSpeakerResolved(aliasId);

            // Step 3.5: Build the message shell and publish it as the current dialogue speaker.
            // This deliberately happens BEFORE the skip checks below (muted NPC, no voice
            // assigned, volume 0): the in-dialog toolbar reads _dialogState.CurrentVoiceMessage
            // to know who is talking. Publishing only for lines that actually play was a
            // catch-22 — an NPC with no usable voice offered no speaker, so the toolbar's voice
            // dropdown stayed empty and the user could never assign the voice that would have
            // made the line play (same for un-muting a muted NPC). Volume is filled in at
            // step 6 once the voice is known.
            var speaker = line.Speaker;
            var is3d = ShouldUse3DAudio(source);
            var isDialogue = source is TextSource.AddonTalk or TextSource.AddonBattleTalk
                             or TextSource.AddonCutsceneSelectString or TextSource.AddonSelectString
                             or TextSource.VoiceTest;
            var voiceMessage = new VoiceMessage
            {
                SpeakerObj = speaker,
                NpcBaseId = snapshot.BaseId,
                SpeakerFollowObj = is3d && speaker != null ? speaker : snapshot.LocalPlayer,
                Source = source,
                Speaker = npcData,
                Text = cleanText,
                OriginalText = originalText,
                Language = language,
                EventId = eventId,
                OnlyRequest = onlyRequest,
                IsLastInDialogue = isDialogue,  // each processed line is self-contained → always the last
                Is3D = is3d,
                CancelEpoch = line.CancelEpoch,
                SentenceJoined = continuation.Changed,
                IsSelfTest = selfTest
            };

            if (isDialogue && !leftBehind)
                _dialogState.CurrentVoiceMessage = voiceMessage;

            // Step 3.5b: offer the line to the community database. Deliberately HERE and not at
            // LogVoiceClip: that sits behind four early returns, two of which fire in None mode —
            // exactly the installations whose reports are most valuable, because they never generate
            // audio and so never learn which lines exist. The call is a cheap enqueue that applies
            // the opt-out, the source whitelist and the local suppression set itself; everything
            // else happens on a timer thread.
            // Never for the self-test: its sentence is not a game line.
            // A box the sentence continuation found to be a page of a longer sheet row also reports
            // that whole row, flagged "paged": the harvest knows the row only as a guess, and the
            // window texts alone never vote for the row's own key.
            if (!selfTest)
            {
                _lineSubmission.Report(npcData, snapshot.BaseId, originalText, source, language);
                if (continuation.PagedRow is { } pagedRow)
                    _lineSubmission.Report(npcData, snapshot.BaseId, pagedRow, source, language, paged: true);
            }

            // Step 4: Check if NPC/voice is muted
            if (IsNpcMuted(npcData, source, eventId))
            {
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            // Step 5: Assign voice if needed
            if (string.IsNullOrEmpty(npcData.voice) && !onlyRequest && _config.HasLiveGeneration)
            {
                _log.Info(nameof(ProcessSpeechAsync), "Getting voice since not set.", eventId);
                _backend.GetVoiceOrRandom(eventId, npcData);
            }

            if (string.IsNullOrEmpty(npcData.voice) && !onlyRequest && _config.HasLiveGeneration)
            {
                _log.Info(nameof(ProcessSpeechAsync), "Skipping voice inference. No Voice set.", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            // The voice store, not npcData.Voice: that resolves against the entry's own, often empty, list.
            var voice = _backend.ResolveVoice(npcData);
            if (voice is { IsEnabled: false } && !onlyRequest && _config.HasLiveGeneration)
            {
                _log.Info(nameof(ProcessSpeechAsync), $"Voice is disabled: {npcData}", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            if (voice != null && voice.Volume == 0f && !onlyRequest && _config.HasLiveGeneration)
            {
                _log.Info(nameof(ProcessSpeechAsync), $"Voice is muted: {npcData}", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            // Step 6: Calculate final volume
            var npcVolume = GetNpcVolume(npcData, source);
            var finalVolume = snapshot.GameVoiceVolume * (voice?.Volume ?? 1) * npcVolume;
            _log.Debug(nameof(ProcessSpeechAsync), $"Voice volume: {finalVolume}", eventId);

            if (finalVolume <= 0)
            {
                _log.Info(nameof(ProcessSpeechAsync), "Skipping voice inference. Volume is 0.", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            // Step 7: Finish the message shell built at step 3.5
            voiceMessage.Volume = finalVolume;

            _log.Debug(nameof(ProcessSpeechAsync), voiceMessage.GetDebugInfo(), eventId);

            // Log voice clip to database (regardless of mute/volume state)
            LogVoiceClip(voiceMessage, snapshot);

            // Step 8: Check if dialogue is muted
            if (snapshot.BaseId != 0 && _db.GetMutedBaseIds().Contains(snapshot.BaseId))
            {
                _log.Info(nameof(ProcessSpeechAsync), $"Skipping muted dialogue: {cleanText}", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            // Step 8.5: Cache hit — if we've previously generated this exact clip for this
            // player and the file is still on disk, skip the backend call and play it back.
            // Without this every dialog re-generation costs a full backend round-trip even
            // though SaveToLocal had cached the audio. Voice changes invalidate via the live
            // path's StopPlaying + RecreateInference flow, so cached files always reflect the
            // currently-assigned voice for that (clip, player) pair.
            // Also adopts orphan WAVs (file on disk, no DB row yet) — covers backups copied
            // from another install. See TryLoadCachedAudio.
            if (IsLeftBehind(line) || _disposed)
            {
                _log.Info(nameof(ProcessSpeechAsync), "Line was skipped or closed before it was queued.", eventId);
                _log.End(nameof(ProcessSpeechAsync), eventId);
                return Stopped();
            }

            TryLoadCachedAudio(voiceMessage, eventId);

            // Step 9: Process the voice message
            _backend.ProcessVoiceMessage(voiceMessage);
            return new SelfTestSpeech(voiceMessage, npcData);
        }
        catch (ObjectDisposedException ex) when (_disposed)
        {
            _log.Debug(nameof(ProcessSpeechAsync), $"Plugin unloading, line dropped: {ex.Message}", eventId);
            return Stopped();
        }
        catch (Exception ex)
        {
            _log.Error(nameof(ProcessSpeechAsync), $"Error while starting voice inference: {ex}", eventId);
            return Stopped($"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            slot?.Done.TrySetResult();
        }
    }

    /// <summary>
    /// Result of <see cref="CleanTextAsync"/>. Chat lines can change the language (detected from
    /// the text), which used to travel back through a <c>ref</c> parameter — impossible once the
    /// method is async.
    /// </summary>
    private sealed record CleanedText(string? Text, Dalamud.Game.ClientLanguage Language);

    private async Task<CleanedText> CleanTextAsync(string textValue, TextSource source, EKEventId eventId, Dalamud.Game.ClientLanguage language)
    {
        var cleanText = _textProcessing.StripAngleBracketedText(textValue);
        cleanText = _textProcessing.ReplaceSsmlTokens(cleanText);
        cleanText = _textProcessing.NormalizePunctuation(cleanText);
        cleanText = _config.RemoveStutters ? _textProcessing.RemoveStutters(cleanText) : cleanText;

        // Special handling for chat
        if (source == TextSource.Chat)
        {
            // Off-map chat senders (no resolvable GameObject) are still valid Player entries.
            // Race / Gender start as Unknown and get filled in asynchronously by
            // TryEnrichPlayerFromLodestoneAsync — that's why we hard-set ObjectKind.Pc for the
            // Chat source in GetOrCreateNpcDataAsync, so that enrichment branch fires.
            // SpeakerFollowObj already falls back to LocalPlayer when 3D audio is enabled but
            // the speaker isn't on this map (see VoiceMessage construction), so we don't
            // need to drop the message just because it came from a different zone.
            language = await _languageDetection.GetTextLanguage(cleanText, eventId).ConfigureAwait(false);
        }

        // Apply transformations
        cleanText = _textProcessing.ReplaceDate(cleanText, language);
        cleanText = _textProcessing.ReplaceTime(cleanText, language);
        cleanText = _textProcessing.ReplaceRomanNumbers(cleanText);
        cleanText = _textProcessing.ReplaceCurrency(cleanText);
        cleanText = _textProcessing.ReplaceIntWithVerbal(cleanText, language);
        cleanText = _textProcessing.ReplacePhonetics(cleanText, _db.GetPhoneticCorrectionModels());
        cleanText = _textProcessing.AnalyzeAndImproveText(cleanText);

        if (source == TextSource.Chat)
            cleanText = _textProcessing.ReplaceEmoticons(cleanText);

        cleanText = cleanText.Trim();

        _log.Debug(nameof(CleanTextAsync), $"Cleantext: {cleanText}", eventId);

        // Validate result
        if (string.IsNullOrWhiteSpace(cleanText) || !cleanText.Any() || !_textProcessing.IsSpeakable(cleanText))
        {
            _log.Info(nameof(CleanTextAsync), $"Text not speakable: {cleanText}", eventId);
            return new CleanedText(null, language);
        }

        return new CleanedText(cleanText, language);
    }

    /// <summary>
    /// Resolve a fakename (e.g. "???" or "Mysterious Lady") to a single character row,
    /// disambiguating across multi-match cases. Priority:
    /// <list type="number">
    /// <item>If the alias resolves to exactly one character row, return it.</item>
    /// <item>If multiple match, prefer the row whose <c>CharacterInstance.NpcBaseId</c>
    ///     equals the speaker's BaseId — that's a direct match
    ///     against the actually-spoken NPC and beats heuristics.</item>
    /// <item>Otherwise filter to characters physically present in the object table now
    ///     (anonymous "???" speakers always have their real ENpcBase spawned in the
    ///     scene, even when the dialog box hides their name).</item>
    /// <item>If still ambiguous, prefer one not yet resolved during this dialog session
    ///     (<see cref="_dialogState.SpeakersResolvedThisDialog"/>). FFXIV cutscenes
    ///     typically have each actor speak with a different fakename in turn — this
    ///     tie-breaker mirrors the harvest's silent-actor heuristic.</item>
    /// </list>
    /// Returns <c>null</c> when no candidate survives. Callers leave the speaker name
    /// unchanged and fall through to existing "???"-handling in <c>AddonTalkHelper</c>.
    /// </summary>
    private int? ResolveCharacterByAlias(string fakename, Dalamud.Game.ClientLanguage language, SpeakerSnapshot snapshot, EKEventId eventId)
    {
        // BaseId is authoritative — when the live speaker has a known ENpcBase AND a
        // character_instance row exists for it, that character row beats any name-based
        // alias lookup (even an unambiguous single-candidate match). The alias map can
        // be missing the real speaker entirely; falling through to a wrong-but-popular
        // candidate is what caused dialogues to land under unrelated NPCs.
        var fastPath = TryResolveByBaseId(snapshot.BaseId, language, fakename, eventId);
        if (fastPath.HasValue) return fastPath;

        var candidates = _db.FindCharacterIdsByAlias(fakename, (int)language);
        if (candidates.Count == 0) return null;
        if (candidates.Count == 1) return candidates[0];

        // Multi-match alias and no direct BaseId hit. Try matching candidates against
        // the speaker's ENpcBase via their instance lists — slower than the direct lookup
        // but covers edge cases where the instance row hasn't been seen recently enough
        // to win the OrderBy in FindCharacterIdByNpcBaseId.
        var speakerBaseId = snapshot.BaseId;
        if (speakerBaseId != 0)
        {
            foreach (var charId in candidates)
            {
                var instances = _db.GetInstancesForCharacter(charId);
                if (instances.Any(i => (uint)i.NpcBaseId == speakerBaseId))
                {
                    _log.Debug(nameof(ResolveCharacterByAlias),
                        $"Alias '{fakename}' has {candidates.Count} candidates — picked {charId} via BaseId={speakerBaseId} match.",
                        eventId);
                    return charId;
                }
            }
        }

        // No BaseId match (or no speaker) — fall back to physical-presence filter.
        var spawned = snapshot.SpawnedNpcBaseIds;
        var present = candidates;
        if (spawned.Count > 0)
        {
            var filtered = candidates
                .Where(charId => _db.GetInstancesForCharacter(charId)
                    .Any(i => spawned.Contains((uint)i.NpcBaseId)))
                .ToList();
            if (filtered.Count > 0) present = filtered;
            // If no candidate is physically present, fall through with the original list —
            // the alias was registered for a reason and an inexact pick beats no pick.
        }

        if (present.Count == 1)
        {
            _log.Debug(nameof(ResolveCharacterByAlias),
                $"Alias '{fakename}' has {candidates.Count} candidates — narrowed to {present[0]} via physical presence.",
                eventId);
            return present[0];
        }

        // Still multiple. Prefer one that hasn't been used this dialog yet.
        var notYetSpoken = present.FirstOrDefault(c => !_dialogState.WasSpeakerResolved(c));
        var pick = notYetSpoken != 0 ? notYetSpoken : present[0];
        _log.Debug(nameof(ResolveCharacterByAlias),
            $"Alias '{fakename}' has {present.Count} present candidates — picked {pick} (not-yet-spoken tie-break={notYetSpoken != 0}).",
            eventId);
        return pick;
    }

    /// <summary>
    /// Fast-path of <see cref="ResolveCharacterByAlias"/>: if the live speaker exposes a
    /// known ENpcBase and a <c>character_instance</c> row for it exists in the same
    /// language, return that character row directly. Cutscene actors keep their real
    /// ENpcBase even when the dialog box hides the name as "???" or a fakename, so this
    /// is the most reliable identifier we have. Returns <c>null</c> when speaker is
    /// missing/zero or no instance row matches.
    /// </summary>
    private int? TryResolveByBaseId(uint baseId, Dalamud.Game.ClientLanguage language, string fakename, EKEventId eventId)
    {
        if (baseId == 0) return null;
        var hit = _db.FindCharacterIdByNpcBaseId(baseId, (int)language);
        if (!hit.HasValue) return null;
        _log.Debug(nameof(ResolveCharacterByAlias),
            $"Speaker '{fakename}' resolved by BaseId={baseId} → character {hit.Value} (BaseId beats alias).",
            eventId);
        return hit;
    }

    private async Task<(NpcMapData NpcData, int? AliasCharacterId)> GetOrCreateNpcDataAsync(SpeakerSnapshot snapshot, SeString speakerName, TextSource source, EKEventId eventId, string worldEnglish = "")
    {
        int? aliasCharacterId = null;
        var cleanSpeakerName = _textProcessing.NormalizePunctuation(speakerName.TextValue);
        // Chat senders are always Players. Without forcing this, off-map senders (speaker==null)
        // would fall through with ObjectKind.None and skip the Pc-only Lodestone enrichment
        // branch further down — leaving Race/Gender as Unknown indefinitely.
        var objectKind = source == TextSource.Chat
            ? ObjectKind.Pc
            : snapshot.ObjectKind;
        var npcData = new NpcMapData(objectKind);

        // Get character race and gender
        npcData.Race = snapshot.Race;
        npcData.RaceStr = snapshot.RaceStr;
        npcData.Gender = snapshot.Gender;
        npcData.Name = _textProcessing.CleanUpName(cleanSpeakerName);
        npcData.Language = _clientState.ClientLanguage;
        npcData.World = worldEnglish ?? "";

        // Handle NPC name mapping. Two-step canonicalization:
        //   1) VoiceNames{LANG}.json — community-curated voice families (e.g. "Y'shtola's
        //      Avatar" → "Y'shtola"). Static, ships with the plugin.
        //   2) DB speaker aliases — harvest-discovered (-Fakename-) hints (e.g.
        //      "Mysterious Lady" → "Y'shtola Rhul"). Per-installation, populated by
        //      DialogHarvestService.PersistLinkedDialogs. May be ambiguous for anonymous
        //      markers like "???"; resolved via physical-presence + already-spoken
        //      tracking inside ResolveCharacterByAlias.
        // The DB step only runs when (1) didn't change the name (i.e. VoiceNames missed),
        // so a VoiceNames hit always wins over a per-user alias.
        if (npcData.ObjectKind != ObjectKind.Pc)
        {
            var beforeJson = npcData.Name;
            npcData.Name = _jsonData.GetNpcName(npcData.Name);
            if (string.Equals(beforeJson, npcData.Name, StringComparison.OrdinalIgnoreCase))
            {
                var resolvedCharId = ResolveCharacterByAlias(npcData.Name, npcData.Language, snapshot, eventId);
                if (resolvedCharId.HasValue)
                {
                    var aliasChar = _db.FindCharacterById(resolvedCharId.Value);
                    if (aliasChar != null && !string.IsNullOrEmpty(aliasChar.Name))
                    {
                        npcData.Name = aliasChar.Name;
                        // The caller marks it "used" in this dialog session (tie-breaker for later
                        // multi-match lookups in the same cutscene) unless the line was left behind.
                        aliasCharacterId = resolvedCharId.Value;
                    }
                }
            }
        }

        if (npcData.Name == "PLAYER")
            npcData.Name = string.IsNullOrEmpty(snapshot.LocalPlayerName) ? "PLAYER" : snapshot.LocalPlayerName;
        else if (string.IsNullOrWhiteSpace(npcData.Name) && source == TextSource.AddonBubble)
            npcData.Name = TalkTextHelper.GetBubbleName(snapshot.ZoneName ?? "Unknown", snapshot.Map, snapshot.Position);

        // Body type (child/elder/adult) before the lookup: a first-time NPC gets its first voice
        // picked for it, instead of an adult pick that the fit check replaces.
        BodyType? bodyType = snapshot.BaseId != 0 && source is TextSource.AddonBubble or TextSource.AddonTalk
            ? _characterData.GetBodyType(eventId, snapshot.BaseId)
            : null;
        if (bodyType is { } newBodyType)
            npcData.BodyType = newBodyType;

        // Get or add to database
        var resNpcData = _npcData.GetAddCharacterMapData(npcData, eventId, _backend);
        npcData = resNpcData;

        var changed = false;
        if (bodyType is { } correctedBodyType && npcData.BodyType != correctedBodyType)
        {
            npcData.BodyType = correctedBodyType;
            changed = true;
        }

        // Update object kind if needed
        if (npcData.ObjectKind != objectKind && objectKind != ObjectKind.None)
        {
            npcData.ObjectKind = objectKind;
            changed = true;
        }

        // Re-pick the voice if the cached assignment doesn't fit anymore (e.g. user edited race/gender
        // via "Edit Character", or the body type was corrected above). A re-pick saves the character.
        var repicked = _backend.EnsureFittingVoice(npcData, eventId);
        if (changed && !repicked)
            _npcData.SaveCharacter(npcData);

        // For Player characters with a World but unknown Race/Gender (e.g. chat sender not currently visible),
        // kick off an async Lodestone enrichment. Fire-and-forget — the first message is processed with what we have;
        // subsequent ones use the resolved values.
        if (npcData.ObjectKind == ObjectKind.Pc
            && !string.IsNullOrWhiteSpace(npcData.World)
            && (npcData.Race == NpcRaces.Unknown || npcData.Gender == Genders.None))
        {
            _ = TryEnrichPlayerFromLodestoneAsync(npcData, eventId);
        }

        return (npcData, aliasCharacterId);
    }

    private void LogVoiceClip(VoiceMessage message, SpeakerSnapshot snapshot)
    {
        try
        {
            var speaker = message.Speaker;
            var character = speaker != null
                ? _db.FindCharacter(speaker.Name, speaker.Gender, speaker.Race, (int)speaker.Language)
                : null;
            if (character == null) return;

            // Get zone name and map coordinates
            var zoneName = snapshot.ZoneName ?? "";
            var mapX = 0f;
            var mapY = 0f;
            if (snapshot.Position is { } pos && snapshot.Map is { } map)
                (mapX, mapY) = TalkTextHelper.MapCoordinates(map, pos);

            // Create or update character instance with location data
            if (snapshot.BaseId != 0)
                _db.GetOrCreateInstance(character.Id, snapshot.BaseId, zoneName, mapX, mapY);

            var npcBaseId = (long)snapshot.BaseId;

            // Re-tokenise before persisting. The game hands us the line with the player's name
            // already substituted; storing it that way created a second, player-specific row
            // beside the harvested one (which carries -PlayerFirstName- & co.), splitting the
            // clip's generation rows across two player_content_id buckets while both rows point
            // at the very same WAV. voice_clips must only ever contain tokens — see
            // PlayerNameTokenizer. No-op while the player name is unknown, and the spoken text
            // (message.Text / message.OriginalText) is deliberately left untouched.
            var playerName = _gameObjects.LocalPlayerName ?? "";
            var originalText = PlayerNameTokenizer.Tokenize(message.OriginalText ?? "", playerName);
            var cleanedText = PlayerNameTokenizer.Tokenize(message.Text ?? "", playerName);

            // wav_file_name = the same on-disk hash AudioFileService uses when it writes
            // the file. Stored on every live-path clip so DatabaseService.LogOrUpdateVoiceClip
            // can rescue legacy "orphan" rows the audio backfill created (clips with a
            // wav_file_name but no text yet). When this dialog re-fires in-game and lands
            // here for the first time, the orphan-resolve fallback finds the existing text-less
            // row by (CharacterId, WavFileName) and promotes it instead of inserting a duplicate.
            var wavFileName = _audioFiles.VoiceMessageToFileName(
                _audioFiles.RemovePlayerNameInText(originalText));

            var persisted = _db.LogOrUpdateVoiceClip(new DataClasses.Database.VoiceClipEntity
            {
                CharacterId = character.Id,
                NpcBaseId = npcBaseId,
                Timestamp = DateTime.UtcNow,
                TextSource = (int)message.Source,
                Language = (int)message.Language,
                VoiceKey = speaker?.voice ?? "",
                OriginalText = originalText,
                CleanedText = cleanedText,
                WavFileName = wavFileName,
                // Read-side (VoiceClipManagerService.GetEffectivePlayerId) keys generation rows on
                // this flag, so it must be set in the live path too — otherwise generations are
                // logged with the wrong player_content_id and the UI shows clips as "not generated".
                HasPlayerPlaceholder = TalkTextHelper.ContainsPlayerPlaceholder(originalText),
                SavedToDisk = false,
                BodyType = (int)(speaker?.BodyType ?? BodyType.Adult),
                ZoneName = zoneName,
                MapX = mapX,
                MapY = mapY
            });
            message.VoiceClipId = persisted.Id;
            message.CharacterId = character.Id;
            message.NpcBaseId = (uint)npcBaseId;
            message.HasPlayerPlaceholder = persisted.HasPlayerPlaceholder;
            message.CleanedTextChanged = persisted.CleanedTextChanged;
        }
        catch (Exception ex)
        {
            _log.Debug(nameof(LogVoiceClip), $"Failed to log voice clip: {ex.Message}",
                new EKEventId(0, TextSource.None));
        }
    }

    /// <summary>
    /// If a previous generation of this (clip, player, alias_gender=0) exists on disk, attach
    /// the file stream to <paramref name="voiceMessage"/> and flag it as locally-loaded so
    /// <see cref="IBackendService.GenerationLoopAsync"/> short-circuits the backend call.
    /// Gated on <see cref="Configuration.LoadFromLocalFirst"/> — SaveToLocal is the write side
    /// of the cache and not relevant for playback.
    ///
    /// Two-stage lookup:
    /// <list type="number">
    /// <item>DB <c>voice_clip_generations</c> row — fast path for clips this install has
    ///     already generated (or previously adopted).</item>
    /// <item>Disk fallback — if no DB row, probe the deterministic
    ///     <see cref="IAudioFileService.GetLocalAudioPath"/> path. A hit means the user copied
    ///     a WAV from elsewhere (friend's backup, manual restore); the file gets adopted into
    ///     the DB with the speaker's current voice key so the next playthrough takes the fast
    ///     path. Adoption uses <c>LogVoiceClipGeneration</c> which is upsert-keyed on
    ///     <c>(voice_clip_id, player_content_id, alias_gender)</c>, so re-firing the same
    ///     dialog never duplicates rows.</item>
    /// </list>
    /// </summary>
    private void TryLoadCachedAudio(VoiceMessage voiceMessage, EKEventId eventId)
    {
        if (!_config.LoadFromLocalFirst) return;
        if (voiceMessage.VoiceClipId <= 0) return;

        try
        {
            var playerId = _gameObjects.GetEffectivePlayerContentId(voiceMessage.HasPlayerPlaceholder);
            var gen = _db.GetVoiceClipGeneration(voiceMessage.VoiceClipId, playerId);

            // Voice-key staleness gate. The cached generation row stores the voice that was
            // used when the WAV was originally generated. If the user has since switched the
            // NPC's voice (e.g. NPC10 → NPC11), the on-disk audio is now stale — replaying
            // it would silently ignore the user's voice change. Treat as cache miss so the
            // backend regenerates; LogVoiceClipGeneration upserts the row in place with the
            // new voice_key + new save_path (filenames are voice-key-INDEPENDENT, so the
            // fresh WAV overwrites the stale one).
            //
            // Skipped when:
            //   - the speaker has no voice configured at all (Speaker.voice empty) — there's
            //     nothing to compare against, and the user can't have wanted a "different"
            //     voice without picking one
            //   - None-mode is active (HasLiveGeneration == false) — backend can't regenerate,
            //     so playing whatever's cached is the best we can do
            // Multi-epoch NPCs (per Issue 3 in voice-sample-improvements plan) will need a
            // valid-voice-set check here once that feature lands; today every NPC has at most
            // one configured voice so a plain equality compare is correct.
            // §5.5 (plan game-voice-reference): switching the feature off takes effect at once —
            // a clip that was generated from the game voice is not replayed while it is off
            // (the user chose to keep those files), the voice pack generates the line instead.
            if (gen != null
                && gen.ReferenceSource == (int)ReferenceSource.GameVoice
                && !_config.GameVoiceReferenceEnabled
                && _config.HasLiveGeneration)
            {
                _log.Info(nameof(TryLoadCachedAudio),
                    $"Cached clip {voiceMessage.VoiceClipId} was generated from the game voice, which is off. Regenerating.",
                    eventId);
                return;
            }

            // Sentence continuation (JoinSplitSentences): the box is spoken with a different text than
            // the cached WAV was made from (first time joined, or the joined text changed). The WAV
            // name only depends on the box text, so the backend overwrites the stale file.
            if (voiceMessage.SentenceJoined && voiceMessage.CleanedTextChanged && _config.HasLiveGeneration)
            {
                _log.Info(nameof(TryLoadCachedAudio),
                    $"Cached clip {voiceMessage.VoiceClipId} was made without the sentence continuation. Regenerating.",
                    eventId);
                return;
            }

            var currentVoice = voiceMessage.Speaker?.voice ?? "";
            if (gen != null
                && _config.HasLiveGeneration
                && !string.IsNullOrEmpty(currentVoice)
                && !string.Equals(gen.VoiceKey ?? "", currentVoice, StringComparison.Ordinal))
            {
                _log.Info(nameof(TryLoadCachedAudio),
                    $"Cache invalidated for clip {voiceMessage.VoiceClipId}: " +
                    $"saved voice='{gen.VoiceKey}' != current voice='{currentVoice}'. Regenerating.",
                    eventId);
                // Don't fall through to disk-adopt either — the orphan WAV would be the SAME
                // stale file, and adopting it under the new voice_key would just re-cache the
                // bug. Hand off to the backend cleanly.
                return;
            }

            var path = gen?.SavePath;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
            {
                // No DB row (or row points at a missing file). Probe the deterministic
                // on-disk location — if a WAV lives there it was either written by an
                // older install, restored from a backup, or copied in by the user.
                // Promote it to a real generation row so future plays are fast-path.
                var orphan = _audioFiles.TryFindExistingLocalAudio(_config.LocalSaveLocation, voiceMessage);
                if (orphan == null) return;

                var voiceKey = voiceMessage.Speaker?.voice ?? "";
                var playerName = _gameObjects.LocalPlayerName ?? "";
                _db.LogVoiceClipGeneration(voiceMessage.VoiceClipId, playerId, playerName, orphan, voiceKey);
                _log.Info(nameof(TryLoadCachedAudio),
                    $"Adopted on-disk audio (no prior DB row): {orphan}", eventId);
                path = orphan;
            }

            voiceMessage.Stream = System.IO.File.OpenRead(path);
            voiceMessage.LoadedLocally = true;
            _log.Debug(nameof(TryLoadCachedAudio),
                $"Cache hit — replaying saved audio: {path}", eventId);
        }
        catch (Exception ex)
        {
            // Cache lookup failed — fall through to normal generation. Don't crash the pipeline.
            _log.Warning(nameof(TryLoadCachedAudio),
                $"Cache lookup failed, will regenerate: {ex.Message}", eventId);
        }
    }

    private bool IsNpcMuted(NpcMapData npcData, TextSource source, EKEventId eventId)
    {
        switch (source)
        {
            case TextSource.AddonBubble:
                if (!npcData.HasBubbles)
                    npcData.HasBubbles = true;

                if (npcData.VolumeBubble == 0f || !npcData.IsEnabledBubble)
                {
                    _log.Info(nameof(IsNpcMuted), $"Bubble is muted: {npcData}", eventId);
                    return true;
                }
                break;

            case TextSource.AddonBattleTalk:
            case TextSource.AddonTalk:
                if (npcData.Volume == 0f || !npcData.IsEnabled)
                {
                    _log.Info(nameof(IsNpcMuted), $"NPC is muted: {npcData}", eventId);
                    return true;
                }
                break;

            case TextSource.AddonCutsceneSelectString:
            case TextSource.AddonSelectString:
            case TextSource.Chat:
                if (npcData.Volume == 0f || !npcData.IsEnabled)
                {
                    _log.Info(nameof(IsNpcMuted), $"Player is muted: {npcData}", eventId);
                    return true;
                }
                break;
        }

        return false;
    }

    private float GetNpcVolume(NpcMapData npcData, TextSource source)
    {
        return source switch
        {
            TextSource.AddonBubble => npcData.VolumeBubble,
            _ => npcData.Volume
        };
    }

    private bool ShouldUse3DAudio(TextSource source)
    {
        return source switch
        {
            TextSource.AddonBubble => true,
            TextSource.AddonTalk => _config.VoiceDialogueIn3D,
            TextSource.Chat => _config.VoiceChatIn3D,
            _ => false
        };
    }
}
