using System.Diagnostics;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Enums;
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
            .Returns((EKEventId _, VoiceMessage message, Stream _, string _, bool _) =>
            {
                lock (_savedTexts) _savedTexts.Add(message.Text);
                return Task.FromResult(true);
            });
        var framework = new Mock<IFramework>();
        framework.Setup(f => f.RunOnFrameworkThread(It.IsAny<Action>()))
            .Returns((Action action) => { action(); return Task.CompletedTask; });

        var service = new AudioPlaybackService(_queue, _log.Object, config, framework.Object,
            new Mock<ILipSyncHelper>().Object, _files.Object, new Mock<ILiveGenerationLogger>().Object,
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
        return new ReadSeekableStream(new MemoryStream(pcm), 1 << 20);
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
        "empty" => new ReadSeekableStream(new MemoryStream(), 1024),
        "half a sample" => new ReadSeekableStream(new MemoryStream(new byte[1]), 1024),
        "first read fails" => new ReadSeekableStream(new UnfinishedStream([], silent: false), 1024),
        "breaks at once" => new UnfinishedStream([], silent: false, emptyFirst: true),
        "breaks in the header" => new ReadSeekableStream(new UnfinishedStream("RIFF"u8.ToArray(), silent: false), 1024),
        "breaks off" => new ReadSeekableStream(new UnfinishedStream(Pcm, silent: false), 1 << 20),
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

    private static byte[] Pcm => Enumerable.Repeat((byte)0x10, 9600).ToArray();

    private static byte[] WavHeader =>
    [
        .. "RIFF"u8, 0xff, 0xff, 0xff, 0x7f, .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, 0xc0, 0x5d, 0, 0, 0x80, 0xbb, 0, 0, 2, 0, 16, 0,
        .. "data"u8, 0xff, 0xff, 0xff, 0x7f,
    ];

    private static Stream Silent(byte[] data) =>
        new ReadSeekableStream(new SilenceLimitedStream(new UnfinishedStream(data, silent: true), TimeSpan.FromMilliseconds(300)), 1 << 20);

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
