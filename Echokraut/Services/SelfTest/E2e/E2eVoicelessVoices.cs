using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Echokraut.DataClasses.Database;
using Echokraut.Helper.Functional;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>What <see cref="E2eVoicelessVoices.Restore"/> did.</summary>
/// <param name="Enabled">How many voices are enabled again.</param>
/// <param name="Problems">Voices that are gone or could not be enabled.</param>
public sealed record E2eVoicelessRestore(int Enabled, IReadOnlyList<string> Problems);

/// <summary>
/// Every voice of the E2E database disabled for the ui part <c>batch-voiceless</c>, and enabled again. The keys are in
/// <see cref="E2eState.Marks"/> before the first voice changes, so a restarted part or <c>CleanupStage</c> can put them
/// back after an unload. Only <c>IsEnabled</c> changes: a disabled voice never speaks, also as narrator. Not on the
/// frame thread: one database write per voice.
/// </summary>
public sealed class E2eVoicelessVoices(IDatabaseService db, INpcDataService npcData)
{
    internal const string Mark = "ui-voiceless-voices";

    /// <summary>Disables every enabled voice; returns how many. Keys of an earlier call that were never restored stay recorded.</summary>
    public int Mute(E2eContext ctx)
    {
        if (!ctx.State.ConfigIsE2e) throw new InvalidOperationException("voices are disabled only on an E2E config");
        var enabled = db.GetVoices().Where(v => v.IsEnabled).ToList();
        Record(ctx, Recorded(ctx).Union(enabled.Select(v => v.BackendVoice)).ToList());
        try
        {
            foreach (var voice in enabled) Write(voice, false);
        }
        finally
        {
            npcData.RefreshSelectables(npcData.GetEchokrautVoices());
        }
        return enabled.Count;
    }

    /// <summary>
    /// Enables the recorded voices and reads them back; null when none are recorded. A voice that stays disabled stays
    /// recorded for the next try.
    /// </summary>
    public E2eVoicelessRestore? Restore(E2eContext ctx)
    {
        if (!ctx.State.ConfigIsE2e || !ctx.State.Marks.ContainsKey(Mark)) return null;
        var keys = Recorded(ctx);
        var errors = new Dictionary<string, string>();
        foreach (var key in keys)
        {
            try
            {
                if (Find(key) is { IsEnabled: false } voice) Write(voice, true);
            }
            catch (Exception ex)
            {
                errors[key] = $" ({ex.GetBaseException().Message})";
            }
        }
        npcData.RefreshSelectables(npcData.GetEchokrautVoices());

        var problems = new List<string>();
        var left = new List<string>();
        foreach (var key in keys)
        {
            switch (Find(key))
            {
                case null:
                    problems.Add($"{key} is gone");
                    break;
                case { IsEnabled: false }:
                    problems.Add($"{key} is still disabled{errors.GetValueOrDefault(key)}");
                    left.Add(key);
                    break;
            }
        }
        Record(ctx, left);
        return new E2eVoicelessRestore(keys.Count - problems.Count, problems);
    }

    private VoiceEntity? Find(string key) => db.GetVoices().FirstOrDefault(v => v.BackendVoice == key);

    // GetVoices hands out the shared cache: the row is copied before it changes.
    private void Write(VoiceEntity cached, bool enabled)
    {
        var voice = VoiceEntityMapper.ToVoice(cached);
        voice.IsEnabled = enabled;
        db.UpsertVoice(VoiceEntityMapper.ToEntity(voice));
    }

    private static List<string> Recorded(E2eContext ctx) =>
        ctx.State.Marks.TryGetValue(Mark, out var json) ? JsonSerializer.Deserialize<List<string>>(json) ?? [] : [];

    private static void Record(E2eContext ctx, List<string> keys)
    {
        if (keys.Count == 0) ctx.State.Marks.Remove(Mark);
        else ctx.State.Marks[Mark] = JsonSerializer.Serialize(keys);
        ctx.Save();
    }
}
