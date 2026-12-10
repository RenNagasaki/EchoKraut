using System;
using System.Collections.Generic;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Enums;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// The judgements of part <c>engine-uninstall</c> (plan 2026-12-07-engine-uninstall, T3): which engine may go, whether
/// the wrapper's answer and the reloaded list show it gone with the active engine untouched, and the refusal of the
/// active engine afterwards. Pure, unit-tested; the part only collects the inputs.
/// </summary>
public static class E2eEngineUninstallChecks
{
    public const string StatusOk = "ok";
    public const string StatusPartial = "partial";
    public const string TrashPending = "trash_pending";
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
