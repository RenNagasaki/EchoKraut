namespace Echokraut.Services.SelfTest.E2e;

/// <summary>What the E2E run says about the host under the game (Windows, or macOS through Wine).</summary>
public static class E2eHost
{
    /// <summary>The live restore of both runners: the gaming PC over ssh and XIV on Mac from the macOS shell.</summary>
    public const string LiveRestoreHint = "tools/e2e/restore.sh --live or tools/e2e/mac/restore.sh --live";

    /// <summary>Why a local-only stage or part cannot run on <paramref name="host"/>; null where local hosting works.</summary>
    public static string? LocalHostingBlocker(IHostPlatformService host) =>
        host.LocalHostingSupported ? null : $"local hosting not supported on {host.Host}";
}
