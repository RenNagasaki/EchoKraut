using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.Backend;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Helper.Functional.GameVoice;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using EchoScd;

namespace Echokraut.Services;

/// <inheritdoc cref="IGameVoiceReferenceService"/>
public sealed class GameVoiceReferenceService : IGameVoiceReferenceService
{
    /// <summary>How long a <c>/health</c> answer is trusted before the next line asks again.</summary>
    internal static readonly TimeSpan ProbeTtl = TimeSpan.FromMinutes(5);

    /// <summary>NPCs whose decoded reference stays in memory (§2.1: "z. B. 20 NPCs").</summary>
    internal const int LruCapacity = 20;

    /// <summary>
    /// How long the FIRST line of a not-yet-ranked NPC waits for the quick ranking stage before it
    /// falls back to the voice pack. Before 2026-11-15 the live path never waited, so that line
    /// always spoke with a pack voice and the game voice only arrived 8–9 s later (Whisper checks).
    /// </summary>
    internal static readonly TimeSpan DefaultFirstLineWait = TimeSpan.FromSeconds(4);

    /// <summary><see cref="DefaultFirstLineWait"/>; settable so tests need not wait seconds.</summary>
    internal TimeSpan FirstLineWait { get; set; } = DefaultFirstLineWait;

    /// <summary>
    /// Candidates the quick stage decodes (newest first). Live 2026-11-15: ~100 ms per clip, so all
    /// 40 took 4.0–4.1 s and missed the 4 s budget; the refine stage scores the rest.
    /// </summary>
    internal const int QuickStageCandidates = 10;

    internal const string AliasResource = "Echokraut.Resources.GameVoiceAliases.json";
    internal const string SplitsResource = "Echokraut.Resources.GameVoiceActorSplits.json";
    internal const string AliasOverrideFile = "game_voice_aliases.json";
    internal const string SplitsOverrideFile = "game_voice_actor_splits.json";

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly Configuration _config;
    private readonly ILogService _log;
    private readonly IDatabaseService _db;
    private readonly IGameVoiceDataSource _data;
    private readonly IEchokrauTtsReferenceClient _client;
    private readonly Func<DateTime> _utcNow;
    private readonly CancellationTokenSource _cts = new();

    private readonly List<GameVoiceAliasEntry> _aliases;
    private readonly VoiceActorSplits _splits;

    // Text indexes per language (text only, built once on first use).
    private readonly object _indexLock = new();
    private readonly object _buildLock = new();
    private readonly Dictionary<ClientLanguage, LanguageIndex> _indexes = new();
    private readonly ConcurrentDictionary<ClientLanguage, Task> _indexBuildsPending = new();

    // Server probe.
    private readonly object _probeLock = new();
    private ProbeState _probe = ProbeState.Unknown;
    private bool _asrAvailable;
    private DateTime _probedUtc = DateTime.MinValue;
    private int _probeRunning;
    private volatile Task? _probeTask;
    private GameVoiceAvailability _lastReported = GameVoiceAvailability.Disabled;

    // Ranking runs in two stages: the quick stage (decode + pre-score, no Whisper) under _rankGate
    // puts a provisional reference into the LRU at once; the ASR stage under _asrGate refines it and
    // stores the index. Two gates, so a new NPC's quick stage never waits behind another NPC's
    // Whisper checks. Each NPC queued at most once; NPCs without usable clips are remembered for
    // this session so every line of an unvoiced NPC doesn't re-scan.
    private readonly SemaphoreSlim _rankGate = new(1, 1);
    private readonly SemaphoreSlim _asrGate = new(1, 1);
    private readonly ConcurrentDictionary<(int, int), byte> _rankPending = new();
    // Completed when a queued ranking has finished its quick stage (or failed) — the first line waits on it.
    private readonly ConcurrentDictionary<(int, int), TaskCompletionSource<bool>> _quickReady = new();
    private readonly ConcurrentDictionary<(int, int), byte> _noCandidates = new();

    private readonly ReferenceLru _lru = new(LruCapacity);
    private volatile bool _indexBuildRunning;
    private bool _disposed;

    public event Action<GameVoiceAvailability>? AvailabilityChanged;

    public GameVoiceReferenceService(
        Configuration config,
        ILogService log,
        IDatabaseService db,
        IGameVoiceDataSource data,
        IEchokrauTtsReferenceClient client,
        string configDirectory)
        : this(config, log, db, data, client, configDirectory, () => DateTime.UtcNow)
    {
    }

    internal GameVoiceReferenceService(
        Configuration config,
        ILogService log,
        IDatabaseService db,
        IGameVoiceDataSource data,
        IEchokrauTtsReferenceClient client,
        string configDirectory,
        Func<DateTime> utcNow)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));

        _aliases = LoadAliases(configDirectory);
        _splits = LoadSplits(configDirectory);
    }

    // ── Availability (§5.3) ─────────────────────────────────────────────────

    public GameVoiceAvailability Availability
    {
        get
        {
            if (!_config.GameVoiceReferenceEnabled) return GameVoiceAvailability.Disabled;
            if (_config.BackendSelection != TTSBackends.EchokrauTTS) return GameVoiceAvailability.WrongBackend;
            lock (_probeLock)
            {
                return _probe switch
                {
                    ProbeState.Supported => GameVoiceAvailability.Available,
                    ProbeState.Unsupported => GameVoiceAvailability.ServerUnsupported,
                    _ => GameVoiceAvailability.Unknown,
                };
            }
        }
    }

    public bool IsIndexBuildRunning => _indexBuildRunning;

    public async Task<GameVoiceAvailability> RefreshAvailabilityAsync(EKEventId eventId, CancellationToken ct = default)
    {
        if (!_config.GameVoiceReferenceEnabled || _config.BackendSelection != TTSBackends.EchokrauTTS)
            return Report(eventId);

        var health = await _client.GetHealthAsync(eventId, ct).ConfigureAwait(false);
        lock (_probeLock)
        {
            // Only an explicit true counts. A missing field is an older wrapper that would treat
            // ref_audio as an unknown field — and might write anything it gets to disk.
            _probe = health?.inline_reference == true ? ProbeState.Supported : ProbeState.Unsupported;
            _asrAvailable = health?.asr_check == true;
            _probedUtc = _utcNow();
        }
        return Report(eventId);
    }

    public void ReportReferenceRejected(EKEventId eventId)
    {
        lock (_probeLock)
        {
            _probe = ProbeState.Unknown;
            _probedUtc = DateTime.MinValue;
        }
        _log.Warning(nameof(ReportReferenceRejected),
            "EchokrauTTS rejected the game-voice reference; using the voice pack and asking /health again.", eventId);
        Report(eventId);
    }

    /// <summary>Logs a state change once ("einmalige Info", §5.3) and raises the event.</summary>
    private GameVoiceAvailability Report(EKEventId eventId)
    {
        var now = Availability;
        bool changed;
        lock (_probeLock)
        {
            changed = now != _lastReported;
            _lastReported = now;
        }
        if (!changed) return now;
        if (now == GameVoiceAvailability.ServerUnsupported)
            _log.Info(nameof(Availability),
                "EchokrauTTS does not support in-memory game-voice references (/health inline_reference missing or false) — using the voice pack.",
                eventId);
        else if (now == GameVoiceAvailability.Available)
            _log.Info(nameof(Availability), "Game-voice reference available.", eventId);
        AvailabilityChanged?.Invoke(now);
        return now;
    }

    private void EnsureFreshProbe(EKEventId eventId)
    {
        bool stale;
        lock (_probeLock) stale = _probe == ProbeState.Unknown || _utcNow() - _probedUtc > ProbeTtl;
        if (!stale || Interlocked.Exchange(ref _probeRunning, 1) == 1) return;
        _probeTask = Task.Run(async () =>
        {
            try { await RefreshAvailabilityAsync(eventId, _cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { /* disposed */ }
            catch (Exception ex) { _log.Warning(nameof(EnsureFreshProbe), ex.Message, eventId); }
            finally { Interlocked.Exchange(ref _probeRunning, 0); }
        });
    }

    // ── Live path ───────────────────────────────────────────────────────────

    /// <summary>The non-waiting lookup behind <see cref="GetReferenceAsync"/>: memory, then the stored index.</summary>
    public InlineVoiceReference? TryGetReference(GameVoiceSpeaker speaker, EKEventId eventId)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        if (_disposed || speaker.CharacterId <= 0 || string.IsNullOrWhiteSpace(speaker.Name)) return null;

        var availability = Availability;
        if (availability is GameVoiceAvailability.Disabled or GameVoiceAvailability.WrongBackend) return null;
        EnsureFreshProbe(eventId);
        if (availability != GameVoiceAvailability.Available) return null;

        var key = Key(speaker);
        if (_lru.TryGet(key, out var cached)) return cached;

        var rows = _db.GetGameVoiceReferences(speaker.CharacterId, (int)speaker.Language);
        if (rows.Count == 0 || rows.Any(r => r.IndexVersion != GameVoiceRanking.IndexVersion))
        {
            QueueRanking(speaker, eventId);
            return null;
        }

        var index = TryGetBuiltIndex(speaker.Language);
        if (index == null)
        {
            // The clip ids are known, their game text is not yet: build the text index in the
            // background, this line uses the voice pack.
            QueueIndexBuild(speaker.Language, eventId);
            return null;
        }

        var clips = new List<DecodedReferenceClip>(rows.Count);
        foreach (var row in rows)
        {
            var clip = index.LinesByBase.TryGetValue(row.AudioBase, out var line)
                ? DecodeClip(line, speaker.Language)
                : null;
            if (clip == null)
            {
                // §2.6: a clip a patch removed (or whose text changed) invalidates the index.
                _log.Info(nameof(TryGetReference),
                    $"Stored game-voice clip {row.AudioBase} is gone; re-ranking character {speaker.CharacterId}.", eventId);
                _db.ReplaceGameVoiceReferences(speaker.CharacterId, (int)speaker.Language, Array.Empty<GameVoiceReferenceEntity>());
                QueueRanking(speaker, eventId);
                return null;
            }
            clips.Add(clip);
        }

        var reference = InlineReferenceAssembler.Assemble(clips);
        if (reference != null) _lru.Put(key, reference);
        return reference;
    }

    public async Task<InlineVoiceReference?> GetReferenceAsync(GameVoiceSpeaker speaker, EKEventId eventId, CancellationToken ct = default)
    {
        // One budget for everything a first line may have to wait for, in the order it comes up:
        // the /health probe (first line after a plugin start), the text index, the quick ranking
        // stage. Each TryGetReference call starts the next step; nothing pending → voice pack now.
        var deadline = _utcNow() + FirstLineWait;
        while (true)
        {
            var reference = TryGetReference(speaker, eventId);
            if (reference != null) return reference;
            var pending = PendingWorkFor(speaker);
            if (pending == null) return null;
            var remaining = deadline - _utcNow();
            if (remaining <= TimeSpan.Zero
                || await Task.WhenAny(pending, Task.Delay(remaining, ct)).ConfigureAwait(false) != pending)
            {
                _log.Info(nameof(GetReferenceAsync),
                    $"Game voice for character {speaker.CharacterId} not ready after {FirstLineWait.TotalSeconds:0} s; this line uses the voice pack.", eventId);
                return null;
            }
        }
    }

    /// <summary>The background step this speaker's reference is waiting for, or null if none runs.</summary>
    private Task? PendingWorkFor(GameVoiceSpeaker speaker)
    {
        if (_probeTask is { IsCompleted: false } probe) return probe;
        if (_indexBuildsPending.TryGetValue(speaker.Language, out var index)) return index;
        return _quickReady.TryGetValue(Key(speaker), out var quick) ? quick.Task : null;
    }

    private DecodedReferenceClip? DecodeClip(GameVoiceLine line, ClientLanguage language)
    {
        var pcm = _data.TryDecodeVoice(line.AudioBase, language);
        return pcm == null ? null : new DecodedReferenceClip(line.AudioBase, line.Text, ToMono24k(pcm));
    }

    private void QueueRanking(GameVoiceSpeaker speaker, EKEventId eventId)
    {
        if (!_config.GameVoiceRankOnConversationStart) return;
        var key = Key(speaker);
        if (_noCandidates.ContainsKey(key) || !_rankPending.TryAdd(key, 0)) return;
        _quickReady[key] = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(async () =>
        {
            try { await RankAsync(speaker, eventId, _cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { /* disposed */ }
            catch (Exception ex) { _log.Warning(nameof(QueueRanking), ex.ToString(), eventId); }
            finally
            {
                // A failure before the quick stage must not leave the first line waiting the full time.
                if (_quickReady.TryRemove(key, out var quick)) quick.TrySetResult(false);
                _rankPending.TryRemove(key, out _);
            }
        });
    }

    private void QueueIndexBuild(ClientLanguage language, EKEventId eventId)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_indexBuildsPending.TryAdd(language, gate.Task)) return;
        _ = Task.Run(() =>
        {
            try { GetOrBuildIndex(language, _cts.Token, eventId); }
            catch (OperationCanceledException) { /* disposed */ }
            catch (Exception ex) { _log.Warning(nameof(QueueIndexBuild), ex.ToString(), eventId); }
            finally
            {
                _indexBuildsPending.TryRemove(language, out _);
                gate.TrySetResult();
            }
        });
    }

    // ── Ranking (§4) ────────────────────────────────────────────────────────

    public async Task<int> RankAsync(GameVoiceSpeaker speaker, EKEventId eventId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        if (speaker.CharacterId <= 0 || string.IsNullOrWhiteSpace(speaker.Name)) return 0;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        QuickRanking quick;
        await _rankGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            quick = QuickStage(speaker, eventId, ct);
        }
        finally
        {
            _rankGate.Release();
        }
        var quickMs = watch.ElapsedMilliseconds;
        if (_quickReady.TryGetValue(Key(speaker), out var ready)) ready.TrySetResult(true);

        await _asrGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await AsrStageAsync(speaker, quick, eventId, quickMs, watch, ct).ConfigureAwait(false);
        }
        finally
        {
            _asrGate.Release();
        }
    }

    private sealed record QuickRanking(int LineCount, List<GameVoiceLine> Candidates, List<ScoredClip> Scored, string Epoch);

    /// <summary>
    /// Decode + pre-score (no Whisper). Puts a provisional reference into the LRU so a waiting first
    /// line can speak with the game voice now; the ASR stage replaces it with the stored index.
    /// </summary>
    private QuickRanking QuickStage(GameVoiceSpeaker speaker, EKEventId eventId, CancellationToken ct)
    {
        var language = speaker.Language;
        var langCode = LanguageCode(language);
        var index = GetOrBuildIndex(language, ct, eventId);

        var lines = CandidateLines(speaker, index);
        var npcName = speaker.Name.Trim();
        var epoch = _splits.LatestEpoch(npcName, langCode);
        var candidates = lines
            .Where(l => _splits.IsLatestEpoch(npcName, langCode, l.AudioBase))          // F4: newest actor only
            .Where(l => SpeechTextFilter.IsSpeech(l.Text, langCode))                     // §4 text, hard
            .OrderByDescending(l => l.AudioBase, StringComparer.Ordinal)                 // newest patch first
            .Take(GameVoiceRanking.MaxDecodedCandidates)
            .ToList();

        var scored = PreScoreAll(candidates.Take(QuickStageCandidates), language, langCode, ct);
        var top = TopByPreScore(scored);

        // Only when a live line waits for it: the batch index build would otherwise push the NPCs of
        // the current conversation out of the 20-entry LRU and decode every chosen clip twice.
        if (_quickReady.ContainsKey(Key(speaker)))
        {
            var clips = Choose(top).Select(c => DecodeClip(c.Line, language)).OfType<DecodedReferenceClip>().ToList();
            var provisional = InlineReferenceAssembler.Assemble(clips);
            if (provisional != null) _lru.Put(Key(speaker), provisional);
        }
        return new QuickRanking(lines.Count, candidates, scored, epoch);
    }

    /// <summary>Decode + §4 hard duration filter + pre-score. PCM is not kept (≤ 40 clips).</summary>
    private List<ScoredClip> PreScoreAll(IEnumerable<GameVoiceLine> lines, ClientLanguage language, string langCode, CancellationToken ct)
    {
        var scored = new List<ScoredClip>();
        foreach (var line in lines)
        {
            ct.ThrowIfCancellationRequested();
            var pcm = _data.TryDecodeVoice(line.AudioBase, language);
            if (pcm == null) continue;
            var seconds = pcm.Seconds;
            if (!GameVoiceRanking.IsAcceptableDuration(seconds)) continue;              // §4 duration, hard
            var metrics = SignalAnalyzer.Analyze(pcm);
            var gate = SignalAnalyzer.Check(metrics);
            scored.Add(new ScoredClip(line, seconds,
                GameVoiceRanking.PreScore(line.Text, seconds, langCode, metrics, gate)));
        }
        return scored;
    }

    /// <summary>The <see cref="GameVoiceRanking.AsrTopN"/> best by pre-score, final score = pre-score until Whisper ran.</summary>
    private static List<ScoredClip> TopByPreScore(List<ScoredClip> scored)
    {
        var top = scored.OrderByDescending(s => s.PreScore).Take(GameVoiceRanking.AsrTopN).ToList();
        foreach (var clip in top) clip.FinalScore = GameVoiceRanking.FinalScore(clip.PreScore, null);
        return top;
    }

    /// <summary>
    /// Pre-scores the candidates the quick stage skipped, Whisper-checks the top clips (when the
    /// server offers it), then stores the index.
    /// </summary>
    private async Task<int> AsrStageAsync(
        GameVoiceSpeaker speaker, QuickRanking quick, EKEventId eventId, long quickMs,
        System.Diagnostics.Stopwatch watch, CancellationToken ct)
    {
        var language = speaker.Language;
        var langCode = LanguageCode(language);
        var scored = quick.Scored.Concat(PreScoreAll(quick.Candidates.Skip(QuickStageCandidates), language, langCode, ct)).ToList();
        var top = TopByPreScore(scored);
        bool asr;
        lock (_probeLock) asr = _asrAvailable;
        if (asr)
        {
            foreach (var clip in top)
            {
                var pcm = _data.TryDecodeVoice(clip.Line.AudioBase, language);
                var heard = pcm == null
                    ? null
                    : await _client.AsrCheckAsync(eventId, ToMono24k(pcm), langCode.ToLowerInvariant(), ct).ConfigureAwait(false);
                double? wer = heard != null ? WordErrorRate.Compute(clip.Line.Text, heard, langCode) : null;
                clip.FinalScore = GameVoiceRanking.FinalScore(clip.PreScore, wer);
            }
        }

        var chosen = Choose(top);
        var now = _utcNow();
        var rows = chosen.Select((c, i) => new GameVoiceReferenceEntity
        {
            CharacterId = speaker.CharacterId,
            Language = (int)language,
            Epoch = quick.Epoch,
            AudioBase = c.Line.AudioBase,
            Rank = i + 1,
            Score = c.FinalScore,
            IndexVersion = GameVoiceRanking.IndexVersion,
            CreatedUtc = now,
        }).ToList();

        var key = Key(speaker);
        _db.ReplaceGameVoiceReferences(speaker.CharacterId, (int)language, rows);
        _lru.Remove(key); // drops the provisional reference; the next line reads the stored index
        if (rows.Count == 0) _noCandidates.TryAdd(key, 0);
        else _noCandidates.TryRemove(key, out _);

        _log.Info(nameof(RankAsync),
            $"Game-voice ranking for character {speaker.CharacterId} ({langCode}): {quick.LineCount} line(s), " +
            $"{quick.Candidates.Count} candidate(s), {scored.Count} usable, {rows.Count} stored" +
            (asr ? "" : " (no ASR check)") +
            $"; quick stage {quickMs} ms, total {watch.ElapsedMilliseconds} ms", eventId);
        return rows.Count;
    }

    /// <summary>
    /// Best clip always; up to two more spread over duration (§4 "Diversität") from the rest of the
    /// eligible top clips, all above <see cref="GameVoiceRanking.MinScore"/>; returned best first.
    /// </summary>
    private static List<ScoredClip> Choose(List<ScoredClip> top)
    {
        var eligible = top.Where(c => c.FinalScore >= GameVoiceRanking.MinScore)
            .OrderByDescending(c => c.FinalScore).ToList();
        if (eligible.Count == 0) return eligible;
        var rest = SampleSelector.PickDiverse(eligible.Skip(1).ToList(), GameVoiceRanking.MaxReferences - 1, c => c.Seconds);
        return new[] { eligible[0] }.Concat(rest.OrderByDescending(c => c.FinalScore)).ToList();
    }

    /// <summary>
    /// The lines that are "the same NPC" (§2.2, §3, F2): resolve the speaker to ENpcResident ids
    /// (live base id, the character's DB instances, exact client-language name), take their English
    /// names, and ask the speaker map which tokens those names own.
    /// </summary>
    internal List<GameVoiceLine> CandidateLines(GameVoiceSpeaker speaker, LanguageIndex index)
    {
        var ids = new HashSet<uint>();
        if (speaker.NpcBaseId != 0) ids.Add(speaker.NpcBaseId);
        foreach (var instance in _db.GetInstancesForCharacter(speaker.CharacterId))
            if (instance.NpcBaseId > 0) ids.Add((uint)instance.NpcBaseId);
        var name = speaker.Name.Trim();
        foreach (var (id, clientName) in index.ClientNames)
            if (string.Equals(clientName, name, StringComparison.OrdinalIgnoreCase)) ids.Add(id);

        var englishNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
            if (index.EnglishNames.TryGetValue(id, out var en)) englishNames.Add(en);
        if (speaker.Language == ClientLanguage.English) englishNames.Add(name);

        var result = new List<GameVoiceLine>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in index.Speakers.TokensFor(englishNames))
            foreach (var line in index.Text.LinesFor(token))
                if (seen.Add(line.AudioBase)) result.Add(line);
        return result;
    }

    // ── Batch (F5) ──────────────────────────────────────────────────────────

    public async Task<int> BuildIndexAsync(ClientLanguage language, IProgress<(int Done, int Total)>? progress, CancellationToken ct = default)
    {
        if (_indexBuildRunning) return 0;
        _indexBuildRunning = true;
        try
        {
            var eventId = new EKEventId(0, TextSource.None);
            if (Availability != GameVoiceAvailability.Available)
                await RefreshAvailabilityAsync(eventId, ct).ConfigureAwait(false);
            if (Availability != GameVoiceAvailability.Available)
            {
                _log.Info(nameof(BuildIndexAsync), $"Not building the game-voice index: {Availability}.", eventId);
                return 0;
            }

            var npcs = _db.GetNpcs()
                .Where(c => c.Language == (int)language && !string.IsNullOrWhiteSpace(c.Name))
                .Where(c =>
                {
                    var rows = _db.GetGameVoiceReferences(c.Id, (int)language);
                    return rows.Count == 0 || rows.Any(r => r.IndexVersion != GameVoiceRanking.IndexVersion);
                })
                .ToList();

            var indexed = 0;
            for (var i = 0; i < npcs.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var c = npcs[i];
                if (await RankAsync(new GameVoiceSpeaker(c.Id, c.Name, 0, language), eventId, ct).ConfigureAwait(false) > 0)
                    indexed++;
                progress?.Report((i + 1, npcs.Count));
            }
            _log.Info(nameof(BuildIndexAsync), $"Game-voice index: {indexed} of {npcs.Count} NPC(s) got a reference.", eventId);
            return indexed;
        }
        finally
        {
            _indexBuildRunning = false;
        }
    }

    public void ClearMemory()
    {
        _lru.Clear();
        _noCandidates.Clear();
        lock (_indexLock) _indexes.Clear();
    }

    // ── Text index (§2.2) ───────────────────────────────────────────────────

    internal sealed record LanguageIndex(
        GameVoiceTextIndex Text,
        GameVoiceSpeakerMap Speakers,
        IReadOnlyDictionary<string, GameVoiceLine> LinesByBase,
        IReadOnlyDictionary<uint, string> ClientNames,
        IReadOnlyDictionary<uint, string> EnglishNames);

    private LanguageIndex? TryGetBuiltIndex(ClientLanguage language)
    {
        lock (_indexLock) return _indexes.TryGetValue(language, out var idx) ? idx : null;
    }

    internal LanguageIndex GetOrBuildIndex(ClientLanguage language, CancellationToken ct, EKEventId eventId)
    {
        if (TryGetBuiltIndex(language) is { } ready) return ready;
        // Building scans every cutscene sheet (seconds). It runs under its own lock so the live
        // path's TryGetBuiltIndex (dictionary lock only) never waits for it.
        lock (_buildLock)
        {
            if (TryGetBuiltIndex(language) is { } existing) return existing;

            var text = GameVoiceTextIndex.Build(_data.EnumerateCutsceneRows(language, ct));
            var english = _data.GetNpcNames(ClientLanguage.English);
            var client = language == ClientLanguage.English ? english : _data.GetNpcNames(language);
            var speakers = GameVoiceSpeakerMap.Build(text.Tokens, english, _aliases, out var warnings);
            foreach (var w in warnings) _log.Warning(nameof(GetOrBuildIndex), w, eventId);

            var byBase = new Dictionary<string, GameVoiceLine>(StringComparer.Ordinal);
            foreach (var token in text.Tokens)
                foreach (var line in text.LinesFor(token))
                    byBase[line.AudioBase] = line;

            var built = new LanguageIndex(text, speakers, byBase, client, english);
            lock (_indexLock) _indexes[language] = built;
            _log.Info(nameof(GetOrBuildIndex),
                $"Game-voice text index ({LanguageCode(language)}): {text.LineCount} voiced line(s).", eventId);
            return built;
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static (int, int) Key(GameVoiceSpeaker s) => (s.CharacterId, (int)s.Language);

    /// <summary>echoscd language code (also what <c>SpeechTextFilter</c> and the splits file use).</summary>
    internal static string LanguageCode(ClientLanguage language) => language switch
    {
        ClientLanguage.German => "DE",
        ClientLanguage.French => "FR",
        ClientLanguage.Japanese => "JA",
        _ => "EN",
    };

    /// <summary>The data source already resamples to 24 kHz mono; this guards a source that does not.</summary>
    private static short[] ToMono24k(PcmBuffer pcm) =>
        pcm.Channels == 1 && pcm.SampleRate == InlineVoiceReference.SampleRate
            ? pcm.Samples
            : PcmResampler.ToMono(pcm, InlineVoiceReference.SampleRate).Samples;

    private List<GameVoiceAliasEntry> LoadAliases(string configDirectory)
    {
        var list = new List<GameVoiceAliasEntry>();
        foreach (var file in LoadLayered<GameVoiceAliasFile>(AliasResource, configDirectory, AliasOverrideFile))
            list.AddRange(file.Aliases ?? new List<GameVoiceAliasEntry>());
        return list;
    }

    private VoiceActorSplits LoadSplits(string configDirectory)
    {
        var merged = new VoiceActorSplitsFile { Version = 2 };
        foreach (var file in LoadLayered<VoiceActorSplitsFile>(SplitsResource, configDirectory, SplitsOverrideFile))
            merged.Splits.AddRange(file.Splits ?? new List<VoiceActorSplitEntry>());
        var splits = VoiceActorSplits.Build(merged, out var warnings);
        foreach (var w in warnings) _log.Warning(nameof(LoadSplits), w, new EKEventId(0, TextSource.None));
        return splits;
    }

    /// <summary>Embedded resource first, then the local override in the plugin config dir (later wins).</summary>
    private IEnumerable<T> LoadLayered<T>(string resource, string configDirectory, string overrideFile) where T : class
    {
        var result = new List<T>();
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
            if (stream != null && JsonSerializer.Deserialize<T>(stream, JsonOpts) is { } embedded) result.Add(embedded);
        }
        catch (Exception ex)
        {
            _log.Warning(nameof(LoadLayered), $"Embedded {resource} unreadable: {ex.Message}", new EKEventId(0, TextSource.None));
        }

        if (string.IsNullOrEmpty(configDirectory)) return result;
        var path = Path.Combine(configDirectory, overrideFile);
        if (!File.Exists(path)) return result;
        try
        {
            if (JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOpts) is { } local) result.Add(local);
        }
        catch (Exception ex)
        {
            _log.Warning(nameof(LoadLayered), $"{path} unreadable, ignored: {ex.Message}", new EKEventId(0, TextSource.None));
        }
        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
        ClearMemory();
    }

    private enum ProbeState { Unknown, Supported, Unsupported }

    private sealed class ScoredClip
    {
        public ScoredClip(GameVoiceLine line, double seconds, double preScore)
        {
            Line = line;
            Seconds = seconds;
            PreScore = preScore;
            FinalScore = preScore;
        }

        public GameVoiceLine Line { get; }
        public double Seconds { get; }
        public double PreScore { get; }
        public double FinalScore { get; set; }
    }

    /// <summary>Tiny thread-safe LRU of assembled references (decoded PCM, RAM only).</summary>
    private sealed class ReferenceLru
    {
        private readonly int _capacity;
        private readonly object _lock = new();
        private readonly LinkedList<((int, int) Key, InlineVoiceReference Value)> _order = new();
        private readonly Dictionary<(int, int), LinkedListNode<((int, int) Key, InlineVoiceReference Value)>> _map = new();

        public ReferenceLru(int capacity) => _capacity = capacity;

        public bool TryGet((int, int) key, out InlineVoiceReference value)
        {
            lock (_lock)
            {
                if (_map.TryGetValue(key, out var node))
                {
                    _order.Remove(node);
                    _order.AddFirst(node);
                    value = node.Value.Value;
                    return true;
                }
            }
            value = null!;
            return false;
        }

        public void Put((int, int) key, InlineVoiceReference value)
        {
            lock (_lock)
            {
                if (_map.TryGetValue(key, out var existing)) _order.Remove(existing);
                var node = _order.AddFirst((key, value));
                _map[key] = node;
                while (_map.Count > _capacity && _order.Last is { } last)
                {
                    _order.RemoveLast();
                    _map.Remove(last.Value.Key);
                }
            }
        }

        public void Remove((int, int) key)
        {
            lock (_lock)
                if (_map.Remove(key, out var node)) _order.Remove(node);
        }

        public void Clear()
        {
            lock (_lock) { _map.Clear(); _order.Clear(); }
        }
    }
}
