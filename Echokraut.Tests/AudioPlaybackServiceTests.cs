using System.Diagnostics;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Services.Queue;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>Runs the real BASS library on its "no sound" device; bass.dll exists for Windows only.</summary>
public sealed class AudioPlaybackServiceTests : IDisposable
{
    private const int NoSoundDevice = 0;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    private readonly string _saveFolder = Path.Combine(Path.GetTempPath(), $"ek-playback-{Guid.NewGuid():N}");
    private readonly VoiceMessageQueue _queue = new();
    private readonly Mock<ILogService> _log = new();
    private readonly Mock<IAudioFileService> _files = new();
    private readonly List<string> _savedTexts = new();
    private readonly List<int> _advancedFor = new();
    private readonly Mock<ILipSyncHelper> _lipSync = new();
    private Func<Stream, Task<bool>> _save = _ => Task.FromResult(true);

    public void Dispose()
    {
        _queue.Dispose();
        if (Directory.Exists(_saveFolder)) Directory.Delete(_saveFolder, true);
    }

    private AudioPlaybackService Create()
    {
        var config = new Configuration
        {
            SaveToLocal = true,
            LocalSaveLocation = _saveFolder,
            AutoAdvanceTextAfterSpeechCompleted = true,
        };
        _files.Setup(f => f.WriteStreamToFile(It.IsAny<EKEventId>(), It.IsAny<VoiceMessage>(), It.IsAny<Stream>(),
                It.IsAny<string>(), It.IsAny<bool>()))
            .Returns((EKEventId _, VoiceMessage message, Stream audio, string _, bool _) =>
            {
                lock (_savedTexts) _savedTexts.Add(message.Text);
                return _save(audio);
            });
        var framework = new Mock<IFramework>();
        framework.Setup(f => f.RunOnFrameworkThread(It.IsAny<Action>()))
            .Returns((Action action) => { action(); return Task.CompletedTask; });

        var service = new AudioPlaybackService(_queue, _log.Object, config, framework.Object,
            _lipSync.Object, _files.Object, new Mock<ILiveGenerationLogger>().Object,
            new Live3DAudioEngine(_log.Object, NoSoundDevice)) { InDialog = true };
        service.AutoAdvanceRequested += id => { lock (_advancedFor) _advancedFor.Add(id.Id); };
        return service;
    }

    private VoiceMessageEntry EnqueueReady(int eventId, string text, Stream audio)
    {
        _queue.Enqueue(new VoiceMessage
        {
            Text = text,
            Stream = audio,
            Source = TextSource.AddonTalk,
            EventId = new EKEventId(eventId, TextSource.AddonTalk),
            Speaker = new NpcMapData(Dalamud.Game.ClientState.Objects.Enums.ObjectKind.None) { Name = "Test" },
            IsLastInDialogue = true,
            Volume = 1f,
        });
        Assert.True(_queue.TryDequeuePendingGeneration(out var entry));
        _queue.MarkAsReadyToPlay(entry!.Id);
        return entry;
    }

    private static Stream Audio(int ms)
    {
        var pcm = new byte[24000 * 2 * ms / 1000];
        for (var i = 1; i < pcm.Length; i += 2) pcm[i] = 0x10;
        return new ReadAheadStream(new MemoryStream(pcm));
    }

    private static async Task WaitUntil(Func<bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < Deadline, $"Not within {Deadline.TotalSeconds:0} s: {what}");
            await Task.Delay(10);
        }
    }

    public static TheoryData<string> IncompleteStreams =>
        new() { "empty", "half a sample", "first read fails", "breaks at once", "breaks in the header", "breaks off",
                "goes silent after the WAV header", "goes silent" };

    private static Stream Incomplete(string kind) => kind switch
    {
        "empty" => new ReadAheadStream(new MemoryStream()),
        "half a sample" => new ReadAheadStream(new MemoryStream(new byte[1])),
        "first read fails" => new ReadAheadStream(new UnfinishedStream([], silent: false)),
        "breaks at once" => new UnfinishedStream([], silent: false, emptyFirst: true),
        "breaks in the header" => new ReadAheadStream(new UnfinishedStream("RIFF"u8.ToArray(), silent: false)),
        "breaks off" => new ReadAheadStream(new UnfinishedStream(Pcm, silent: false)),
        "goes silent after the WAV header" => Silent(WavHeader),
        _ => Silent(Pcm),
    };

    [WindowsTheory]
    [MemberData(nameof(IncompleteStreams))]
    public async Task LineWithIncompleteAudio_Fails_AndTheNextLinePlays(string kind)
    {
        using var service = Create();
        var incomplete = EnqueueReady(1, "incomplete", Incomplete(kind));
        var spoken = EnqueueReady(2, "spoken", Audio(300));

        await WaitUntil(() => incomplete.IsTerminal, "the incomplete line ends");
        await WaitUntil(() => spoken.IsTerminal, "the next line ends");
        await WaitUntil(() => { lock (_advancedFor) return _advancedFor.Count > 0; }, "the next line advances the dialogue");

        Assert.Equal(VoiceMessageState.Failed, incomplete.State);
        Assert.Equal(VoiceMessageState.Completed, spoken.State);
        Assert.Equal(new[] { "spoken" }, _savedTexts);
        Assert.Equal(new[] { 2 }, _advancedFor);
        Assert.Single(_log.Invocations, i => i.Method.Name == nameof(ILogService.Warning) && ((EKEventId)i.Arguments[2]).Id == 1);
        Assert.False(service.IsPlaying);
    }

    [WindowsTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveThatReadsAfterTheLineEnded_GetsTheWholeClip(bool streaming)
    {
        var lineEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saved = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _save = async audio =>
        {
            await lineEnded.Task;
            try
            {
                using var copy = new MemoryStream();
                audio.Position = 0;
                await audio.CopyToAsync(copy);
                saved.SetResult(copy.ToArray());
            }
            catch (Exception ex)
            {
                saved.SetException(ex);
            }
            return true;
        };
        using var service = Create();
        var inner = new MemoryStream(Pcm);
        EnqueueReady(1, "spoken", streaming ? new ReadAheadStream(inner) : inner);

        await WaitUntil(() => { lock (_advancedFor) return _advancedFor.Count > 0; }, "the line ends");
        lineEnded.SetResult();

        Assert.Equal(Pcm, await saved.Task.WaitAsync(Deadline));
        await WaitUntil(() => !inner.CanRead, "the audio is released after the save");
    }

    [WindowsFact]
    public async Task LineThatFailsAfterItsStart_IsStoppedAndReleased()
    {
        _lipSync.Setup(l => l.TryLipSync(It.IsAny<VoiceMessage>(), It.IsAny<Func<VoiceAudibility>>()))
            .Throws(new InvalidOperationException("no lips"));
        using var service = Create();
        var audio = new MemoryStream(new byte[24000 * 2 * 5]);

        var line = EnqueueReady(1, "spoken", audio);

        await WaitUntil(() => line.IsTerminal, "the line fails");
        Assert.Equal(VoiceMessageState.Failed, line.State);
        Assert.False(audio.CanRead);
    }

    [WindowsFact]
    public async Task Dispose_ReleasesTheLinesStillWaiting()
    {
        var service = Create();
        EnqueueReady(1, "playing", Audio(8000));
        await WaitUntil(() => service.IsPlaying, "the first line plays");
        var audio = new MemoryStream(Pcm);
        EnqueueReady(2, "waiting", audio);

        service.Dispose();

        Assert.False(audio.CanRead);
    }

    private static byte[] Pcm => Enumerable.Repeat((byte)0x10, 9600).ToArray();

    private static byte[] WavHeader =>
    [
        .. "RIFF"u8, 0xff, 0xff, 0xff, 0x7f, .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, 0xc0, 0x5d, 0, 0, 0x80, 0xbb, 0, 0, 2, 0, 16, 0,
        .. "data"u8, 0xff, 0xff, 0xff, 0x7f,
    ];

    private static Stream Silent(byte[] data) =>
        new ReadAheadStream(new SilenceLimitedStream(new UnfinishedStream(data, silent: true), TimeSpan.FromMilliseconds(300)));

    /// <summary>Delivers <paramref name="data"/>, then breaks off or stays silent until it is disposed.</summary>
    private sealed class UnfinishedStream(byte[] data, bool silent, bool emptyFirst = false) : MemoryStream
    {
        private readonly ManualResetEventSlim _disposed = new(false);
        private int _sent;
        private bool _emptyFirst = emptyFirst;

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_sent < data.Length)
            {
                var n = Math.Min(buffer.Length, data.Length - _sent);
                data.AsSpan(_sent, n).CopyTo(buffer);
                _sent += n;
                return n;
            }
            if (_emptyFirst)
            {
                _emptyFirst = false;
                return 0;
            }
            if (silent) _disposed.Wait();
            throw new IOException("The response ended prematurely.");
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            new(Task.Run(() => Read(buffer.Span), ct));

        protected override void Dispose(bool disposing)
        {
            _disposed.Set();
            base.Dispose(disposing);
        }
    }
}
