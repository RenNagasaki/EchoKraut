using Echokraut.DataClasses;
using Newtonsoft.Json;
using Xunit;

namespace Echokraut.Tests;

public class ConfigurationDeveloperModeTests
{
    private const string OldConfigJson = """
        {
          "$type": "Echokraut.DataClasses.Configuration, Echokraut",
          "Version": 0,
          "FirstTime": false,
          "Enabled": true,
          "AutoGenerateShareableAliases": true
        }
        """;

    // Same settings as Dalamud's plugin config loader (see MigrateFromConfigTests).
    private static Configuration Load(string json) =>
        JsonConvert.DeserializeObject<Configuration>(json, new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Auto })!;

    [Fact]
    public void NewConfiguration_HasDeveloperModeOff()
    {
        Assert.False(new Configuration().DeveloperMode);
    }

    [Fact]
    public void OldConfigWithoutTheField_LoadsWithDeveloperModeOff_AndKeepsItsOtherSettings()
    {
        var config = Load(OldConfigJson);

        Assert.Equal((false, false, true), (config.DeveloperMode, config.FirstTime, config.AutoGenerateShareableAliases));
    }

    [Fact]
    public void SavedDeveloperMode_SurvivesASaveAndLoad()
    {
        var saved = JsonConvert.SerializeObject(new Configuration { DeveloperMode = true },
            new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Objects });

        Assert.True(Load(saved).DeveloperMode);
    }
}
