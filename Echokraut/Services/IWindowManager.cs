using System;
using Echokraut.Helper.Functional;

namespace Echokraut.Services;

public interface IWindowManager : IDisposable
{
    bool IsFirstTimeOpen { get; }
    bool IsChangelogOpen { get; }
    /// <summary>A developer operation runs (batch job, audio package, Game Data Tools job): developer mode must stay on.</summary>
    bool DevOperationRunning { get; }
    /// <summary>Opens, switches or closes the main window by <see cref="MainWindowRoute"/> for the opener's target tab.</summary>
    void OpenMain(MainWindowOpener opener);
    void ToggleFirstTime();
    void ToggleGameDataTools();
    /// <summary>The update popup after a new version: unseen entries, its button marks them seen.</summary>
    void ShowChangelogUpdate();
    /// <summary>
    /// Opens or switches the main window to the Characters tab (never closes it) and shows the target: the page of a
    /// mapped character, else the list with the filter reset (search = the speaker's name when there is one).
    /// Framework thread.
    /// </summary>
    void OpenCharacter(CharacterTarget target, MainWindowOpener opener);
    void Draw();
}
