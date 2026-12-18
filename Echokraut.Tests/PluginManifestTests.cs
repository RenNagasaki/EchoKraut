using System.Text.Json;
using Xunit;

namespace Echokraut.Tests;

public class PluginManifestTests
{
    // Must equal RepoUrl of the Echokraut entry in the MyDalamudPlugins pluginmaster.json:
    // Dalamud pairs the installed plugin with its repo entry by InternalName + RepoUrl.
    private const string PluginMasterRepoUrl = "https://github.com/RenNagasaki/Echokraut";

    private static JsonElement LoadManifest()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(TestPaths.PluginManifestPath));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void RepoUrl_MatchesPluginMasterEntry()
    {
        var manifest = LoadManifest();

        Assert.True(manifest.TryGetProperty("RepoUrl", out var repoUrl), "Echokraut.json has no RepoUrl");
        Assert.Equal(PluginMasterRepoUrl, repoUrl.GetString());
    }

    [Fact]
    public void InternalName_IsEchokraut()
    {
        Assert.Equal("Echokraut", LoadManifest().GetProperty("InternalName").GetString());
    }
}
