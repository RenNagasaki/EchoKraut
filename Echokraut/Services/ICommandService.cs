using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echotools.Logging.DataClasses;
using System;
using System.Collections.Generic;

namespace Echokraut.Services;

public interface ICommandService
{
    List<string> CommandKeys { get; }

    /// <summary>A command or Dalamud button asks for the main window; the window manager routes it (<see cref="MainWindowRoute"/>).</summary>
    event Action<MainWindowOpener>? OpenMainRequested;
    event Action? ToggleFirstTimeRequested;
    event Action? ToggleGameDataToolsRequested;
    event Action<EKEventId>? CancelAllRequested;
    /// <summary><c>/ektest</c> (false) or <c>/ektest all</c> (true = with the interactive checks).</summary>
    event Action<bool>? SelfTestRequested;

    /// <summary><c>/ek</c>, <c>/echokraut</c> and Dalamud's main UI button.</summary>
    void OpenMainUi();
    /// <summary><c>/ekconfig</c> and Dalamud's settings button.</summary>
    void OpenConfigUi();
    void ToggleFirstTimeUi();
    void ToggleGameDataToolsUi();
    void PrintText(string name, string text);
    void Dispose();
}
