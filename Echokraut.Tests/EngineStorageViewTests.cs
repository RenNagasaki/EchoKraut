using System.Globalization;
using System.Linq;
using System.Reflection;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class EngineStorageViewTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static EchokrauTtsEngineRow Row(string id, bool installed = true, bool active = false, long model = 0,
        long venv = 0, bool removable = false, string[]? blockedBy = null, string? problem = null, string? name = null)
        => new()
        {
            id = id, name = name ?? id.ToUpperInvariant(), installed = installed, active = active, model_bytes = model,
            venv_bytes = venv, removable = removable, blocked_by = [.. blockedBy ?? []], problem = problem,
        };

    [Fact]
    public void TwoQwenRowsSharingOneFolder_EachShowsItsOwnBytes_AndTheViewHasNoTotal()
    {
        var inventory = new EchokrauTtsEnginesResponse
        {
            managed = true,
            engines = [Row("qwen_0_6b", model: 3_221_225_472, removable: true), Row("qwen_1_7b", model: 3_221_225_472, removable: true)],
        };

        var rows = EngineStorageView.Rows(inventory, busy: false, Invariant);

        Assert.Equal(["Frees 3.0 GB", "Frees 3.0 GB"], rows.Select(r => r.Frees));
        Assert.All(rows, r => Assert.Equal(3_221_225_472L, r.FreesBytes));
        var members = typeof(EngineStorageView).GetMembers(BindingFlags.Public | BindingFlags.Static)
            .Concat(typeof(EngineStorageRowView).GetMembers(BindingFlags.Public | BindingFlags.Instance))
            .Select(m => m.Name);
        Assert.DoesNotContain(members, n => n.Contains("Total") || n.Contains("Sum"));
    }

    [Fact]
    public void FreesBytes_AreModelPlusVenvOfThatRow()
    {
        var row = EngineStorageView.Row(Row("f5", model: 1024, venv: 512, removable: true), managed: true, busy: false, Invariant);

        Assert.Equal(1536L, row.FreesBytes);
        Assert.Equal("Frees 1.5 KB", row.Frees);
    }

    [Fact]
    public void ActiveRow_CannotBeRemoved_AndSaysWhy()
    {
        var row = EngineStorageView.Row(Row("xtts", active: true, model: 10), managed: true, busy: false);

        Assert.False(row.CanRemove);
        Assert.Equal("Active", row.State);
        Assert.Equal(EngineUninstallText.Refusal("active_engine"), row.WhyNot);
        Assert.Equal(EngineUninstallText.ActiveEngine, row.WhyNot);
    }

    [Fact]
    public void BlockedRow_CannotBeRemoved_AndNamesThePathsVerbatim()
    {
        var row = EngineStorageView.Row(Row("qwen_1_7b", model: 10, blockedBy: ["qwen", ".venv-cuda"]), managed: true, busy: false);

        Assert.False(row.CanRemove);
        Assert.Equal("Protected folders would be touched: qwen, .venv-cuda", row.WhyNot);
    }

    [Theory]
    [InlineData("invalid_config", EngineUninstallText.InvalidConfig)]
    [InlineData("unsafe_models_dir", EngineUninstallText.UnsafeModelsDir)]
    public void ProblemRow_ShowsTheTextOfThatRefusalReason(string problem, string expected)
    {
        var row = EngineStorageView.Row(Row("qwen_1_7b", problem: problem, blockedBy: ["qwen"]), managed: true, busy: false);

        Assert.False(row.CanRemove);
        Assert.Equal(expected, row.WhyNot);
    }

    [Fact]
    public void NotManaged_ExplainsIt_BeforeTheBlockedPaths()
    {
        var row = EngineStorageView.Row(Row("f5", model: 10, blockedBy: ["qwen"]), managed: false, busy: false);

        Assert.Equal(EngineStorageView.WhyNotManaged, row.WhyNot);
    }

    [Fact]
    public void NotInstalledWithoutBytes_IsNotInstalled_WithoutFreesText()
    {
        var row = EngineStorageView.Row(Row("moss", installed: false), managed: true, busy: false);

        Assert.Equal("Not installed", row.State);
        Assert.Equal(string.Empty, row.Frees);
        Assert.False(row.CanRemove);
        Assert.Equal(string.Empty, row.WhyNot);
    }

    [Fact]
    public void NotInstalledWithBytes_IsLeftovers_AndRemovable()
    {
        var row = EngineStorageView.Row(Row("moss", installed: false, model: 1_048_576, removable: true), managed: true,
            busy: false, Invariant);

        Assert.Equal("Leftovers", row.State);
        Assert.Equal("Frees 1.0 MB", row.Frees);
        Assert.True(row.CanRemove);
    }

    [Fact]
    public void InstalledRemovable_WhileBusy_CannotBeRemoved()
    {
        var row = EngineStorageView.Row(Row("f5", model: 10, removable: true), managed: true, busy: true);

        Assert.Equal("Installed", row.State);
        Assert.False(row.CanRemove);
    }

    [Fact]
    public void DisplayName_FallsBackToTheId()
    {
        Assert.Equal("pocket", EngineStorageView.DisplayName(new EchokrauTtsEngineRow { id = "pocket", name = " " }));
        Assert.Equal("Pocket TTS", EngineStorageView.DisplayName(new EchokrauTtsEngineRow { id = "pocket", name = "Pocket TTS" }));
    }

    [Fact]
    public void TrashLine_OnlyWithBytes()
    {
        Assert.Equal(string.Empty, EngineStorageView.TrashLine(0));
        Assert.Equal("In the trash: 2.0 KB, freed when EchokrauTTS restarts.", EngineStorageView.TrashLine(2048, Invariant));
    }

    // A target that could not be moved never reached the trash: a restart frees nothing of it.
    [Theory]
    [InlineData(false, "rename_failed")]
    [InlineData(false, "foreign_trash", "marker_failed")]
    [InlineData(true, "trash_pending")]
    [InlineData(true, "rename_failed", "trash_pending")]
    public void ShowRestart_AfterAPartialResult_OnlyWithSomethingInTheTrash(bool expected, params string[] reasons)
        => Assert.Equal(expected, EngineStorageView.ShowRestart(new EchokrauTtsUninstallResult
        {
            status = "partial", left = reasons.Select(r => new EchokrauTtsUninstallLeft { path = "qwen", reason = r }).ToList(),
        }, 0, null));

    [Fact]
    public void ShowRestart_WithTrash()
        => Assert.True(EngineStorageView.ShowRestart(null, 10, null));

    [Fact]
    public void ShowRestart_OkResultAndEmptyTrash_IsFalse()
        => Assert.False(EngineStorageView.ShowRestart(new EchokrauTtsUninstallResult { status = "ok" }, 0, null));

    [Fact]
    public void RestartThatLeftTheTrashUnchanged_SaysInUse_AndDoesNotOfferItAgain()
    {
        var partial = new EchokrauTtsUninstallResult { status = "partial" };

        Assert.False(EngineStorageView.ShowRestart(partial, 4096, 4096));
        Assert.Equal(EngineStorageView.StillInUse, EngineStorageView.RestartHint(4096, 4096));
    }

    [Fact]
    public void RestartThatChangedTheTrash_OffersItWhileBytesRemain()
    {
        Assert.True(EngineStorageView.ShowRestart(null, 1024, 4096));
        Assert.Equal(string.Empty, EngineStorageView.RestartHint(1024, 4096));
        Assert.False(EngineStorageView.ShowRestart(new EchokrauTtsUninstallResult { status = "partial" }, 0, 4096));
        Assert.Equal(string.Empty, EngineStorageView.RestartHint(0, 0));
    }

    [Theory]
    [InlineData(EngineStorageState.Loading, EngineStorageView.HintLoading)]
    [InlineData(EngineStorageState.NotRunning, EngineStorageView.HintNotRunning)]
    [InlineData(EngineStorageState.NotManaged, EngineStorageView.HintNotManaged)]
    [InlineData(EngineStorageState.Unsupported, "Removing engines needs EchokrauTTS 0.0.4.0 or newer.")]
    [InlineData(EngineStorageState.Loaded, "")]
    [InlineData(EngineStorageState.Idle, "")]
    public void StatusHint_PerState(EngineStorageState state, string expected)
        => Assert.Equal(expected, EngineStorageView.StatusHint(state, null));

    [Fact]
    public void StatusHint_Failed_NamesTheRefusal()
        => Assert.Equal("Could not load the engines: " + EngineUninstallText.Timeout,
            EngineStorageView.StatusHint(EngineStorageState.Failed, new EngineStorageRefusal(EngineStorageRefusal.Timeout, null)));

    [Fact]
    public void AllKeys_AreTranslated() => LocAssert.Translated(EngineStorageView.Keys);
}
