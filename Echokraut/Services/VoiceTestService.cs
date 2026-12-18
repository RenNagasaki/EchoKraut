using System;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services.Queue;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;

namespace Echokraut.Services;

internal class VoiceTestService : IVoiceTestService
{
    private readonly ILogService _log;
    private readonly IVolumeService _volumeService;
    private readonly IBackendService _backend;
    private readonly IAudioPlaybackService _audioPlayback;
    private readonly IClientState _clientState;
    private readonly IGameObjectService _gameObjects;
    private readonly Configuration _config;
    private readonly INpcDataService _npcData;
    private readonly IVoiceMessageQueue _queue;

    // Written from the frame thread (Test/Stop/Refresh) and the playback loop (CurrentMessageChanged).
    private readonly object _lock = new();
    private EchokrautVoice? _testingVoice;
    private VoiceMessage? _own;
    private bool _ownPlaying;

    public EchokrautVoice? TestingVoice { get { lock (_lock) return _testingVoice; } }
    public string? TestingKey { get { lock (_lock) return _testingVoice?.BackendVoice; } }
    public bool IsPlaying => _audioPlayback.IsPlaying;

    public event Action? TestStateChanged;

    public VoiceTestService(
        Echotools.Logging.Services.ILogService log,
        IVolumeService volumeService,
        IBackendService backend,
        IAudioPlaybackService audioPlayback,
        IClientState clientState,
        IGameObjectService gameObjects,
        Configuration config,
        INpcDataService npcData,
        IVoiceMessageQueue queue)
    {
        _log = log;
        _volumeService = volumeService;
        _backend = backend;
        _audioPlayback = audioPlayback;
        _clientState = clientState;
        _gameObjects = gameObjects;
        _config = config;
        _npcData = npcData;
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));

        _audioPlayback.CurrentMessageChanged += OnCurrentMessageChanged;
    }

    public bool IsTestingVoice(EchokrautVoice voice) => VoicePageView.IsPlayingThis(TestingKey, voice.BackendVoice);

    public void TestVoice(EchokrautVoice voice)
    {
        // Pre-check: if we've recently confirmed the backend is unreachable, abort fast.
        // Null cache (no recent check) is treated optimistically — a single test is cheap to fail.
        // Kick off an async refresh in the background so the next call has fresh info.
        if (_backend.CachedReachability == false)
        {
            _log.Warning(nameof(TestVoice),
                "Backend not reachable — voice test aborted. Check AllTalk connection.",
                new EKEventId(0, TextSource.AddonTalk));
            _ = _backend.IsBackendReachableAsync();
            return;
        }
        if (_backend.CachedReachability == null)
            _ = _backend.IsBackendReachableAsync();

        StopVoice();

        var _baseId = _log.Start(nameof(TestVoice), TextSource.AddonTalk);
        var eventId = new EKEventId(_baseId.Id, _baseId.TextSource);
        _log.Debug(nameof(TestVoice), $"Testing voice: {voice}", eventId);

        var volume = _volumeService.GetVoiceVolume(eventId) * voice.Volume;
        var speaker = new NpcMapData(ObjectKind.None)
        {
            Gender = voice.AllowedGenders.Count > 0 ? voice.AllowedGenders[0] : Genders.Male,
            Race = voice.AllowedRaces.Count > 0 ? voice.AllowedRaces[0] : NpcRaces.Hyur,
            Name = voice.VoiceName,
            Voices = _npcData.GetEchokrautVoices(),
            Voice = voice
        };

        var text = GetTestText();
        // Stamped after StopVoice: its queue clear bumps the epoch, and an older stamp is dropped as obsolete.
        var voiceMessage = new VoiceMessage
        {
            SpeakerObj = null,
            Source = TextSource.VoiceTest,
            Speaker = speaker,
            Text = text,
            OriginalText = text,
            Language = _clientState.ClientLanguage,
            EventId = eventId,
            SpeakerFollowObj = _gameObjects.LocalPlayer,
            Volume = volume,
            CancelEpoch = _queue.GetEpoch(TextSource.VoiceTest),
        };

        if (volume > 0)
        {
            lock (_lock)
            {
                _testingVoice = voice;
                _own = voiceMessage;
                _ownPlaying = false;
            }
            _backend.ProcessVoiceMessage(voiceMessage);
        }
        else
        {
            _log.Debug(nameof(TestVoice), "Skipping voice inference. Volume is 0", eventId);
            _log.End(nameof(TestVoice), eventId);
        }

        TestStateChanged?.Invoke();
    }

    public void StopVoice()
    {
        VoiceMessage? own;
        bool playing;
        lock (_lock)
        {
            own = _own;
            playing = _ownPlaying;
            Clear();
        }
        if (own == null) return;

        if (playing)
            _audioPlayback.StopPlaying(own);
        else
            _audioPlayback.ClearQueue(TextSource.VoiceTest);
        _log.End(nameof(StopVoice), own.EventId);
        TestStateChanged?.Invoke();
    }

    public void Refresh()
    {
        VoiceMessage? ended;
        lock (_lock)
        {
            if (_own == null) return;
            var state = OwnEntryState(_own);
            // A cancelled or obsolete sample that already plays keeps sounding; its end arrives as CurrentMessageChanged.
            var dropped = state == VoiceMessageState.Failed
                          || (!_ownPlaying && (state == VoiceMessageState.Cancelled || _queue.IsObsolete(_own)));
            if (!dropped) return;
            ended = _own;
            Clear();
        }
        _log.End(nameof(Refresh), ended.EventId);
        TestStateChanged?.Invoke();
    }

    private VoiceMessageState? OwnEntryState(VoiceMessage own)
    {
        foreach (var state in new[] { VoiceMessageState.Failed, VoiceMessageState.Cancelled })
            if (_queue.GetEntriesByState(state).Any(e => ReferenceEquals(e.Message, own)))
                return state;
        return null;
    }

    private void Clear()
    {
        _testingVoice = null;
        _own = null;
        _ownPlaying = false;
    }

    // Reported for Talk lines and samples when they start, null when a sample ends. Only one stream plays at a time,
    // so anything reported after the own sample started means it is over; before that it is an NPC line.
    private void OnCurrentMessageChanged(VoiceMessage? message)
    {
        lock (_lock)
        {
            if (_own == null) return;
            if (ReferenceEquals(message, _own))
            {
                _ownPlaying = true;
                return;
            }
            if (!_ownPlaying) return;
            Clear();
        }
        TestStateChanged?.Invoke();
    }

    private string GetTestText() => Constants.TestMessage(_clientState.ClientLanguage);
}
