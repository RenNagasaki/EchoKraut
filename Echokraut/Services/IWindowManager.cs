using System;
using Echokraut.DataClasses;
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
    void ToggleVoiceClipManager();
    void ToggleGameDataTools();
    /// <summary>The update popup after a new version: unseen entries, its button marks them seen.</summary>
    void ShowChangelogUpdate();
    /// <summary>Opens the NPC edit popup for <paramref name="npc"/>; a previous one is closed and disposed first.</summary>
    void OpenNpcEdit(NpcMapData npc, Action onEdited);
    void Draw();
}
