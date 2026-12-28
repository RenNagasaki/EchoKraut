using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

/// <summary>
/// Localized texts of the engine uninstall: one per refusal reason and per <c>left[].reason</c> of the
/// wrapper contract, the result summary and the confirm dialog. Unknown reasons fall back to a generic
/// text that names the raw reason, so a newer wrapper's reason is never hidden.
/// </summary>
public static class EngineUninstallText
{
    internal const string Unauthorized = "EchokrauTTS refused the API key. Check the API key in the Backend tab.";
    internal const string NotLocal = "EchokrauTTS only accepts this from the same PC.";
    internal const string CrossOrigin = "EchokrauTTS refused the request because it looked like it came from a web page.";
    internal const string ConfirmMismatch = "EchokrauTTS refused the request: the confirmation did not match the engine.";
    internal const string JsonRequired = "EchokrauTTS refused the request format.";
    internal const string UnknownEngine = "EchokrauTTS does not know this engine.";
    internal const string WrapperTooOld = "This EchokrauTTS is too old to remove engines.";
    internal const string NotManaged = "This EchokrauTTS was not set up by the Echokraut installer, so it cannot remove engines.";
    internal const string UnsafeModelsDir = "The models folder is a drive root, a home folder or the EchokrauTTS folder itself, so nothing is removed there.";
    internal const string InvalidConfig = "An EchokrauTTS setting of this engine is invalid, so nothing is removed.";
    internal const string ActiveEngine = "The active engine cannot be removed. Switch to another engine first.";
    internal const string Busy = "EchokrauTTS is already removing an engine. Try again in a moment.";
    internal const string Unreachable = "EchokrauTTS could not be reached. Is it running?";
    internal const string Timeout = "EchokrauTTS did not answer in time and may still be working. Refresh in a moment.";
    internal const string GenericRefusalFormat = "EchokrauTTS refused the request ({0}).";

    internal const string RenameFailed = "could not be moved, a file in it is in use";
    internal const string TrashPending = "moved to the trash, freed when EchokrauTTS restarts";
    internal const string ForeignTrash = "kept: a trash folder not made by EchokrauTTS is in the way";
    internal const string MarkerFailed = "kept: an install marker could not be removed";
    internal const string OutsideModelsDir = "kept: outside the models folder";
    internal const string SharedRoot = "kept: a folder all engines share";
    internal const string ContainsShared = "kept: contains files other engines use";
    internal const string TrashFailed = "kept: the trash folder could not be created";
    internal const string GenericLeftFormat = "kept ({0})";

    internal const string ResultOkFormat = "{0} removed, {1} freed.";
    internal const string ResultPartialFormat = "{0} partly removed, {1} freed. Not everything could be removed:";
    internal const string DiskFormat = "Free space on {0}: {1} -> {2}";
    internal const string TrashPendingFormat = "{0} of it is freed when EchokrauTTS restarts.";

    internal const string CloseAndRemoveFormat = "A file is in use. Close the program that uses it, then remove {0} again.";

    internal const string ConfirmTitleFormat = "Remove {0}?";
    internal const string ConfirmFreesFormat = "This frees {0}.";
    internal const string ConfirmReinstall = "Switching back to it later downloads and installs it again on the next start.";

    internal const string StatusOk = "ok";
    internal const string StatusPartial = "partial";
    internal const string LeftTrashPending = "trash_pending";
    internal const string LeftRenameFailed = "rename_failed";
    private const string CacheRoot = "cache";

    private static readonly Dictionary<string, string> RefusalKeys = new()
    {
        [EngineStorageRefusal.Unauthorized] = Unauthorized,
        ["not_local"] = NotLocal,
        ["cross_origin"] = CrossOrigin,
        ["confirm_mismatch"] = ConfirmMismatch,
        ["json_required"] = JsonRequired,
        ["unknown_engine"] = UnknownEngine,
        [EngineStorageRefusal.WrapperTooOld] = WrapperTooOld,
        ["not_managed"] = NotManaged,
        ["unsafe_models_dir"] = UnsafeModelsDir,
        ["invalid_config"] = InvalidConfig,
        ["active_engine"] = ActiveEngine,
        ["busy"] = Busy,
        [EngineStorageRefusal.Unreachable] = Unreachable,
        [EngineStorageRefusal.Timeout] = Timeout,
    };

    private static readonly Dictionary<string, string> LeftKeys = new()
    {
        [LeftRenameFailed] = RenameFailed,
        [LeftTrashPending] = TrashPending,
        ["foreign_trash"] = ForeignTrash,
        ["marker_failed"] = MarkerFailed,
        ["outside_models_dir"] = OutsideModelsDir,
        ["shared_root"] = SharedRoot,
        ["contains_shared"] = ContainsShared,
        ["trash_failed"] = TrashFailed,
    };

    /// <summary>Every refusal reason code with its own text.</summary>
    internal static IEnumerable<string> RefusalReasons => RefusalKeys.Keys;

    /// <summary>Every <c>left[].reason</c> code with its own text.</summary>
    internal static IEnumerable<string> LeftReasons => LeftKeys.Keys;

    internal static readonly string[] Keys =
    [
        Unauthorized, NotLocal, CrossOrigin, ConfirmMismatch, JsonRequired, UnknownEngine, WrapperTooOld, NotManaged,
        UnsafeModelsDir, InvalidConfig, ActiveEngine, Busy, Unreachable, Timeout, GenericRefusalFormat,
        RenameFailed, TrashPending, ForeignTrash, MarkerFailed, OutsideModelsDir, SharedRoot, ContainsShared, TrashFailed,
        GenericLeftFormat, ResultOkFormat, ResultPartialFormat, DiskFormat, TrashPendingFormat, CloseAndRemoveFormat,
        ConfirmTitleFormat, ConfirmFreesFormat, ConfirmReinstall,
    ];

    public static string Refusal(string reason) =>
        RefusalKeys.TryGetValue(reason, out var key) ? Loc.S(key) : string.Format(Loc.S(GenericRefusalFormat), reason);

    public static string Refusal(EngineStorageRefusal refusal) => Refusal(refusal.Reason);

    /// <summary>"<c>path</c>: reason", with the OS error appended when the wrapper sent one.</summary>
    public static string Left(EchokrauTtsUninstallLeft entry)
    {
        var reason = LeftKeys.TryGetValue(entry.reason, out var key)
            ? Loc.S(key)
            : string.Format(Loc.S(GenericLeftFormat), entry.reason);
        var text = $"{entry.path}: {reason}";
        return string.IsNullOrWhiteSpace(entry.error) ? text : $"{text} ({entry.error})";
    }

    /// <summary>
    /// The summary line, free space per disk (only when the OS reported both values), the bytes still in the
    /// trash, what to do about a file in use, then one line per <c>left</c> entry.
    /// </summary>
    public static IReadOnlyList<string> ResultLines(EchokrauTtsUninstallResult result, string engineName,
        CultureInfo? culture = null)
    {
        var freed = EngineStorageBytes.Format(result.freed_bytes, culture);
        var lines = new List<string>
        {
            string.Format(Loc.S(result.status == StatusPartial ? ResultPartialFormat : ResultOkFormat), engineName, freed),
        };
        foreach (var disk in result.disk)
            if (disk is { free_before: { } before, free_after: { } after })
                lines.Add(string.Format(Loc.S(DiskFormat), disk.path,
                    EngineStorageBytes.Format(before, culture), EngineStorageBytes.Format(after, culture)));
        var pending = result.left.Where(l => l.reason == LeftTrashPending).Sum(l => l.bytes);
        if (pending > 0)
            lines.Add(string.Format(Loc.S(TrashPendingFormat), EngineStorageBytes.Format(pending, culture)));
        // An engine with only its response cache left is not removable, so asking for it would lead nowhere.
        if (result.left.Any(l => l.reason == LeftRenameFailed && l.root != CacheRoot))
            lines.Add(string.Format(Loc.S(CloseAndRemoveFormat), engineName));
        lines.AddRange(result.left.Select(Left));
        return lines;
    }

    /// <summary>Paragraphs of the confirm dialog; the bytes line is left out when the row frees nothing.</summary>
    public static IReadOnlyList<string> ConfirmParagraphs(string engineName, long freesBytes, CultureInfo? culture = null)
    {
        var paragraphs = new List<string> { string.Format(Loc.S(ConfirmTitleFormat), engineName) };
        if (freesBytes > 0)
            paragraphs.Add(string.Format(Loc.S(ConfirmFreesFormat), EngineStorageBytes.Format(freesBytes, culture)));
        paragraphs.Add(Loc.S(ConfirmReinstall));
        return paragraphs;
    }
}
