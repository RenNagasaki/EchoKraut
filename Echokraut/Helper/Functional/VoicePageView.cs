using System;
using System.Collections.Generic;
using System.Linq;
using Echokraut.DataClasses;

namespace Echokraut.Helper.Functional;

/// <summary>
/// Rules of the Voices tab's voice page (level 2): the header, previous/next over a snapshot of voice keys (never
/// voice objects, they are replaced when the voice list is remapped), the race/gender summaries and the
/// "Play voice sample" button. Labels are English <c>Loc</c> keys.
/// </summary>
internal static class VoicePageView
{
    public const string PlaySampleLabel = "Play voice sample";
    public const string StopSampleLabel = "Stop";

    public static string HeaderText(EchokrautVoice voice, string narratorKey, string narratorText)
        => VoiceListView.Label(voice, narratorKey, narratorText);

    public static int IndexOf(IReadOnlyList<string> keys, string? key)
    {
        if (string.IsNullOrEmpty(key)) return -1;
        for (var i = 0; i < keys.Count; i++)
            if (string.Equals(keys[i], key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>The key <paramref name="delta"/> steps away, wrapping; the first key when the voice is not in the snapshot.</summary>
    public static string? NeighborKey(IReadOnlyList<string> keys, string? key, int delta)
        => WrapNavigation.Neighbor(keys, IndexOf(keys, key), delta);

    /// <summary>The current voice object for a key, null when the voice is gone.</summary>
    public static EchokrautVoice? Resolve(IEnumerable<EchokrautVoice> voices, string? key)
        => string.IsNullOrEmpty(key)
            ? null
            : voices.FirstOrDefault(v => string.Equals(v.BackendVoice, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>"All" is ticked when every race of the race list is allowed (an extra race outside it does not matter).</summary>
    public static bool AllRaces(EchokrautVoice voice) => Constants.RACELIST.All(voice.AllowedRaces.Contains);

    public static string GendersText(EchokrautVoice voice)
        => string.Join(",", Constants.GENDERLIST.Where(voice.AllowedGenders.Contains));

    public static string RacesText(EchokrautVoice voice)
        => string.Join(",", Constants.RACELIST.Where(voice.AllowedRaces.Contains));

    public static bool IsPlayingThis(string? testingKey, string? key)
        => !string.IsNullOrEmpty(testingKey) && !string.IsNullOrEmpty(key)
           && string.Equals(testingKey, key, StringComparison.OrdinalIgnoreCase);

    public static string SampleLabelKey(bool playingThis) => playingThis ? StopSampleLabel : PlaySampleLabel;

    public static bool CanPlaySample(bool liveGeneration, bool hasVoice) => liveGeneration && hasVoice;
}
