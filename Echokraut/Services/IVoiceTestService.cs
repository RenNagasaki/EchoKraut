using System;
using Echokraut.DataClasses;

namespace Echokraut.Services;

public interface IVoiceTestService
{
    EchokrautVoice? TestingVoice { get; }

    /// <summary>Backend key of the voice whose sample is queued, generating or playing; null when none is.</summary>
    string? TestingKey { get; }

    bool IsPlaying { get; }
    bool IsTestingVoice(EchokrautVoice voice);
    void TestVoice(EchokrautVoice voice);

    /// <summary>Stops only the own sample (never an NPC line); a sample still queued or generating is never played.</summary>
    void StopVoice();

    /// <summary>Frame thread: ends the testing state when the own sample was dropped or failed without playing.</summary>
    void Refresh();

    /// <summary>Raised on any thread; handlers only mark state.</summary>
    event Action? TestStateChanged;
}
