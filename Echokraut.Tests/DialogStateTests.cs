using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Echokraut.Services;
using Xunit;

namespace Echokraut.Tests;

/// <summary>
/// Speaker tracking in <see cref="DialogState"/>. It is static state written from the async
/// speech pipeline and cleared from the addon lifecycle (framework thread), so the point of
/// these is the accessor contract and that concurrent use doesn't throw.
/// </summary>
/// <remarks>
/// The tests share process-wide static state, so they must not run concurrently with each
/// other. xUnit runs tests within a class sequentially, and no other test class touches
/// <see cref="DialogState"/> — keep it that way, or give this class its own collection.
/// </remarks>
public class DialogStateTests
{
    [Fact]
    public void MarkSpeakerResolved_MakesTheSpeakerKnown()
    {
        DialogState.ClearResolvedSpeakers();

        Assert.False(DialogState.WasSpeakerResolved(42));
        DialogState.MarkSpeakerResolved(42);
        Assert.True(DialogState.WasSpeakerResolved(42));
    }

    [Fact]
    public void MarkSpeakerResolved_IsIdempotent()
    {
        DialogState.ClearResolvedSpeakers();

        DialogState.MarkSpeakerResolved(7);
        DialogState.MarkSpeakerResolved(7);

        Assert.True(DialogState.WasSpeakerResolved(7));
    }

    [Fact]
    public void ClearResolvedSpeakers_ForgetsEveryone()
    {
        DialogState.ClearResolvedSpeakers();
        DialogState.MarkSpeakerResolved(1);
        DialogState.MarkSpeakerResolved(2);

        DialogState.ClearResolvedSpeakers();

        Assert.False(DialogState.WasSpeakerResolved(1));
        Assert.False(DialogState.WasSpeakerResolved(2));
    }

    [Fact]
    public async Task ConcurrentMarkAndClear_DoesNotThrow()
    {
        // The dialogue pipeline marks speakers from a thread-pool thread while the addon
        // lifecycle can clear on the framework thread. With the previous plain HashSet this
        // overlap could throw or corrupt the set.
        DialogState.ClearResolvedSpeakers();

        var work = new List<Task>();
        for (var i = 0; i < 8; i++)
        {
            var start = i * 500;
            work.Add(Task.Run(() =>
            {
                for (var id = start; id < start + 500; id++)
                {
                    DialogState.MarkSpeakerResolved(id);
                    DialogState.WasSpeakerResolved(id);
                }
            }));
        }
        work.Add(Task.Run(() =>
        {
            for (var i = 0; i < 50; i++) DialogState.ClearResolvedSpeakers();
        }));

        // The assertion is that this completes at all — no exception from any worker.
        await Task.WhenAll(work);
        Assert.True(work.All(t => t.IsCompletedSuccessfully));

        DialogState.ClearResolvedSpeakers();
    }
}
