namespace Echokraut.Tests;

/// <summary>
/// Resolves on-disk repo paths from the test runner's working directory. Walks up
/// from <see cref="AppContext.BaseDirectory"/> until it finds a parent containing
/// the well-known marker. Resilient to SDK changes that toggle TFM-subfolder
/// output (e.g. <c>bin/Debug/</c> vs. <c>bin/Debug/net10.0/</c>) — counting
/// <c>".."</c> segments by hand breaks every time that flips.
/// </summary>
internal static class TestPaths
{
    /// <summary>
    /// Path to <c>Echokraut/Resources/RemoteUrls.json</c> in the source tree.
    /// </summary>
    public static string RemoteUrlsJsonPath { get; } = ResolveRepoFile("Echokraut/Resources/RemoteUrls.json");

    /// <summary>
    /// Path to <c>Echokraut/Resources/Engines.json</c> in the source tree — the offline fallback for
    /// the wrapper's engine catalog.
    /// </summary>
    public static string EnginesJsonPath { get; } = ResolveRepoFile("Echokraut/Resources/Engines.json");

    /// <summary>
    /// Path to the source plugin manifest <c>Echokraut/Echokraut.json</c> that ships inside latest.zip.
    /// </summary>
    public static string PluginManifestPath { get; } = ResolveRepoFile("Echokraut/Echokraut.json");

    /// <summary>
    /// Root folder of the source tree. Never derive it from <c>[CallerFilePath]</c>: CI builds map that to <c>/_/</c>.
    /// </summary>
    public static string RepoRoot { get; } =
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ResolveRepoFile("Echokraut/Echokraut.csproj"))!, ".."));

    private static string ResolveRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
            dir = dir.Parent;
        }
        throw new FileNotFoundException(
            $"Could not locate '{relative}' by walking up from {AppContext.BaseDirectory}");
    }
}
