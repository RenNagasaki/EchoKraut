using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Localization;

namespace Echokraut.Helper.Functional;

/// <summary>One engine row of the engine storage window, ready to show.</summary>
/// <param name="FreesBytes"><c>model_bytes + venv_bytes</c> of THIS row only.</param>
/// <param name="WhyNot">Why the row cannot be removed; empty when it can or nothing explains it.</param>
public sealed record EngineStorageRowView(
    string Id, string Name, string State, long FreesBytes, string Frees, bool CanRemove, string WhyNot);

/// <summary>
/// View logic of the engine storage window. Rows can count the same folder twice (both Qwen sizes name
/// <c>models/qwen</c>, an orphaned group venv sits in every row of its group), so nothing here adds
/// bytes across rows.
/// </summary>
public static class EngineStorageView
{
    /// <summary>First wrapper release with <c>GET /engines</c>; null until that release is tagged.</summary>
    internal const string? EngineStorageMinWrapperVersion = null;

    internal const string WindowTitle = "Engines and disk space";
    internal const string OpenButton = "Engines and disk space...";
    internal const string RemoveButton = "Remove";
    internal const string RefreshButton = "Refresh";
    internal const string RestartButton = "Restart EchokrauTTS";
    internal const string Removing = "Removing...";

    internal const string StateActive = "Active";
    internal const string StateInstalled = "Installed";
    internal const string StateLeftovers = "Leftovers";
    internal const string StateNotInstalled = "Not installed";
    internal const string FreesFormat = "Frees {0}";
    internal const string WhyNotManaged = "Not managed by the Echokraut installer";
    internal const string WhyBlockedFormat = "Protected folders would be touched: {0}";

    internal const string TrashFormat = "In the trash: {0}, freed when EchokrauTTS restarts.";
    internal const string StillInUse = "The restart did not empty the trash: a file in it is still in use by another program. Close that program, then stop and start EchokrauTTS.";

    internal const string HintLoading = "Loading engines...";
    internal const string HintNotRunning = "Start EchokrauTTS to see its engines.";
    internal const string HintUnsupportedFormat = "Removing engines needs EchokrauTTS {0} or newer.";
    internal const string HintUnsupportedNewer = "Removing engines needs a newer EchokrauTTS.";
    internal const string HintNotManaged = "This EchokrauTTS was not set up by the Echokraut installer, so its engines cannot be removed here.";
    internal const string HintFailedFormat = "Could not load the engines: {0}";

    internal static readonly string[] Keys =
    [
        WindowTitle, OpenButton, RemoveButton, RefreshButton, RestartButton, Removing,
        StateActive, StateInstalled, StateLeftovers, StateNotInstalled, FreesFormat, WhyNotManaged, WhyBlockedFormat,
        TrashFormat, StillInUse,
        HintLoading, HintNotRunning, HintUnsupportedFormat, HintUnsupportedNewer, HintNotManaged, HintFailedFormat,
    ];

    public static string DisplayName(EchokrauTtsEngineRow row) => string.IsNullOrWhiteSpace(row.name) ? row.id : row.name;

    public static EngineStorageRowView Row(EchokrauTtsEngineRow row, bool managed, bool busy, CultureInfo? culture = null)
    {
        var bytes = row.model_bytes + row.venv_bytes;
        var state = row.active ? StateActive
            : row.installed ? StateInstalled
            : bytes > 0 ? StateLeftovers
            : StateNotInstalled;
        return new EngineStorageRowView(
            row.id,
            DisplayName(row),
            Loc.S(state),
            bytes,
            bytes > 0 ? string.Format(Loc.S(FreesFormat), EngineStorageBytes.Format(bytes, culture)) : string.Empty,
            row.removable && !busy,
            WhyNot(row, managed));
    }

    public static IReadOnlyList<EngineStorageRowView> Rows(EchokrauTtsEnginesResponse inventory, bool busy,
        CultureInfo? culture = null)
        => inventory.engines.Select(r => Row(r, inventory.managed, busy, culture)).ToList();

    private static string WhyNot(EchokrauTtsEngineRow row, bool managed)
    {
        if (row.active) return EngineUninstallText.Refusal("active_engine");
        if (!string.IsNullOrWhiteSpace(row.problem)) return EngineUninstallText.Refusal(row.problem);
        if (!managed) return Loc.S(WhyNotManaged);
        if (row.blocked_by.Count > 0) return string.Format(Loc.S(WhyBlockedFormat), string.Join(", ", row.blocked_by));
        return string.Empty;
    }

    /// <summary>Empty when the trash is empty.</summary>
    public static string TrashLine(long trashBytes, CultureInfo? culture = null)
        => trashBytes > 0 ? string.Format(Loc.S(TrashFormat), EngineStorageBytes.Format(trashBytes, culture)) : string.Empty;

    /// <summary>
    /// Offer "Restart EchokrauTTS" after a partial uninstall or while the trash holds bytes. After a restart
    /// (<paramref name="trashBytesBeforeRestart"/> set) only a trash that changed counts: an unchanged one
    /// is held by another program, and offering the restart again would loop.
    /// </summary>
    public static bool ShowRestart(EchokrauTtsUninstallResult? lastResult, long trashBytes, long? trashBytesBeforeRestart)
    {
        if (trashBytesBeforeRestart is { } before) return trashBytes > 0 && trashBytes != before;
        return lastResult?.status == EngineUninstallText.StatusPartial || trashBytes > 0;
    }

    /// <summary>The "still in use by another program" text when a restart left the trash unchanged, else empty.</summary>
    public static string RestartHint(long trashBytes, long? trashBytesBeforeRestart)
        => trashBytesBeforeRestart is { } before && trashBytes > 0 && trashBytes == before ? Loc.S(StillInUse) : string.Empty;

    /// <summary>The window's status line per service state; empty when the rows speak for themselves.</summary>
    public static string StatusHint(EngineStorageState state, EngineStorageRefusal? refusal) => state switch
    {
        EngineStorageState.Loading => Loc.S(HintLoading),
        EngineStorageState.NotRunning => Loc.S(HintNotRunning),
        EngineStorageState.Unsupported => UnsupportedHint(EngineStorageMinWrapperVersion),
        EngineStorageState.NotManaged => Loc.S(HintNotManaged),
        EngineStorageState.Failed => string.Format(Loc.S(HintFailedFormat),
            refusal == null ? string.Empty : EngineUninstallText.Refusal(refusal)),
        _ => string.Empty,
    };

    internal static string UnsupportedHint(string? minWrapperVersion)
        => minWrapperVersion == null
            ? Loc.S(HintUnsupportedNewer)
            : string.Format(Loc.S(HintUnsupportedFormat), minWrapperVersion);
}
