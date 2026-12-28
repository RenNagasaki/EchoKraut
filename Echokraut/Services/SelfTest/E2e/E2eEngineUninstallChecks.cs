using System;
using System.Collections.Generic;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services.SelfTest.E2e.Stages;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// The judgements of the engine storage parts. <c>engine-storage-window</c>: what the window shows for the active engine.
/// <c>engine-uninstall</c> (plan 2026-12-07-engine-uninstall, T3): which engine may go, whether the wrapper's answer and
/// the reloaded list show it gone with the active engine untouched, and the refusal of the active engine afterwards.
/// <c>engine-reinstall</c>: the removed engine's row before and after it is switched on again.
/// <c>engine-storage-locked</c>: answer, list and window while files of the engine are in use.
/// Pure, unit-tested; the parts only collect the inputs.
/// </summary>
public static class E2eEngineUninstallChecks
{
    public const string StatusOk = "ok";
    public const string StatusPartial = "partial";
    public const string TrashPending = "trash_pending";
    public const string RenameFailed = "rename_failed";
    public const string ModelsRoot = "models";
    public const string RestartControl = "restart";
    public const string ActiveEngine = "active_engine";

    /// <summary>Why the part must not touch this install; null on the E2E config whose install root is the run's root.</summary>
    public static string? RootProblem(bool configIsE2e, AlltalkInstanceType instanceType, string? configRoot, string requestRoot)
    {
        if (!configIsE2e) return "Only on an E2E config (after reset), never on the real one.";
        if (instanceType != AlltalkInstanceType.Local) return $"EchokrauTTS is {instanceType}, not Local.";
        if (string.IsNullOrWhiteSpace(configRoot)
            || !string.Equals(E2eRootGuard.Normalize(configRoot), E2eRootGuard.Normalize(requestRoot), StringComparison.OrdinalIgnoreCase))
            return $"TtsInstallRoot {configRoot} is not the run's install root.";
        return null;
    }

    public static long Bytes(EchokrauTtsEngineRow row) => row.model_bytes + row.venv_bytes;

    /// <summary>
    /// The engine to remove: passed in this run, installed, not active, removable and taking space; the smallest one
    /// (ties by id). Null when none qualifies.
    /// </summary>
    public static EchokrauTtsEngineRow? Candidate(IReadOnlyCollection<string> passedEngines, EchokrauTtsEnginesResponse inventory) =>
        inventory.engines
            .Where(r => passedEngines.Contains(r.id, StringComparer.OrdinalIgnoreCase)
                        && r.installed && !r.active && r.removable && Bytes(r) > 0)
            .OrderBy(Bytes)
            .ThenBy(r => r.id, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>Why no engine qualifies, for the Skip detail.</summary>
    public static string NoCandidate(IReadOnlyCollection<string> passedEngines, EchokrauTtsEnginesResponse inventory)
    {
        var rows = inventory.engines.Where(r => passedEngines.Contains(r.id, StringComparer.OrdinalIgnoreCase))
            .Select(r => $"{r.id} (installed {r.installed}, active {r.active}, removable {r.removable}, {Bytes(r)} bytes)");
        return $"No installed, non-active, removable engine with bytes among the passed ones: {string.Join(", ", rows)}.";
    }

    /// <summary>The first engine passed in this run whose Remove button must be enabled; null when there is none.</summary>
    public static EchokrauTtsEngineRow? RemovableOther(IReadOnlyCollection<string> passedEngines, EchokrauTtsEnginesResponse inventory) =>
        inventory.engines.FirstOrDefault(r => passedEngines.Contains(r.id, StringComparer.OrdinalIgnoreCase) && r.removable && !r.active);

    /// <summary>Whether the window's Remove button of that engine is enabled; null when the window has no such row.</summary>
    public static bool? RowEnabled(IEnumerable<OwnedWindowControl> controls, string id) =>
        controls.FirstOrDefault(c => c.Name == OwnedWindowActions.EngineRowControl(id)) is { } control ? control.Value == 1 : null;

    /// <summary>
    /// What is wrong with the active engine's row while <paramref name="otherId"/> is removable: its Remove button must be
    /// dimmed and the window must say why (a cut label counts by its start); null when both hold.
    /// </summary>
    public static string? ActiveRowProblem(string activeId, string otherId, OwnedWindowState? window,
        IReadOnlyList<OwnedWindowControl> controls)
    {
        if (window is not { IsOpen: true }) return $"{OwnedWindowIds.EngineStorage} is not open";
        var problems = new List<string>();
        if (RowEnabled(controls, otherId) != true) problems.Add($"{otherId} is not removable any more, the list is not applied");
        if (RowEnabled(controls, activeId) is not { } enabled) problems.Add($"no row of the active engine {activeId}");
        else if (enabled) problems.Add($"Remove of the active engine {activeId} is enabled");
        var reason = EngineUninstallText.Refusal(ActiveEngine);
        if (!UiStage.ShowsSummary(window, reason)) problems.Add($"the window does not show '{reason}'");
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    /// <summary>After a click on the active engine's dimmed Remove: no popup and no request; null when so.</summary>
    public static string? ActiveRemoveProblem(string activeId, bool popupOpen, bool busy)
    {
        if (popupOpen) return $"Remove of the active engine {activeId} opened {OwnedWindowIds.EngineStorageConfirm}";
        return busy ? $"Remove of the active engine {activeId} started an uninstall" : null;
    }

    /// <summary>Why a reinstall of <paramref name="id"/> would show nothing; null while the list has it as not installed.</summary>
    public static string? NotRemovedReason(string id, EchokrauTtsEnginesResponse inventory) =>
        inventory.engines.FirstOrDefault(r => r.id == id) is { installed: false }
            ? null
            : $"{id}: nothing was removed, reinstall not shown.";

    /// <summary>After the switch to the removed engine its row must be installed and active; null when it is.</summary>
    public static string? ReinstalledProblem(string id, EchokrauTtsEnginesResponse inventory)
    {
        var row = inventory.engines.FirstOrDefault(r => r.id == id);
        if (row == null) return $"{id} missing from the engine list";
        return row is { installed: true, active: true } ? null : $"{id} after the reinstall: installed {row.installed}, active {row.active}";
    }

    public sealed record Verdict(IReadOnlyList<string> Problems, IReadOnlyList<string> Notes);

    /// <summary>
    /// The uninstall of <paramref name="id"/>: the wrapper's answer (<paramref name="result"/> or
    /// <paramref name="refusal"/>), the list reloaded after it and the active row as it was before.
    /// </summary>
    public static Verdict Judge(string id, EchokrauTtsUninstallResult? result, EngineStorageRefusal? refusal,
        EchokrauTtsEnginesResponse? after, EchokrauTtsEngineRow activeBefore)
    {
        var problems = new List<string>();
        var notes = new List<string>();
        if (refusal != null) problems.Add($"refused: {refusal.Reason}{(refusal.Message != null ? $" ({refusal.Message})" : "")}");
        if (result == null)
        {
            if (refusal == null) problems.Add("no answer from the wrapper");
            return new Verdict(problems, notes);
        }

        if (result.status == StatusPartial)
        {
            var reasons = result.left.Select(l => l.reason).Distinct(StringComparer.Ordinal).ToList();
            if (reasons.Count > 0 && reasons.All(r => r == TrashPending))
                notes.Add($"trash pending: {result.left.Sum(l => l.bytes)} bytes");
            else
                problems.Add($"partial, left: {string.Join(", ", reasons)}");
        }
        else if (result.status != StatusOk) problems.Add($"status '{result.status}'");
        if (result.freed_bytes <= 0) problems.Add($"freed_bytes {result.freed_bytes}");
        if (!result.markers.Any(m => m == $"engine-{id}" || m == $"engine-{id}.done"))
            problems.Add($"marker engine-{id} not among the removed ones ({string.Join(", ", result.markers)})");

        if (after == null) problems.Add("no engine list after the uninstall");
        else
        {
            var row = after.engines.FirstOrDefault(r => r.id == id);
            if (row == null) problems.Add($"{id} missing from the reloaded list");
            else if (row.installed || (Bytes(row) > 0 && row.removable))
                problems.Add($"{id} still installed {row.installed}, {Bytes(row)} bytes, removable {row.removable}");
            var active = after.engines.FirstOrDefault(r => r.id == activeBefore.id);
            if (active is not { installed: true, active: true })
                problems.Add($"active engine {activeBefore.id} changed (installed {active?.installed}, active {active?.active})");
        }
        return new Verdict(problems, notes);
    }

    /// <summary>
    /// The uninstall of <paramref name="id"/> while its model files are open: partial, the model folder not moved
    /// (<c>rename_failed</c>), nothing in the trash, the row not installed but removable again; null when so.
    /// </summary>
    public static string? HeldFilesProblem(string id, EchokrauTtsUninstallResult? result, EngineStorageRefusal? refusal,
        EchokrauTtsEnginesResponse? after)
    {
        if (AnswerProblem(result, refusal, RenameFailedModels(result) != null, "a rename_failed models entry") is { } answer) return answer;
        var row = after?.engines.FirstOrDefault(r => r.id == id);
        if (row is not { installed: false, removable: true })
            return $"{id} with files in use: installed {row?.installed}, removable {row?.removable}";
        return after!.trash_bytes == 0 ? null : $"{after.trash_bytes} bytes in the trash although the folder could not be moved";
    }

    /// <summary>The first target below the models folder that could not be moved.</summary>
    public static EchokrauTtsUninstallLeft? RenameFailedModels(EchokrauTtsUninstallResult? result) =>
        result?.left.FirstOrDefault(l => l is { reason: RenameFailed, root: ModelsRoot });

    /// <summary>The uninstall while a DLL of the folder is loaded: partial, only <c>trash_pending</c>, bytes in the trash.</summary>
    public static string? LoadedDllProblem(EchokrauTtsUninstallResult? result, EngineStorageRefusal? refusal,
        EchokrauTtsEnginesResponse? after)
    {
        var onlyPending = result is { left.Count: > 0 } && result.left.All(l => l.reason == TrashPending);
        if (AnswerProblem(result, refusal, onlyPending, $"only {TrashPending}") is { } answer) return answer;
        return after?.trash_bytes > 0 ? null : "the trash is empty although a DLL in it is loaded";
    }

    private static string? AnswerProblem(EchokrauTtsUninstallResult? result, EngineStorageRefusal? refusal, bool expected, string what)
    {
        if (result == null) return $"refused: {refusal?.Reason ?? "no answer"} {refusal?.Message}".TrimEnd();
        return result.status == StatusPartial && expected
            ? null
            : $"expected {StatusPartial} with {what}, got {result.status} ({string.Join(", ", result.left.Select(l => $"{l.root}/{l.path} {l.reason}"))})";
    }

    /// <summary>After the release and a restart: empty trash and nothing left of <paramref name="id"/>; null when so.</summary>
    public static string? ReleasedProblem(string id, EchokrauTtsEnginesResponse after)
    {
        if (after.trash_bytes != 0) return $"{after.trash_bytes} bytes still in the trash after the release and a restart";
        var row = after.engines.FirstOrDefault(r => r.id == id);
        return row is { installed: false, removable: false } && Bytes(row) == 0
            ? null
            : $"{id} after the release: installed {row?.installed}, removable {row?.removable}, {(row == null ? 0 : Bytes(row))} bytes";
    }

    /// <summary>
    /// The window must show <paramref name="shown"/> completely, not show <paramref name="hidden"/>, and offer
    /// "Restart EchokrauTTS" exactly when <paramref name="restart"/>; null when all hold.
    /// </summary>
    public static string? AdviceProblem(OwnedWindowState? window, IReadOnlyList<OwnedWindowControl> controls, string? shown,
        string? hidden, bool restart)
    {
        if (window is not { IsOpen: true }) return $"{OwnedWindowIds.EngineStorage} is not open";
        var problems = new List<string>();
        if (shown != null && !E2eUiChecks.ShowsWrapped(window.Texts.Where(t => t.InClip), shown))
            problems.Add(E2eUiChecks.ShowsWrapped(window.Texts, shown) ? $"'{shown}' is cut off" : $"the window does not show '{shown}'");
        if (hidden != null && E2eUiChecks.ShowsWrapped(window.Texts, hidden)) problems.Add($"the window shows '{hidden}'");
        var offered = controls.Any(c => c is { Name: RestartControl, Value: 1 });
        if (offered != restart) problems.Add(restart ? "restart not offered" : "restart offered");
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    /// <summary>
    /// The second request, for the active engine, must be sent and refused by the wrapper with <c>active_engine</c>;
    /// null when it was.
    /// </summary>
    public static string? ActiveRefusalProblem(string activeId, bool sent, EchokrauTtsUninstallResult? result, EngineStorageRefusal? refusal)
    {
        if (!sent) return $"uninstall of the active engine {activeId} was not sent";
        if (result != null) return $"the wrapper removed the active engine {activeId} (status {result.status})";
        return refusal?.Reason == ActiveEngine
            ? null
            : $"uninstall of the active engine {activeId}: expected {ActiveEngine}, got {refusal?.Reason ?? "no refusal"}";
    }

    /// <summary><c>/health</c> after both requests must still answer with the backend it had before; null when it does.</summary>
    public static string? HealthProblem(string? backendBefore, string? backendAfter) =>
        backendAfter == null
            ? "/health does not answer after the uninstall"
            : backendAfter == backendBefore ? null : $"/health backend {backendBefore} -> {backendAfter}";

    public static string Detail(string id, EchokrauTtsUninstallResult? result, IEnumerable<string> notes)
    {
        var text = $"{id}: freed {result?.freed_bytes ?? 0} bytes";
        var extra = notes.ToList();
        return extra.Count == 0 ? text : $"{text}; {string.Join("; ", extra)}";
    }
}
