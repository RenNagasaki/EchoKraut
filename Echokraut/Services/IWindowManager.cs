using System;

namespace Echokraut.Services;

public interface IWindowManager : IDisposable
{
    bool IsFirstTimeOpen { get; }
    bool IsChangelogOpen { get; }
    /// <summary>A developer operation runs (batch job, audio package, Game Data Tools job): developer mode must stay on.</summary>
    bool DevOperationRunning { get; }
    void ToggleConfig();
    void ToggleFirstTime();
    void ToggleVoiceClipManager();
    void ToggleGameDataTools();
    void ToggleChangelog();
    void Draw();
}
