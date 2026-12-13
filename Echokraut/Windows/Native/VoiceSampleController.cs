using System;
using System.Threading;
using Echokraut.Helper.Functional;
using Echokraut.Services;

namespace Echokraut.Windows.Native;

/// <summary>
/// State and actions of one "Play voice sample" button: which voice it plays (by backend key, read when needed),
/// its label and enable rule, and stopping its own sample when the page is left. No KamiToolKit, so it is tested
/// without a game.
/// </summary>
public sealed class VoiceSampleController : IDisposable
{
    private readonly IVoiceTestService _voiceTest;
    private readonly INpcDataService _npcData;
    private readonly Func<string?> _currentKey;
    private int _dirty;

    public VoiceSampleController(IVoiceTestService voiceTest, INpcDataService npcData, Func<string?> currentKey)
    {
        _voiceTest = voiceTest ?? throw new ArgumentNullException(nameof(voiceTest));
        _npcData = npcData ?? throw new ArgumentNullException(nameof(npcData));
        _currentKey = currentKey ?? throw new ArgumentNullException(nameof(currentKey));
        _voiceTest.TestStateChanged += OnTestStateChanged;
    }

    /// <summary>True once after the testing state changed; reading clears it (frame thread).</summary>
    public bool Dirty => Interlocked.Exchange(ref _dirty, 0) != 0;

    public string LabelKey => VoicePageView.SampleLabelKey(IsPlayingThis);

    public bool IsEnabled(bool liveGeneration)
        => VoicePageView.CanPlaySample(liveGeneration, !string.IsNullOrEmpty(_currentKey()));

    public void Click(bool liveGeneration)
    {
        if (IsPlayingThis)
        {
            _voiceTest.StopVoice();
            return;
        }
        if (!IsEnabled(liveGeneration)) return;
        if (VoicePageView.Resolve(_npcData.GetEchokrautVoices(), _currentKey()) is { } voice)
            _voiceTest.TestVoice(voice);
    }

    /// <summary>Stops the sample when it is this button's voice; another voice's sample keeps playing.</summary>
    public void StopIfOwn()
    {
        if (IsPlayingThis) _voiceTest.StopVoice();
    }

    /// <summary>Frame thread, once per update.</summary>
    public void Update() => _voiceTest.Refresh();

    public void Dispose() => _voiceTest.TestStateChanged -= OnTestStateChanged;

    private bool IsPlayingThis => VoicePageView.IsPlayingThis(_voiceTest.TestingKey, _currentKey());

    private void OnTestStateChanged() => Interlocked.Exchange(ref _dirty, 1);
}
