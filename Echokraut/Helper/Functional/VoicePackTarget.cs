using System.IO;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Enums;

namespace Echokraut.Helper.Functional;

/// <summary>
/// Where a manual voice pack download lands: the ACTIVE engine's voice folder when that engine runs locally (the
/// pack service wipes that folder first), otherwise <c>&lt;LocalSaveLocation&gt;/Voices/</c>.
/// </summary>
/// <param name="Root">Engine root to unpack into; null = the pack service's default (<c>LocalSaveLocation</c>).</param>
/// <param name="Subfolder">Folder under the root that receives the samples.</param>
public sealed record VoicePackTarget(string? Root, string Subfolder)
{
    public const string DefaultSubfolder = "Voices";

    /// <summary>True when the download replaces a local engine's voices.</summary>
    public bool IsEngineFolder => Root != null;

    /// <summary>The engine voice folder that gets replaced; null when the target is not one.</summary>
    public string? EngineFolder => Root == null ? null : Path.Combine(Root, Subfolder);

    public static VoicePackTarget For(Configuration config)
    {
        if (string.IsNullOrWhiteSpace(config.TtsInstallRoot)
            || config.ActiveInstanceType != AlltalkInstanceType.Local)
            return new VoicePackTarget(null, DefaultSubfolder);

        return config.BackendSelection == TTSBackends.EchokrauTTS
            ? new VoicePackTarget(TtsPaths.EchokrauTtsRoot(config.TtsInstallRoot), TtsPaths.EchokrauTtsSamplesFolder)
            : new VoicePackTarget(TtsPaths.AllTalkRoot(config.TtsInstallRoot), TtsPaths.AllTalkVoicesFolder);
    }

    /// <summary>Ask first only when the download would wipe voices that are already there.</summary>
    public static bool NeedsConfirm(VoicePackTarget target, bool folderHasFiles) =>
        target.IsEngineFolder && folderHasFiles;

    /// <summary>True when <paramref name="folder"/> exists and holds at least one file or folder.</summary>
    public static bool FolderHasFiles(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)
        && Directory.EnumerateFileSystemEntries(folder).Any();
}
