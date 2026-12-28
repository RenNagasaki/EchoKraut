using System;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Enums;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Parts <c>character-clips</c> and <c>character-volume</c> (<see cref="E2eCharacterClipsPart"/>): what must be there
/// before they run. Both bring and remove their own seed, so each can be selected alone.
/// </summary>
public sealed partial class UiStage
{
    internal const string CharacterClipsPartId = "character-clips";
    internal const string CharacterVolumePartId = "character-volume";

    // Not a field: EngineReadyWait is a static of another file of this class and may not be set yet.
    private static TimeSpan CharacterClipsBudget =>
        EngineReadyWait + E2eCharacterClipsPart.ClipsBudget + E2eCharacterClipsPart.VolumeBudget;

    private async Task<SelfTestResult> CharacterClipsAsync(E2eContext ctx, CancellationToken ct)
    {
        if (_characterClips == null) return SelfTestResult.Skip("No character clips seams wired.");
        if (!_config.HasLiveGeneration) return SelfTestResult.Skip("No live generation: no clip can be generated.");
        if (await EngineMissingAsync(ctx, ct).ConfigureAwait(false) is { } noEngine) return SelfTestResult.Skip(noEngine);
        return await OnCharacterSeedAsync(_characterClips, (part, voice) => part.ClipsAsync(ctx, _language(), voice, ct)).ConfigureAwait(false);
    }

    private async Task<SelfTestResult> CharacterVolumeAsync(E2eContext ctx, CancellationToken ct) =>
        _characterClips == null
            ? SelfTestResult.Skip("No character clips seams wired.")
            : await OnCharacterSeedAsync(_characterClips, (part, voice) => part.VolumeAsync(ctx, _language(), voice, ct)).ConfigureAwait(false);

    private Task<SelfTestResult> OnCharacterSeedAsync(E2eCharacterClipsSeams seams,
        Func<E2eCharacterClipsPart, string, Task<SelfTestResult>> run) =>
        _voiceKey() is { Length: > 0 } voice
            ? run(new E2eCharacterClipsPart(_ui, seams, _time, _poll), voice)
            : Task.FromResult(SelfTestResult.Fail("no enabled voice for the seeded characters."));

    /// <summary>Why no local EchokrauTTS engine runs, after waiting for it; null when it runs or another backend generates.</summary>
    private async Task<string?> EngineMissingAsync(E2eContext ctx, CancellationToken ct)
    {
        if (_config.BackendSelection != TTSBackends.EchokrauTTS || _config.ActiveInstanceType != AlltalkInstanceType.Local
            || _engine.InstanceRunning) return null;
        var why = _engineWait == null
            ? "not started"
            : await _engineWait.WaitForReadyAsync(ctx, "ui-character-clips", EngineReadyWait, ct).ConfigureAwait(false);
        return why == null ? null : $"The engine {_config.EchokrauTts.TtsBackendArg} is not running: {why}";
    }
}
