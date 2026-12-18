using Echotools.Logging.Services;
using Echokraut.DataClasses;
using Echotools.Logging.DataClasses;
using Echokraut.Helper.Functional;
using Echotools.Logging.Enums;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;

namespace Echokraut.Services;

/// <summary>
/// Manages the local AllTalk TTS process lifecycle (start, stop) of an existing install; new installs
/// are no longer offered (0.20.0.0, EchokrauTTS replaced AllTalk).
/// Fires OnInstanceReady when the backend is up so BackendService can connect.
/// </summary>
public class AlltalkInstanceService : IAlltalkInstanceService, IDisposable
{
    private readonly ILogService _log;
    private readonly Configuration _config;
    private readonly IRemoteUrlService _remoteUrls;
    private readonly IHostPlatformService _host;

    public event Action? OnInstanceReady;

    public bool InstanceRunning { get; private set; }
    public bool InstanceStarting { get; private set; }
    public bool InstanceStopping { get; private set; }
    public bool IsWindows => _host.IsWindows;
    public bool LocalHostingSupported => _host.LocalHostingSupported;

    private Task? _instanceThread;
    private Process? _instanceProcess;
    private volatile bool _instanceProcessIsRunning;

    public AlltalkInstanceService(ILogService log, Configuration config, IGoogleDriveSyncService googleDrive,
        IRemoteUrlService remoteUrls, IClientState clientState, IVoicePackService voicePack, IHostPlatformService host)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _remoteUrls = remoteUrls ?? throw new ArgumentNullException(nameof(remoteUrls));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        // Unused since the install was removed; the ctor stays as it is for ServiceBuilder and the E2E tests.
        ArgumentNullException.ThrowIfNull(googleDrive);
        ArgumentNullException.ThrowIfNull(clientState);
        ArgumentNullException.ThrowIfNull(voicePack);
    }

    /// <summary>Every status key this service shows on its own, for the translation test. Empty since
    /// the AllTalk install was removed (0.20.0.0); kept because the EchokrauTTS translation test spreads it.</summary>
    internal static readonly string[] StatusKeys = [];

    /// <summary>The most recent start thread, for tests to await (StopInstance forgets <c>_instanceThread</c>).</summary>
    internal Task? LastRun { get; private set; }

    public void StartInstance()
    {
        var eventId = new EKEventId(0, TextSource.Backend);
        if (!_host.LocalHostingSupported)
        {
            _log.Warning(nameof(StartInstance), $"Local hosting is not supported on {_host.Host}, not starting AllTalk.", eventId);
            return;
        }
        var (pathValid, _) = Windows.Native.NativeAlltalkBuilder.ValidateInstallPath(_config.TtsInstallRoot);
        if (!pathValid)
        {
            _log.Warning(nameof(StartInstance), "Install path is invalid, aborting.", eventId);
            return;
        }
        try
        {
            if (!(!_instanceProcessIsRunning && _instanceProcess == null && _instanceThread == null))
                StopInstance(eventId);

            _instanceThread = LastRun = Task.Run(() =>
            {
                try
                {
                    InstanceStarting = true;
                    _log.Info(nameof(StartInstance), "Starting alltalk instance process", eventId);

                    var localInstallerLocation = CheckAndDownloadLocalInstaller(eventId);

                    var processInfo = new ProcessStartInfo(localInstallerLocation)
                    {
                        UseShellExecute = true,
                        CreateNoWindow = false,
                        ArgumentList = { "start", _config.TtsInstallRoot, IsWindows.ToString() }
                    };

                    _instanceProcess = new Process { StartInfo = processInfo };
                    _instanceProcess.Start();
                    _instanceProcessIsRunning = true;

                    while (!File.Exists(Path.Join(Path.GetDirectoryName(localInstallerLocation), "Ready.txt")))
                        Thread.Sleep(2000);

                    InstanceStarting = false;
                    InstanceRunning = true;
                    _log.Info(nameof(StartInstance), "Instance ready", eventId);
                    OnInstanceReady?.Invoke();

                    _instanceProcess.WaitForExit();

                    _instanceProcessIsRunning = false;
                    InstanceStarting = false;
                    InstanceRunning = false;
                    _log.Info(nameof(StartInstance), "Instance stopped", eventId);
                }
                catch (Exception ex)
                {
                    StopInstance(eventId);
                    _log.Error(nameof(StartInstance), $"Error while running alltalk instance: {ex}", eventId);
                }
            });
        }
        catch (Exception ex)
        {
            _log.Error(nameof(StartInstance), $"Error while running alltalk instance: {ex}", eventId);
            StopInstance(eventId);
        }
    }

    public void StopInstance(EKEventId eventId)
    {
        try
        {
            if (_instanceThread != null)
            {
                _log.Info(nameof(StopInstance), "Stopping alltalk instance process", eventId);
                var readyFile = Path.Join(_config.TtsInstallRoot, "EchokrautLocalInstaller", "Ready.txt");
                if (File.Exists(readyFile))
                    File.Delete(readyFile);

                InstanceRunning = false;
                InstanceStarting = false;
                InstanceStopping = true;
                _instanceProcessIsRunning = false;

                if (_instanceProcess is { HasExited: false })
                    _instanceProcess.Kill(true);
                _instanceProcess?.Dispose();
                _instanceProcess = null;
                _instanceThread = null;
                InstanceStopping = false;
            }
        }
        catch (Exception ex)
        {
            _log.Error(nameof(StopInstance), $"Error while stopping alltalk instance: {ex}", eventId);
        }
    }

    private string CheckAndDownloadLocalInstaller(EKEventId eventId)
    {
        var exe = LocalInstallerProvisioner.Ensure(
            _config.TtsInstallRoot, _remoteUrls.Urls.InstallerUrl, _remoteUrls.Urls.InstallerVersion,
            _config.InstalledInstallerVersion, _log, eventId, out var downloadedVersion);
        if (downloadedVersion != null)
        {
            _config.InstalledInstallerVersion = downloadedVersion;
            _config.Save();
        }
        return exe;
    }

    public void Dispose()
    {
        StopInstance(new EKEventId(0, TextSource.Backend));
    }
}
