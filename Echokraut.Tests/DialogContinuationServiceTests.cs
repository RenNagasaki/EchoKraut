using System.Collections.Generic;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

public class DialogContinuationServiceTests
{
    private const string BoxA = "If we hurry, we might reach the camp";
    private const string BoxB = "before nightfall. Then we rest.";

    private readonly Configuration _config = new() { JoinSplitSentences = true };
    private readonly Mock<IGameObjectService> _gameObjects = new();
    private readonly Mock<IDialogSheetSource> _sheets = new();

    public DialogContinuationServiceTests()
    {
        _gameObjects.SetupGet(g => g.LocalPlayerName).Returns("Jon Doe");
        _gameObjects.SetupGet(g => g.LocalPlayerIsMale).Returns(true);
        Sheet(new SheetLine("", BoxA), new SheetLine("", BoxB));
    }

    private void Sheet(params SheetLine[] rows) =>
        _sheets.Setup(s => s.ReadDialogueSheets(ClientLanguage.English))
            .Returns(new List<IReadOnlyList<SheetLine>> { rows });

    private async Task<DialogContinuationService> Ready()
    {
        var service = new DialogContinuationService(_sheets.Object, _gameObjects.Object, _config, new Mock<ILogService>().Object);
        await service.Prepare(ClientLanguage.English);
        return service;
    }

    [Fact]
    public async Task SamplePair_NullUntilBuilt_ThenTheIndexSample()
    {
        var service = new DialogContinuationService(_sheets.Object, _gameObjects.Object, _config, new Mock<ILogService>().Object);
        Assert.Null(service.SamplePair(ClientLanguage.English));

        await service.Prepare(ClientLanguage.English);

        Assert.Equal(new ContinuationPair(BoxA, BoxB, "before nightfall."), service.SamplePair(ClientLanguage.English));
    }

    [Fact]
    public async Task JoinableBoxCount_NullUntilBuilt_ThenTheIndexSize()
    {
        var service = new DialogContinuationService(_sheets.Object, _gameObjects.Object, _config, new Mock<ILogService>().Object);
        Assert.Null(service.JoinableBoxCount(ClientLanguage.English));

        await service.Prepare(ClientLanguage.English);

        Assert.Equal(1, service.JoinableBoxCount(ClientLanguage.English));
    }

    [Fact]
    public async Task OpenBox_GetsTheRest_AndTheNextBoxLosesIt()
    {
        var service = await Ready();

        var a = service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.English);
        var b = service.Apply(BoxB, TextSource.AddonTalk, ClientLanguage.English);

        Assert.Equal("If we hurry, we might reach the camp before nightfall.", a.Text);
        Assert.Equal("before nightfall.", a.AppendedHead);
        Assert.Equal("Then we rest.", b.Text);
        Assert.True(b.StrippedHead);
    }

    [Fact]
    public async Task NextBoxIsSomethingElse_StaysWhole()
    {
        var service = await Ready();

        service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.English);
        var other = service.Apply("A completely different box.", TextSource.AddonTalk, ClientLanguage.English);

        Assert.Equal("A completely different box.", other.Text);
        Assert.False(other.Changed);
    }

    [Fact]
    public async Task OnlyOneBoxIsStripped()
    {
        var service = await Ready();

        service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.English);
        service.Apply("Unrelated box.", TextSource.AddonTalk, ClientLanguage.English);
        var later = service.Apply(BoxB, TextSource.AddonTalk, ClientLanguage.English);

        Assert.Equal(BoxB, later.Text);
    }

    [Fact]
    public async Task Disabled_PassesThroughAndForgetsThePendingStrip()
    {
        var service = await Ready();
        service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.English);
        _config.JoinSplitSentences = false;

        var b = service.Apply(BoxB, TextSource.AddonTalk, ClientLanguage.English);

        Assert.Equal(BoxB, b.Text);
        Assert.False(b.Changed);
    }

    [Fact]
    public async Task OtherSources_PassThrough()
    {
        var service = await Ready();

        var r = service.Apply(BoxA, TextSource.AddonBubble, ClientLanguage.English);

        Assert.Equal(BoxA, r.Text);
        Assert.False(r.Changed);
    }

    [Fact]
    public void IndexNotBuiltYet_PassesThrough()
    {
        var service = new DialogContinuationService(_sheets.Object, _gameObjects.Object, _config, new Mock<ILogService>().Object);
        // Block the background build so the first box surely arrives before it.
        var gate = new TaskCompletionSource();
        _sheets.Setup(s => s.ReadDialogueSheets(ClientLanguage.German)).Returns(() => { gate.Task.Wait(); return new List<IReadOnlyList<SheetLine>>(); });

        var r = service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.German);
        gate.SetResult();

        Assert.Equal(BoxA, r.Text);
    }

    [Fact]
    public async Task PlayerNamePlaceholders_MatchAndAreSubstituted()
    {
        Sheet(new SheetLine("", "Listen well, " + TalkTextHelper.PlaceholderFirstName + ", for I must tell you"),
              new SheetLine("", "about " + TalkTextHelper.PlaceholderFullName + "'s fate. More."));
        var service = await Ready();

        var a = service.Apply("Listen well, Jon, for I must tell you", TextSource.AddonTalk, ClientLanguage.English);

        Assert.Equal("Listen well, Jon, for I must tell you about Jon Doe's fate.", a.Text);
    }

    [Fact]
    public async Task PlayerNameUnknown_DoesNotAppendAPlaceholder()
    {
        Sheet(new SheetLine("", BoxA), new SheetLine("", "with " + TalkTextHelper.PlaceholderFullName + ". Go."));
        _gameObjects.SetupGet(g => g.LocalPlayerName).Returns("");
        var service = await Ready();

        var a = service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.English);

        Assert.Equal(BoxA, a.Text);
        Assert.Null(a.AppendedHead);
    }

    [Fact]
    public async Task WholeNextBoxIsTheRest_BecomesEmpty()
    {
        Sheet(new SheetLine("", BoxA), new SheetLine("", "before nightfall."));
        var service = await Ready();

        service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.English);
        var b = service.Apply("before nightfall.", TextSource.AddonTalk, ClientLanguage.English);

        Assert.Equal("", b.Text);
        Assert.True(b.StrippedHead);
    }

    [Fact]
    public async Task SheetSourceThrows_PassesThrough()
    {
        _sheets.Setup(s => s.ReadDialogueSheets(ClientLanguage.English)).Throws(new System.InvalidOperationException("boom"));
        var service = await Ready();

        Assert.Equal(BoxA, service.Apply(BoxA, TextSource.AddonTalk, ClientLanguage.English).Text);
    }
}
