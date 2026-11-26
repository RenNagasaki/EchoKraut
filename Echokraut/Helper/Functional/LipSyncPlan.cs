using System;
using System.Collections.Generic;

namespace Echokraut.Helper.Functional;

public readonly record struct LipSyncCandidate(IntPtr Address, string Name, uint BaseId, bool IsCharacter, bool IsVisible);

public readonly record struct LipSyncBlocks(int FourSecond, int TwoSecond, int OneSecond);

public static class LipSyncPlan
{
    // Quests and cutscenes keep hidden copies of an NPC under the same name; animating one of
    // those leaves the visible NPC's mouth still. Idea from XivVoices (AGPL-3.0), commit a0bc6e7.
    public static IntPtr SelectTarget(IEnumerable<LipSyncCandidate> candidates, string? name, uint baseId)
    {
        IntPtr baseIdMatch = IntPtr.Zero;
        foreach (var c in candidates)
        {
            if (!c.IsCharacter || !c.IsVisible) continue;

            if (baseId != 0 && c.BaseId == baseId)
                baseIdMatch = c.Address;

            if (!string.IsNullOrEmpty(name) && c.Name == name)
                return c.Address;
        }
        return baseIdMatch;
    }

    public static double DurationSeconds(TimeSpan? audioDuration, string text, Func<string, double> estimate)
        => audioDuration is { TotalSeconds: > 0 } d ? d.TotalSeconds : estimate(text);

    public static LipSyncBlocks Blocks(double durationSeconds)
    {
        int whole = (int)Math.Floor(Math.Max(0, durationSeconds));
        return new LipSyncBlocks(whole / 4, whole % 4 / 2, whole % 2);
    }
}
