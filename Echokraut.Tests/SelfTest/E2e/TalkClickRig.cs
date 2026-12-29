using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.DataClasses.Database;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Services.Queue;
using Echokraut.Services.SelfTest;
using Echokraut.Services.SelfTest.E2e;
using Echokraut.Services.SelfTest.E2e.Stages;
using Echokraut.Windows.Native;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>
/// An open dialogue with its toolbar, the main window and a mouse that does what a click at that point does in the game, over
/// a real database, npc service, queue and dialogue state. The developer opens the dialogue when the log asks for it and
/// closes it when the log asks for that. <see cref="OnClicked"/> and the switches break one rule each.
/// </summary>
internal sealed class TalkClickRig : IE2eMouse, IDisposable
{
    public const string RowA = "Echokraut Selftest Batch A";
    public const string Npc = "Tataru";
    public const uint NpcBaseId = 1234;
    public const string FirstText = "Welcome back.";
    public const string SecondText = "The house is in order.";
    public const string Original = "Voice One.wav";
    public const string Second = "Voice Two.wav";
    public const string Third = "Voice Three.wav";
    public const float OwnScale = 1.1f;
    public static readonly Vector2 OwnPosition = new(60, 40);

    /// <summary>Every wait passes at once: a timer moves the clock by its own due time.</summary>
    private sealed class PassingTime(TalkClickRig rig) : FakeTimeProvider(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero))
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            // The limit of the clip generation is a timer too; it must not pass while the clip is there at once.
            if (dueTime < TimeSpan.Zero || dueTime >= TalkClickStage.GenerationWait) return timer;
            Advance(dueTime);
            rig.Tick();
            return timer;
        }
    }

    private static readonly ProbeRect TalkArea = new(500, 700, 800, 200);
    private static readonly ProbeRect ToolbarArea = new(520, 860, 760, 40);
    private static readonly ProbeRect AutoBox = new(560, 868, 130, 24);
    private static readonly ProbeRect MuteBox = new(700, 868, 60, 24);
    private static readonly ProbeRect VoiceBox = new(780, 868, 185, 24);

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly HashSet<int> _saved = [];
    private readonly CancellationTokenSource _unload = new();
    private readonly FakeConfigWindow _window;
    private Action? _due;
    private bool _dropDownOpen;

    public readonly FakeWindows Windows = new();
    public readonly Configuration Config = new()
    {
        FirstTime = false,
        DeveloperMode = true,
        BackendSelection = TTSBackends.EchokrauTTS,
        AutoAdvanceTextAfterSpeechCompleted = true,
        CancelSpeechOnTextAdvance = false,
        ShowExtraOptionsInDialogue = false,
        EchokrauTts = { InstanceType = AlltalkInstanceType.Local, LocalInstall = true, TtsEngine = "xtts" },
    };
    public readonly DatabaseService Db;
    public readonly NpcDataService NpcData;
    public readonly VoiceMessageQueue Queue;
    public readonly DialogStateService Dialog = new();
    public readonly TimeProvider Time;
    public readonly E2eState State = E2eStateStoreTests.State();
    public readonly E2eContext Ctx;
    public readonly E2eUiDriver Ui;
    public readonly E2eTalkClickRestorer Restorer;
    public readonly E2eCharacterClipsSeed Seed;

    /// <summary>What the mouse was told to click, by the target it hit.</summary>
    public readonly List<string> Clicked = [];
    public readonly List<Vector2> Points = [];
    public readonly List<string> Log = [];
    public readonly List<OwnedWindowProbeKind> Probes = [];
    public readonly List<TimeSpan> PressedAt = [];

    public bool Visible;
    public string Text = "";
    public Func<bool> GenerationWorks = () => true;
    /// <summary>The developer opens a dialogue when asked; default the fitting one.</summary>
    public Action? OpensWhenAsked;
    public bool ClosesWhenAsked = true;
    /// <summary>Targets that take a click without doing anything.</summary>
    public readonly HashSet<string> Dead = [];
    /// <summary>Runs after a click did its work, with the target's name.</summary>
    public Action<string>? OnClicked;
    /// <summary>What the mouse answers instead of clicking; null = it clicks.</summary>
    public Func<string, E2eClickResult?> Answer = _ => null;
    /// <summary>The dialogue ends with the text it shows instead of having a next one.</summary>
    public bool LastBox;
    /// <summary>Auto-advance state seen at each read of the open dialogue after the log asked to close it.</summary>
    public readonly List<bool> AutoAdvanceWhileClosing = [];

    public TalkClickRig()
    {
        _connection.Open();
        var log = new Mock<ILogService>().Object;
        Db = new DatabaseService(log, new EchokrautDbContext(new DbContextOptionsBuilder<EchokrautDbContext>().UseSqlite(_connection).Options));
        var json = new Mock<IJsonDataService>();
        json.Setup(j => j.ModelGenderMap).Returns(new List<NpcGenderRaceMap>());
        NpcData = new NpcDataService(log, Db, json.Object);
        foreach (var voice in new[] { Original, Second, Third })
            Db.UpsertVoice(new VoiceEntity { BackendVoice = voice, VoiceName = voice, IsEnabled = true, IsDefault = true });
        Time = new PassingTime(this);
        Queue = new VoiceMessageQueue(Time);

        _window = new FakeConfigWindow(Windows, Config);
        _window.Characters.NpcSource = () => Db.GetAllCharacters().Select(c => c.Name).ToList();
        Windows[OwnedWindowIds.Config].Scale = OwnScale;
        Windows[OwnedWindowIds.Config].Position = OwnPosition;
        Windows[OwnedWindowIds.Config].Size = new Vector2(1000, 650);
        Windows[NativeConfigWindow.CharactersConfirmId].Texts = ["Delete 1 saved clips?", "Delete", "Cancel"];
        Windows.Windows[OwnedWindowIds.Talk] = new FakeWindows.Window
        {
            Steps = { [DropDownSteps.Close(DropDownNames.TalkVoice)] = () => _dropDownOpen = false },
        };
        Windows.Dialogue = Read;
        Windows.Service.ProbeRequested += OnProbe;

        var clips = new Mock<IVoiceClipManagerService>();
        clips.Setup(m => m.HasLocalAudio(It.IsAny<VoiceClipEntity>())).Returns((VoiceClipEntity c) => _saved.Contains(c.Id));
        clips.Setup(m => m.MissingClips(It.IsAny<IEnumerable<CharacterRow>>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IEnumerable<CharacterRow> rows, int? _, CancellationToken _) =>
                rows.SelectMany(r => Db.GetVoiceClipsForCharacter(r.CharacterId, 1000)).Where(c => !_saved.Contains(c.Id)).ToList());
        clips.Setup(m => m.GenerateForVoiceClip(It.IsAny<VoiceClipEntity>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((VoiceClipEntity c, CancellationToken _) =>
            {
                if (!GenerationWorks()) return VoiceClipGenerationResult.BackendFailed;
                _saved.Add(c.Id);
                return VoiceClipGenerationResult.Generated;
            });
        clips.Setup(m => m.DeleteAllSaved(It.IsAny<IEnumerable<VoiceClipEntity>>(), It.IsAny<Action<int, int>?>()))
            .Callback((IEnumerable<VoiceClipEntity> gone, Action<int, int>? _) => _saved.ExceptWith(gone.Select(c => c.Id)));

        State.ConfigIsE2e = true;
        State.Phase = E2ePhase.Stages;
        Ctx = new E2eContext(State, () => { }, OnProgress, unloading: _unload.Token);
        Ui = new E2eUiDriver(Windows.Service, a => { a(); return Task.CompletedTask; }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(200));
        Seed = new E2eCharacterClipsSeed(Db, NpcData, new Mock<IBackendService>().Object, clips.Object);
        Restorer = new E2eTalkClickRestorer(Ui, NpcData, Db);
        OpensWhenAsked = () => Open();
        Clips = clips.Object;
    }

    public IVoiceClipManagerService Clips { get; }

    public void Dispose()
    {
        _unload.Dispose();
        Db.Dispose();
        _connection.Dispose();
    }

    public TalkClickStage Stage(IHostPlatformService? host = null) => new(Config, Ui, this, Dialog, Queue, NpcData, Db, Seed, Clips, Restorer,
        host ?? TestHost.Windows, () => ClientLanguage.English, () => Original, Time);

    public Task<SelfTestResult> RunAsync(CancellationToken ct = default) => Stage().RunAsync(Ctx, ct);

    public string StoredVoice => Db.FindCharacter(Npc, Genders.Female, NpcRaces.Lalafell, (int)ClientLanguage.English)!.VoiceKey;
    public FakeWindows.Window Main => Windows[OwnedWindowIds.Config];
    public bool QuestionOpen => Windows[NativeConfigWindow.CharactersConfirmId].Open;
    public bool DropDownOpen => _dropDownOpen;
    public List<string> SeededNames => Db.GetAllCharacters().Select(c => c.Name).Where(n => n.StartsWith("Echokraut Selftest", StringComparison.Ordinal)).ToList();
    public int SavedClips => _saved.Count;

    public void Unload() => _unload.Cancel();

    /// <summary>The next line of the NPC: a box with that text and its line in the queue.</summary>
    public VoiceMessage Open(string text = FirstText, uint baseId = NpcBaseId, bool queued = true)
    {
        var speaker = NpcData.MappedNpcs.FirstOrDefault(n => n.Name == Npc);
        if (speaker == null)
        {
            speaker = new NpcMapData(ObjectKind.EventNpc)
            {
                Name = Npc, Gender = Genders.Female, Race = NpcRaces.Lalafell, Language = ClientLanguage.English, voice = Original,
            };
            NpcData.SaveCharacter(speaker);
            // The live pipeline stores the instance with the line; the mute is a flag on it.
            Db.GetOrCreateInstance(Db.FindCharacter(Npc, speaker.Gender, speaker.Race, (int)speaker.Language)!.Id, NpcBaseId);
        }
        Visible = true;
        Text = text;
        return Say(speaker, baseId, queued);
    }

    private VoiceMessage Say(NpcMapData speaker, uint baseId, bool queued = true)
    {
        var message = new VoiceMessage
        {
            Source = TextSource.AddonTalk, Speaker = speaker, Text = Text, OriginalText = Text, NpcBaseId = baseId, Language = ClientLanguage.English,
        };
        Dialog.CurrentVoiceMessage = message;
        if (queued) Queue.Enqueue(message);
        return message;
    }

    /// <summary>The next box; without one the dialogue closes.</summary>
    public void Advance()
    {
        Queue.CancelBySource(TextSource.AddonTalk);
        if (LastBox) Close();
        else Open(SecondText);
    }

    public void Close()
    {
        Visible = false;
        Dialog.CurrentVoiceMessage = null;
    }

    public void CompleteLines()
    {
        foreach (var state in Enum.GetValues<VoiceMessageState>())
            foreach (var entry in Queue.GetEntriesByState(state).ToList())
                Queue.MarkAsCompleted(entry.Id);
    }

    private void OnProgress(string text)
    {
        Log.Add(text);
        if (text == "talk-click: open an NPC dialogue with at least two boxes now") _due = OpensWhenAsked;
        if (text == "talk-click: close the dialogue now" && ClosesWhenAsked) _due = Close;
    }

    private void Tick()
    {
        var due = _due;
        _due = null;
        due?.Invoke();
    }

    private void OnProbe(OwnedWindowsProbe probe)
    {
        Probes.Add(probe.Kind);
        if (probe.Kind == OwnedWindowProbeKind.Dialogue && Visible && Log.Contains("talk-click: close the dialogue now"))
            AutoAdvanceWhileClosing.Add(Config.AutoAdvanceTextAfterSpeechCompleted);
        if (probe is { Kind: OwnedWindowProbeKind.DropDowns, WindowId: OwnedWindowIds.Talk })
            probe.DropDowns = new OwnedWindowDropDowns(OwnedWindowIds.Talk, [DropDownNames.TalkVoice], _dropDownOpen ? [DropDownNames.TalkVoice] : [], [], 0, 0, Visible);
    }

    private DialogVoiceDropdown.Model Voices => DialogVoiceDropdown.Build(Dialog.CurrentVoiceMessage!.Speaker, NpcData.GetEchokrautVoices());

    private TalkDialogueState Read()
    {
        if (!Visible) return TalkDialogueState.None;
        var row = Config.ShowExtraOptionsInDialogue;
        return new TalkDialogueState(true, Npc, Text, Windows.Screen, TalkArea, row ? ToolbarArea : null,
            row ? [new(TalkControls.AutoAdvance, AutoBox), new(TalkControls.Mute, MuteBox), new(TalkControls.Voice, VoiceBox)] : [],
            _dropDownOpen ? Voices.Labels.Select((l, i) => new TalkRect(l, new ProbeRect(780, 780 + i * 24, 185, 22))).ToList() : []);
    }

    // -- the mouse --

    public Task<E2eClickResult> ClickAsync(string addon, Vector2 gamePoint, Vector2 gameScreen, CancellationToken ct)
    {
        var (target, act) = HitTest(addon, gamePoint);
        PressedAt.Add(Time.GetUtcNow().TimeOfDay);
        if (Answer(target) is { } answer) return Task.FromResult(answer);
        Clicked.Add(target);
        Points.Add(gamePoint);
        if (!Dead.Contains(target)) act();
        OnClicked?.Invoke(target);
        return Task.FromResult(E2eClickResult.Clicked);
    }

    private (string Target, Action Act) HitTest(string addon, Vector2 point)
    {
        if (addon == NativeConfigWindow.CharactersConfirmId)
            return TextAt(addon, point) == "Cancel" ? ("cancel", () => Windows[addon].Open = false) : ("question", () => { });
        if (addon == OwnedWindowIds.Talk) return HitTalk(point);
        var text = TextAt(addon, point);
        var tab = Main.Items!().FirstOrDefault(t => t.ScreenY == 0 && t.Text == text);
        if (tab != null && point.Y < 20) return ($"tab {text}", () => Main.Steps[$"tab:{text!.ToLowerInvariant()}"]());
        return text switch
        {
            RowA => ("row", () => Main.Commands[OwnedWindowActions.EditCharacterPrefix](RowA)),
            "[+] Advanced" or "[-] Advanced" => ("advanced", () => Main.Guarded[NativeConfigWindow.CharacterAdvancedStep]()),
            "Delete saved" => ("delete", () => Windows[NativeConfigWindow.CharactersConfirmId].Open = _saved.Count > 0),
            null => ("window", () => { }),
            _ => ($"text {text}", () => { }),
        };
    }

    private string? TextAt(string window, Vector2 point) =>
        Windows.Service is var service && ReadWindow(service, window).Texts
            .FirstOrDefault(t => point.X >= t.Rect.X && point.X <= t.Rect.Right && Math.Abs(point.Y - t.Rect.Y) < 1) is { } text ? text.Text : null;

    private static OwnedWindowState ReadWindow(IOwnedWindowsService service, string window)
    {
        var probe = new OwnedWindowsProbe(OwnedWindowProbeKind.Snapshot);
        service.Probe(probe);
        return probe.Windows.Single(w => w.Id == window);
    }

    private (string Target, Action Act) HitTalk(Vector2 point)
    {
        static bool In(ProbeRect r, Vector2 p) => p.X >= r.X && p.X < r.Right && p.Y >= r.Y && p.Y < r.Bottom;
        if (Read().Options.FirstOrDefault(o => In(o.Rect, point)) is { } option)
            return ($"option {option.Name}", () => Pick(option.Name));
        if (In(AutoBox, point)) return ("auto-advance", () => Config.AutoAdvanceTextAfterSpeechCompleted ^= true);
        if (In(MuteBox, point)) return ("mute", ToggleMute);
        if (In(VoiceBox, point)) return ("voices", () => _dropDownOpen = !_dropDownOpen);
        if (In(ToolbarArea, point)) return ("toolbar", () => { });
        return _dropDownOpen ? ("beside", () => _dropDownOpen = false) : ("box", Advance);
    }

    private void Pick(string label)
    {
        var speaker = Dialog.CurrentVoiceMessage!.Speaker;
        speaker.voice = Voices.Voices[Voices.Labels.IndexOf(label)].BackendVoice;
        NpcData.SaveCharacter(speaker);
        _dropDownOpen = false;
        _due = Recreate;
    }

    private void ToggleMute()
    {
        if (!NpcData.IsDialogueMuted(NpcBaseId))
        {
            NpcData.MuteDialogue(NpcBaseId);
            return;
        }
        NpcData.UnmuteDialogue(NpcBaseId);
        _due = Recreate;
    }

    /// <summary>The line is created anew a frame later: the old one is cancelled, which raises the epoch.</summary>
    private void Recreate()
    {
        var speaker = Dialog.CurrentVoiceMessage!.Speaker;
        Queue.CancelBySource(TextSource.AddonTalk);
        Say(speaker, NpcBaseId);
    }
}
