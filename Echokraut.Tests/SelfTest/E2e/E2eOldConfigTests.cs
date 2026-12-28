using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Services.SelfTest.E2e;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>Against <c>Resources/Config-0.20.0.0.json</c>, the default config a build of tag 0.20.0.0 serialized with Dalamud's settings.</summary>
public class E2eOldConfigTests
{
    private static readonly JsonSerializerSettings DalamudSettings = new()
    {
        TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple,
        TypeNameHandling = TypeNameHandling.Objects,
    };

    private static string Fixture()
    {
        using var stream = typeof(E2eOldConfigTests).Assembly.GetManifestResourceStream("Echokraut.Tests.Resources.Config-0.20.0.0.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Current(Configuration? config = null) =>
        JsonConvert.SerializeObject(config ?? new Configuration(), Formatting.Indented, DalamudSettings);

    private static List<string> Fields(string json) =>
        JObject.Parse(json).Descendants().OfType<JProperty>().Select(p => p.Path).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void AddedSince0200_IsExactlyWhatTheOldConfigLacks()
    {
        Assert.Equal(E2eOldConfig.AddedSince0200.Order(StringComparer.Ordinal), Fields(Current()).Except(Fields(Fixture())));
    }

    [Fact]
    public void Reduce_GivesTheFieldsOf0200_NestedOnesIncluded()
    {
        Assert.Equal(Fields(Fixture()), Fields(E2eOldConfig.Reduce(Current())));
    }

    [Fact]
    public void ReducedConfig_LoadsWithDeveloperModeOff_AndKeepsRangeAndFolder()
    {
        var reduced = E2eOldConfig.Reduce(Current(new Configuration
        {
            DeveloperMode = true, Voice3DAudibleRange = 0.47f, LocalSaveLocation = @"E:\Töne",
        }));

        var loaded = JsonConvert.DeserializeObject<Configuration>(reduced, DalamudSettings)!;

        Assert.Equal((false, 0.47f, @"E:\Töne"), (loaded.DeveloperMode, loaded.Voice3DAudibleRange, loaded.LocalSaveLocation));
    }

    [Fact]
    public void Reduce_NotAnObject_Throws() => Assert.Throws<System.Text.Json.JsonException>(() => E2eOldConfig.Reduce("[]"));
}
