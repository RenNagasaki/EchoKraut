using System.Collections.Generic;
using System.Collections.ObjectModel;
using Dalamud.Game;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echokraut.Services;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

// The /ekdata chat line is asserted in German, which switches the global Loc language.
[Collection(LocOverrideCollection.Name)]
public class CommandServiceTests
{
    private readonly Dictionary<string, IReadOnlyCommandInfo> _registered = new();
    private readonly Mock<ICommandManager> _commandManager = new();
    private readonly Configuration _config = new() { FirstTime = false };
    private readonly Mock<IChatGui> _chat = new();
    private readonly List<string> _printed = new();

    public CommandServiceTests()
    {
        _commandManager
            .Setup(m => m.AddHandler(It.IsAny<string>(), It.IsAny<CommandInfo>()))
            .Callback<string, CommandInfo>((name, info) => _registered[name] = info)
            .Returns(true);
        _commandManager
            .Setup(m => m.RemoveHandler(It.IsAny<string>()))
            .Callback<string>(name => _registered.Remove(name))
            .Returns(true);
        _chat.Setup(c => c.Print(It.IsAny<XivChatEntry>()))
            .Callback((XivChatEntry e) => _printed.Add(e.Message.TextValue));
        _commandManager.Setup(m => m.Commands).Returns(() => new ReadOnlyDictionary<string, IReadOnlyCommandInfo>(_registered));
    }

    private CommandService Create() => new(_commandManager.Object, _chat.Object, Mock.Of<ILogService>(), _config);

    private void Run(string command) => ((CommandInfo)_registered[command]).Handler(command, "");

    [Theory]
    [InlineData("/ek", MainWindowOpener.CommandMain)]
    [InlineData("/echokraut", MainWindowOpener.CommandMain)]
    [InlineData("/ekconfig", MainWindowOpener.CommandConfig)]
    public void Command_AsksForTheMainWindowWithItsOpener(string command, MainWindowOpener expected)
    {
        var service = Create();
        var openers = new List<MainWindowOpener>();
        service.OpenMainRequested += openers.Add;

        Run(command);

        Assert.Equal(new[] { expected }, openers);
    }

    [Fact]
    public void OpenMainUi_DalamudMainButton_AsksForTheMainWindowAsCommandMain()
    {
        var service = Create();
        var openers = new List<MainWindowOpener>();
        service.OpenMainRequested += openers.Add;

        service.OpenMainUi();

        Assert.Equal(new[] { MainWindowOpener.CommandMain }, openers);
    }

    [Fact]
    public void OpenConfigUi_DalamudSettingsButton_AsksForTheMainWindowAsCommandConfig()
    {
        var service = Create();
        var openers = new List<MainWindowOpener>();
        service.OpenMainRequested += openers.Add;

        service.OpenConfigUi();

        Assert.Equal(new[] { MainWindowOpener.CommandConfig }, openers);
    }

    [Theory]
    [InlineData("/ek")]
    [InlineData("/echokraut")]
    [InlineData("/ekconfig")]
    public void MainWindowCommand_DuringFirstTimeSetup_OpensTheWizardInstead(string command)
    {
        _config.FirstTime = true;
        var service = Create();
        var wizard = 0;
        var main = 0;
        service.ToggleFirstTimeRequested += () => wizard++;
        service.OpenMainRequested += _ => main++;

        Run(command);

        Assert.Equal((1, 0), (wizard, main));
    }

    [Theory]
    [InlineData("/ek", "Opens the Echokraut window")]
    [InlineData("/echokraut", "Opens the Echokraut window (same as /ek)")]
    [InlineData("/ekconfig", "Opens the settings of the Echokraut window")]
    public void MainWindowCommand_HelpMessage_NamesTheMainWindow(string command, string expected)
    {
        Create();

        Assert.Equal(expected, _registered[command].HelpMessage);
    }

    [Fact]
    public void CommandKeys_ListTheAlias()
    {
        var service = Create();

        Assert.Contains("/echokraut", service.CommandKeys);
    }

    [Fact]
    public void Dispose_RemovesEveryRegisteredCommand()
    {
        var service = Create();

        service.Dispose();

        Assert.Empty(_registered);
    }

    [Fact]
    public void EkData_WithoutDeveloperMode_PrintsTheHintAndOpensNothing()
    {
        var service = Create();
        var opened = 0;
        service.ToggleGameDataToolsRequested += () => opened++;

        using (Loc.Override(ClientLanguage.German))
            Run("/ekdata");

        Assert.Equal(0, opened);
        Assert.Equal(new[] { "Echokraut: " + Loc.Translation(DeveloperModeView.GameDataToolsChatLine, ClientLanguage.German) }, _printed);
    }

    [Fact]
    public void EkData_WithDeveloperMode_OpensGameDataTools()
    {
        _config.DeveloperMode = true;
        var service = Create();
        var opened = 0;
        service.ToggleGameDataToolsRequested += () => opened++;

        Run("/ekdata");

        Assert.Equal(1, opened);
        Assert.Empty(_printed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EkData_DuringFirstTimeSetup_OpensTheWizard(bool dev)
    {
        _config.FirstTime = true;
        _config.DeveloperMode = dev;
        var service = Create();
        var wizard = 0;
        var tools = 0;
        service.ToggleFirstTimeRequested += () => wizard++;
        service.ToggleGameDataToolsRequested += () => tools++;

        Run("/ekdata");

        Assert.Equal((1, 0), (wizard, tools));
        Assert.Empty(_printed);
    }

    [Fact]
    public void EkData_HelpMessage_SaysDeveloperMode()
    {
        Create();

        Assert.Equal("Opens the Game Data Tools window (developer mode)", _registered["/ekdata"].HelpMessage);
    }
}
