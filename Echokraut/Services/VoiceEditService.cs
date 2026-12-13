using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;

namespace Echokraut.Services;

public sealed class VoiceEditService : IVoiceEditService
{
    public const int MaxNoteLength = 80;
    public const float MaxVolume = 2f;
    private const float VolumeTolerance = 0.001f;

    private readonly ILogService _log;
    private readonly INpcDataService _npcData;
    private readonly Configuration _config;

    public event Action<string>? VoiceChanged;

    public VoiceEditService(ILogService log, INpcDataService npcData, Configuration config)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _npcData = npcData ?? throw new ArgumentNullException(nameof(npcData));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public bool SetEnabled(string key, bool enabled)
        => Edit(key, v => v.IsEnabled = enabled, $"Enabled={enabled}");

    public bool SetVolume(string key, float volume)
    {
        var clamped = Math.Clamp(volume, 0f, MaxVolume);
        return Edit(key, v => v.Volume = clamped, $"Volume={clamped:0.00}");
    }

    public bool SetUseAsRandom(string key, bool useAsRandom)
        => Edit(key, v => v.UseAsRandom = useAsRandom, $"UseAsRandom={useAsRandom}");

    public bool SetBodyType(string key, BodyType bodyType, bool allowed)
        => bodyType switch
        {
            BodyType.Adult => Edit(key, v => v.IsAdultVoice = allowed, $"Adult={allowed}"),
            BodyType.Child => Edit(key, v => v.IsChildVoice = allowed, $"Child={allowed}"),
            BodyType.Elder => Edit(key, v => v.IsElderVoice = allowed, $"Elder={allowed}"),
            _ => false,
        };

    public bool SetNote(string key, string note)
    {
        var text = note ?? "";
        if (text.Length > MaxNoteLength) text = text[..MaxNoteLength];
        return Edit(key, v => v.Note = text, $"Note='{text}'");
    }

    public bool SetGenderAllowed(string key, Genders gender, bool allowed)
        => Edit(key, v => Toggle(v.AllowedGenders, gender, allowed), $"Gender {gender}={allowed}");

    public bool SetRaceAllowed(string key, NpcRaces race, bool allowed)
        => Edit(key, v => Toggle(v.AllowedRaces, race, allowed), $"Race {race}={allowed}");

    public bool SetAllRaces(string key, bool all)
        => Edit(key, v => v.AllowedRaces = all ? Constants.RACELIST.ToList() : new List<NpcRaces>(), $"AllRaces={all}");

    public bool ResetGenders(string key)
        => Edit(key, v => _npcData.ReSetVoiceGenders(v), "genders reset from the file name");

    public bool ResetRaces(string key)
        => Edit(key, v => _npcData.ReSetVoiceRaces(v), "races and body types reset from the file name");

    public bool SetNarrator(string key, bool narrator)
    {
        var voice = Resolve(key);
        if (voice == null) return false;

        var isNarrator = string.Equals(_config.NarratorVoice, voice.BackendVoice, StringComparison.OrdinalIgnoreCase);
        if (narrator == isNarrator) return false;

        _config.NarratorVoice = narrator ? voice.BackendVoice : string.Empty;
        _config.Save();
        _log.Info(nameof(SetNarrator), $"Updated voice {voice.BackendVoice}: Narrator={narrator}", new EKEventId(0, TextSource.None));
        VoiceChanged?.Invoke(voice.BackendVoice);
        return true;
    }

    private static void Toggle<T>(List<T> values, T value, bool allowed)
    {
        values.RemoveAll(v => EqualityComparer<T>.Default.Equals(v, value));
        if (allowed) values.Add(value);
    }

    private EchokrautVoice? Resolve(string key) => VoicePageView.Resolve(_npcData.GetEchokrautVoices(), key);

    private bool Edit(string key, Action<EchokrautVoice> change, string what, [CallerMemberName] string method = "")
    {
        var voice = Resolve(key);
        if (voice == null) return false;

        var before = VoiceState.Of(voice);
        change(voice);
        if (before.SameAs(VoiceState.Of(voice))) return false;

        _npcData.SaveVoice(voice);
        _npcData.RefreshSelectables(_npcData.GetEchokrautVoices());
        _log.Info(method, $"Updated voice {voice.BackendVoice}: {what}", new EKEventId(0, TextSource.None));
        VoiceChanged?.Invoke(voice.BackendVoice);
        return true;
    }

    private sealed record VoiceState(
        bool Enabled, bool Random, bool Adult, bool Child, bool Elder, float Volume, string Note,
        HashSet<Genders> Genders, HashSet<NpcRaces> Races)
    {
        public static VoiceState Of(EchokrautVoice v) => new(
            v.IsEnabled, v.UseAsRandom, v.IsAdultVoice, v.IsChildVoice, v.IsElderVoice, v.Volume, v.Note ?? "",
            v.AllowedGenders.ToHashSet(), v.AllowedRaces.ToHashSet());

        public bool SameAs(VoiceState other)
            => Enabled == other.Enabled && Random == other.Random && Adult == other.Adult && Child == other.Child
               && Elder == other.Elder && Math.Abs(Volume - other.Volume) <= VolumeTolerance
               && Note == other.Note && Genders.SetEquals(other.Genders) && Races.SetEquals(other.Races);
    }
}
