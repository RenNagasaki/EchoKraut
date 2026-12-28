using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>After a line the NPC must be back in its own mode with a closed mouth; stuck in EmoteLoop it slides.</summary>
public class LipSyncHelperTests
{
    private const byte Normal = 1;
    private const byte EmoteLoop = 3;
    private const byte InPosition = 11;
    private const ushort Speak = 631;
    private static readonly IntPtr Address = 0x100;

    private readonly FakeActors _actors = new();
    private readonly LipSyncHelper _sut;

    public LipSyncHelperTests()
    {
        _actors.Add(Address, "Mytesyn", 1001, 5000, new LipSyncPose(Normal, 0, 0));
        _sut = new LipSyncHelper(new Mock<ILogService>().Object, InlineFramework.Create(), _actors);
    }

    private static VoiceMessage Line(string speaker = "Mytesyn", uint npcBaseId = 1001) => new()
    {
        Speaker = new NpcMapData(ObjectKind.EventNpc) { Name = speaker },
        NpcBaseId = npcBaseId,
        EventId = new EKEventId(1, Echotools.Logging.Enums.TextSource.AddonTalk),
    };

    private static IGameObject GameObjectWith(uint baseId)
    {
        var obj = new Mock<IGameObject>();
        obj.SetupGet(o => o.BaseId).Returns(() => InlineFramework.OnFrameworkThread(() => baseId));
        return obj.Object;
    }

    // First poll: the voice is heard. Second poll: act, then the line is over.
    private Task Speaks(VoiceMessage message, Action beforeEnd, VoiceAudibility last = VoiceAudibility.Ended)
    {
        int polls = 0;
        return _sut.TryLipSync(message, () =>
        {
            if (polls++ == 0) return VoiceAudibility.Audible;
            Assert.Equal(new LipSyncPose(EmoteLoop, 0, Speak), _actors.Pose(Address));
            beforeEnd();
            return last;
        });
    }

    [Fact]
    public async Task QueueClearsTheSpeaker_NameDiffersFromTheGame_NpcIsReset()
    {
        var message = Line("Upper Decks (12.0, 13.4)", npcBaseId: 0);
        message.SpeakerObj = GameObjectWith(1001);

        await Speaks(message, () => message.SpeakerObj = null);

        Assert.Equal(new LipSyncPose(Normal, 0, 0), _actors.Pose(Address));
    }

    [Fact]
    public async Task OwnCharacterWithoutNpcId_LipsMoveAndAreReset()
    {
        _actors.Remove(Address);
        _actors.Add(Address, "Own Character", 0, 8000, new LipSyncPose(Normal, 0, 0));
        var message = Line("Own Character", npcBaseId: 0);
        message.SpeakerObj = GameObjectWith(0);
        bool spoke = false;

        await Speaks(message, () => spoke = true);

        Assert.True(spoke);
        Assert.Equal(new LipSyncPose(Normal, 0, 0), _actors.Pose(Address));
    }

    [Fact]
    public async Task LineClickedAway_NpcIsReset()
    {
        var message = Line();

        await Speaks(message, () => _sut.TryStopLipSync(message), VoiceAudibility.Audible);

        Assert.Equal(new LipSyncPose(Normal, 0, 0), _actors.Pose(Address));
    }

    [Fact]
    public async Task NpcHiddenWhenTheLineEnds_NpcIsReset()
    {
        await Speaks(Line(), () => _actors.Hide(Address));

        Assert.Equal(new LipSyncPose(Normal, 0, 0), _actors.Pose(Address));
    }

    [Fact]
    public async Task SecondNpcOfTheSameNameAppears_OnlyTheAnimatedOneIsReset()
    {
        IntPtr copy = 0x50;
        var copyPose = new LipSyncPose(EmoteLoop, 4, 0);

        await Speaks(Line(), () => _actors.Add(copy, "Mytesyn", 1001, 6000, copyPose, first: true));

        Assert.Equal(new LipSyncPose(Normal, 0, 0), _actors.Pose(Address));
        Assert.Equal(copyPose, _actors.Pose(copy));
    }

    [Fact]
    public async Task AddressReusedByAnotherNpc_TheNewNpcIsLeftAlone()
    {
        var other = new LipSyncPose(EmoteLoop, 4, Speak);

        await Speaks(Line(), () =>
        {
            _actors.Remove(Address);
            _actors.Add(Address, "Mytesyn", 1001, 7000, other);
        });

        Assert.Equal(other, _actors.Pose(Address));
    }

    [Fact]
    public async Task GameChangedModeAndLipsMeanwhile_ItsValuesStay()
    {
        var game = new LipSyncPose(InPosition, 2, 634);

        await Speaks(Line(), () => _actors.SetPose(Address, game));

        Assert.Equal(game, _actors.Pose(Address));
    }

    [Fact]
    public async Task ModeParamOfTheNpcIsGivenBack()
    {
        _actors.SetPose(Address, new LipSyncPose(InPosition, 9, 0));

        await Speaks(Line(), () => { });

        Assert.Equal(new LipSyncPose(InPosition, 9, 0), _actors.Pose(Address));
    }

    [Fact]
    public async Task LineEndsBeforeItsVoice_LeftoverGameLipsKickIsDropped()
    {
        _actors.SetPose(Address, new LipSyncPose(Normal, 0, Speak));

        await _sut.TryLipSync(Line(), () => VoiceAudibility.Ended);

        Assert.Equal(new LipSyncPose(Normal, 0, 0), _actors.Pose(Address));
    }

    private sealed class FakeActors : ILipSyncActors
    {
        private readonly List<LipSyncCandidate> _candidates = [];
        private readonly Dictionary<IntPtr, LipSyncPose> _poses = [];

        public void Add(IntPtr address, string name, uint baseId, ulong objectId, LipSyncPose pose, bool first = false)
        {
            _candidates.Insert(first ? 0 : _candidates.Count, new LipSyncCandidate(address, name, baseId, true, true, objectId));
            _poses[address] = pose;
        }

        public void Remove(IntPtr address) => _candidates.RemoveAll(c => c.Address == address);

        public void Hide(IntPtr address)
        {
            int i = _candidates.FindIndex(c => c.Address == address);
            _candidates[i] = _candidates[i] with { IsVisible = false };
        }

        public LipSyncPose Pose(IntPtr address) => _poses[address];
        public void SetPose(IntPtr address, LipSyncPose pose) => _poses[address] = pose;

        public IEnumerable<LipSyncCandidate> Candidates() => InlineFramework.OnFrameworkThread(() => _candidates.ToList());
        public LipSyncPose ReadPose(IntPtr address) => InlineFramework.OnFrameworkThread(() => _poses[address]);
        public ushort ReadSlotTimeline(IntPtr address, uint slot) => InlineFramework.OnFrameworkThread(() => (ushort)0);
        public void SetMode(IntPtr address, byte mode, byte modeParam)
            => InlineFramework.OnFrameworkThread(() => _poses[address] = _poses[address] with { Mode = mode, ModeParam = modeParam });
        public void SetLipsOverride(IntPtr address, ushort timeline)
            => InlineFramework.OnFrameworkThread(() => _poses[address] = _poses[address] with { LipsOverride = timeline });
    }

    // Moq cannot set up the open generic RunOnFrameworkThread<T>.
    public class InlineFramework : DispatchProxy
    {
        [ThreadStatic] private static bool _onFrameworkThread;

        // Dalamud throws the same way when a game object is read from another thread.
        public static T OnFrameworkThread<T>(Func<T> access)
            => _onFrameworkThread ? access() : throw new InvalidOperationException("Not on main thread!");

        public static IFramework Create() => Create<IFramework, InlineFramework>();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(IFramework.RunOnFrameworkThread) || args![0] is not Delegate work)
                throw new NotSupportedException(method.Name);
            object? result;
            _onFrameworkThread = true;
            try { result = work.DynamicInvoke(); }
            finally { _onFrameworkThread = false; }
            return method.IsGenericMethod
                ? typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(method.GetGenericArguments()).Invoke(null, [result])
                : Task.CompletedTask;
        }
    }
}
