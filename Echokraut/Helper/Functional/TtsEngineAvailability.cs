using System.Collections.Generic;
using System.Linq;
using Echokraut.DataClasses;

namespace Echokraut.Helper.Functional;

/// <summary>
/// Pure rules turning the published engine catalog into the entries the engine dropdown renders:
/// which sub-engines exist, which of them the locally installed wrapper can actually run, and how an
/// engine that needs a newer wrapper is labelled.
/// <para>Engines the installed wrapper is too old for are <b>listed anyway</b> — that is the whole
/// point: the user should see that a newer wrapper brings a third engine, instead of the option
/// silently not existing.</para>
/// </summary>
public static class TtsEngineAvailability
{
    /// <summary>
    /// Builds the dropdown entries.
    /// </summary>
    /// <param name="engines">Catalog entries, in publication order.</param>
    /// <param name="installedVersion">Recorded wrapper tag of the local install, may be empty/unknown.</param>
    /// <param name="localInstall">
    /// Whether a local wrapper install exists. Without one there is nothing to be too old — a Remote
    /// server's engine is fixed by its operator and a fresh install always gets the newest wrapper —
    /// so every engine is offered.
    /// </param>
    /// <param name="unavailableFormat">
    /// Localized <c>"{0} (from wrapper version {1})"</c> pattern for an engine that needs a newer
    /// wrapper. Passed in so this stays free of any UI/localization dependency.
    /// </param>
    /// <param name="selectedId">
    /// Currently configured engine id. If the catalog does not list it (a removed engine, or a
    /// catalog that failed to load), it is appended as an available entry — the dropdown must always
    /// be able to show what is actually configured.
    /// </param>
    public static IReadOnlyList<TtsEngineOption> Build(
        IReadOnlyList<TtsEngineInfo>? engines,
        string? installedVersion,
        bool localInstall,
        string unavailableFormat,
        string? selectedId = null)
    {
        var options = new List<TtsEngineOption>();

        foreach (var engine in engines ?? [])
        {
            if (string.IsNullOrWhiteSpace(engine.Id)) continue;
            if (options.Any(o => IdEquals(o.Id, engine.Id))) continue; // first entry wins

            var name = string.IsNullOrWhiteSpace(engine.Name) ? engine.Id : engine.Name;
            var available = !localInstall
                            || WrapperUpdatePolicy.IsAtLeast(installedVersion, engine.MinVersion);

            options.Add(available
                ? new TtsEngineOption(engine.Id, name, true, string.Empty)
                : new TtsEngineOption(engine.Id, string.Format(unavailableFormat, name, engine.MinVersion),
                                      false, engine.MinVersion));
        }

        if (!string.IsNullOrWhiteSpace(selectedId) && !options.Any(o => IdEquals(o.Id, selectedId)))
            options.Add(new TtsEngineOption(selectedId, selectedId, true, string.Empty));

        return options;
    }

    /// <summary>Label of the entry for <paramref name="id"/>, or the id itself when unlisted.</summary>
    public static string LabelFor(IReadOnlyList<TtsEngineOption> options, string? id)
        => options.FirstOrDefault(o => IdEquals(o.Id, id))?.Label ?? id ?? string.Empty;

    /// <summary>The entry a dropdown label maps back to, or null when the label is unknown.</summary>
    public static TtsEngineOption? FromLabel(IReadOnlyList<TtsEngineOption> options, string? label)
        => options.FirstOrDefault(o => string.Equals(o.Label, label, System.StringComparison.Ordinal));

    private static bool IdEquals(string? a, string? b)
        => string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase);
}
