using System.Collections.Generic;

namespace Echokraut.Windows.E2eUi;

/// <summary>
/// A window with inputs whose value must never leave it (an API key): the E2E snapshot collects no text below these
/// component root nodes, so the value cannot reach a probe, a report or a log. Framework thread only, like the snapshot.
/// </summary>
internal interface IE2eSecretRoots
{
    IReadOnlySet<nint> SecretRoots();
}

/// <summary>
/// How the snapshot walk carries the verbatim and secret marks: a node takes the marks of the node whose children,
/// component content or sibling chain reached it, plus its own when it is a root; a secret text is never collected.
/// </summary>
internal readonly record struct TextWalkFlags(bool Verbatim, bool Secret)
{
    public TextWalkFlags Enter(bool isVerbatimRoot, bool isSecretRoot) => new(Verbatim || isVerbatimRoot, Secret || isSecretRoot);
}

internal static class SecretTextFilter
{
    /// <summary>Adds the text unless it lies below a secret root; texts below a verbatim root are marked as such.</summary>
    public static void Add(List<Services.OwnedWindowText> texts, Services.OwnedWindowText item, TextWalkFlags flags)
    {
        if (flags.Secret) return;
        texts.Add(flags.Verbatim ? item with { Verbatim = true } : item);
    }
}
