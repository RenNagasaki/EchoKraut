using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Services.SelfTest.E2e.Stages;

namespace Echokraut.Services.SelfTest.E2e;

/// <summary>The E2E stages in run order (plan › Stages; build step 2: preconditions, backup, reset, checks, chat-hook spike).</summary>
public static class E2eCatalog
{
    public static IReadOnlyList<E2eStage> Build(ServiceContainer c, Configuration config,
        IDalamudPluginInterface pluginInterface, IFramework framework, IClientState clientState,
        ICondition condition, IGameGui gameGui, IChatGui chatGui)
    {
        var gameObjects = c.GetService<IGameObjectService>();
        return new List<E2eStage>
        {
            new PreconditionsStage(new E2eGameProbe(framework, clientState, condition, gameGui, gameObjects),
                config, pluginInterface.IsDev, new E2eRootFileSystem()),
            new BackupStage(c.GetService<IEchokrauTtsInstanceService>(), c.GetService<IAlltalkInstanceService>(),
                config, pluginInterface.AssemblyLocation.FullName),
            new ResetStage(config, c.GetService<IDatabaseService>()),
            // The same check instances as /ektest and Dalamud's self-test window.
            new ChecksStage("checks", c.GetService<ISelfTestService>().Checks, [PreconditionsStage.StageId]),
            new ChatHookSpikeStage(chatGui, framework, gameObjects, config),
        };
    }
}
