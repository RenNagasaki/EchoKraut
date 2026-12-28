using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Echokraut.DataClasses;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>
/// The plugin config as version 0.20.0.0 stored it, rebuilt from a current one (part <c>ui:update-config</c>).
/// <c>E2eOldConfigTests</c> compares <see cref="AddedSince0200"/> with a config a build of tag 0.20.0.0 wrote.
/// </summary>
public static class E2eOldConfig
{
    /// <summary>Top-level fields of <see cref="Configuration"/> that 0.20.0.0 did not know.</summary>
    public static readonly IReadOnlyList<string> AddedSince0200 = [nameof(Configuration.DeveloperMode)];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The config JSON without the fields added since 0.20.0.0; everything else, <c>$type</c> included, stays.</summary>
    public static string Reduce(string configJson)
    {
        var config = JsonNode.Parse(configJson) as JsonObject ?? throw new JsonException("The config is not a JSON object.");
        foreach (var field in AddedSince0200) config.Remove(field);
        return config.ToJsonString(Indented);
    }
}
