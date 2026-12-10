using System;
using System.Threading.Tasks;
using Echokraut.DataClasses;

namespace Echokraut.Services;

/// <summary>
/// Engine list and uninstall of the LOCAL EchokrauTTS wrapper (<c>GET /engines</c>,
/// <c>POST /engines/{id}/uninstall</c>). Talks only to a wrapper this plugin started
/// (<see cref="IEchokrauTtsInstanceService.InstanceRunning"/>), always on
/// <see cref="IEchokrauTtsInstanceService.LocalApiBaseUrl"/>, never on <c>BaseUrl</c>.
/// Thread-safe: calls come from <c>Task.Run</c>, the window reads on the framework thread.
/// </summary>
public interface IEchokrauTtsEngineStorageService
{
    /// <summary>Raised after every change of the state below (a refresh = <c>Loading</c>, then its end state).
    /// Handlers run on the calling thread and must not touch UI nodes.</summary>
    event Action? Changed;

    EngineStorageState State { get; }

    /// <summary>The last loaded engine list; kept while a refresh runs or after a failed one, null before the first.</summary>
    EchokrauTtsEnginesResponse? Inventory { get; }

    /// <summary>Result of the last uninstall the wrapper answered with 2xx; cleared when a new uninstall starts.</summary>
    EchokrauTtsUninstallResult? LastResult { get; }

    /// <summary>Why the last request failed (uninstall or refresh); cleared when a new request starts.</summary>
    EngineStorageRefusal? LastRefusal { get; }

    /// <summary>True while an uninstall (including its follow-up refresh) runs.</summary>
    bool Busy { get; }

    /// <summary><see cref="EchokrauTtsEnginesResponse.trash_bytes"/> of the list loaded before the wrapper last
    /// became ready again; null when no restart happened since the last uninstall. Lets the view tell a
    /// restart that could not empty the trash (a file still in use) from one that did.</summary>
    long? TrashBytesBeforeRestart { get; }

    /// <summary>Asks <c>/health</c> for the <c>engines</c> feature, then loads <c>GET /engines</c>.
    /// Sends nothing while the local wrapper is not running.</summary>
    Task RefreshAsync();

    /// <summary>Removes engine <paramref name="id"/> and reloads the list afterwards, whatever the answer.
    /// False without a request while another uninstall runs, the wrapper is not running or the
    /// list is not <see cref="EngineStorageState.Loaded"/>.</summary>
    Task<bool> UninstallAsync(string id);
}
