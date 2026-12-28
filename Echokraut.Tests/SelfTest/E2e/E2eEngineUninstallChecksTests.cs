using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Services;
using Echokraut.Services.SelfTest.E2e;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public class E2eEngineUninstallChecksTests
{
    private static EchokrauTtsEngineRow Row(string id, long model, long venv = 0, bool installed = true, bool active = false,
        bool removable = true) =>
        new() { id = id, installed = installed, active = active, model_bytes = model, venv_bytes = venv, removable = removable };

    private static EchokrauTtsEnginesResponse List(params EchokrauTtsEngineRow[] rows) =>
        new() { managed = true, active = rows.FirstOrDefault(r => r.active)?.id, engines = rows.ToList() };

    private static readonly EchokrauTtsEngineRow ActiveXtts = Row("xtts", 100, 200, active: true, removable: false);

    private static EchokrauTtsEnginesResponse After(EchokrauTtsEngineRow? removed = null, EchokrauTtsEngineRow? active = null) =>
        List(active ?? Row("xtts", 100, 200, active: true, removable: false), removed ?? Row("f5", 0, installed: false));

    private static EchokrauTtsUninstallResult Ok(long freed = 1_000, params string[] markers) => new()
    {
        engine = "f5",
        status = "ok",
        freed_bytes = freed,
        markers = markers.Length == 0 ? ["engine-f5.done"] : markers.ToList(),
    };

    private static EchokrauTtsUninstallLeft Left(string reason, long bytes = 0) => new() { path = "f5", reason = reason, bytes = bytes };

    // ── Judge ──

    [Fact]
    public void Judge_OkRowNotInstalledMarkerListed_HasNoProblem()
    {
        var verdict = E2eEngineUninstallChecks.Judge("f5", Ok(), null, After(), ActiveXtts);

        Assert.Empty(verdict.Problems);
        Assert.Empty(verdict.Notes);
    }

    [Fact]
    public void Judge_MarkerWithoutTheDoneSuffix_CountsToo()
    {
        Assert.Empty(E2eEngineUninstallChecks.Judge("f5", Ok(markers: "engine-f5"), null, After(), ActiveXtts).Problems);
    }

    [Fact]
    public void Judge_PartialWithOnlyTrashPending_PassesWithANote()
    {
        var result = Ok();
        result.status = "partial";
        result.left = [Left("trash_pending", 40), Left("trash_pending", 2)];

        var verdict = E2eEngineUninstallChecks.Judge("f5", result, null, After(), ActiveXtts);

        Assert.Empty(verdict.Problems);
        Assert.Equal(new[] { "trash pending: 42 bytes" }, verdict.Notes);
    }

    [Fact]
    public void Judge_PartialWithRenameFailed_FailsNamingIt()
    {
        var result = Ok();
        result.status = "partial";
        result.left = [Left("trash_pending"), Left("rename_failed", 10)];

        var verdict = E2eEngineUninstallChecks.Judge("f5", result, null, After(), ActiveXtts);

        Assert.Equal(new[] { "partial, left: trash_pending, rename_failed" }, verdict.Problems);
    }

    [Fact]
    public void Judge_NothingFreed_Fails()
    {
        Assert.Equal(new[] { "freed_bytes 0" }, E2eEngineUninstallChecks.Judge("f5", Ok(freed: 0), null, After(), ActiveXtts).Problems);
    }

    [Fact]
    public void Judge_EngineMarkerMissing_Fails()
    {
        // A marker of a longer id with the same start is not this engine's.
        var verdict = E2eEngineUninstallChecks.Judge("f5", Ok(markers: ["model-f5-de.done", "engine-f5-fast.done"]), null, After(), ActiveXtts);

        Assert.Equal(new[] { "marker engine-f5 not among the removed ones (model-f5-de.done, engine-f5-fast.done)" }, verdict.Problems);
    }

    [Fact]
    public void Judge_ActiveRowNoLongerActive_Fails()
    {
        var verdict = E2eEngineUninstallChecks.Judge("f5", Ok(), null,
            After(active: Row("xtts", 100, 200, active: false, removable: false)), ActiveXtts);

        Assert.Equal(new[] { "active engine xtts changed (installed True, active False)" }, verdict.Problems);
    }

    [Fact]
    public void Judge_RemovedRowStillInstalled_Fails()
    {
        var verdict = E2eEngineUninstallChecks.Judge("f5", Ok(), null, After(removed: Row("f5", 500)), ActiveXtts);

        Assert.Equal(new[] { "f5 still installed True, 500 bytes, removable True" }, verdict.Problems);
    }

    [Fact]
    public void Judge_LeftoverBytesThatAreNotRemovable_Pass()
    {
        var verdict = E2eEngineUninstallChecks.Judge("f5", Ok(), null,
            After(removed: Row("f5", 0, 300, installed: false, removable: false)), ActiveXtts);

        Assert.Empty(verdict.Problems);
    }

    [Fact]
    public void Judge_Refused_FailsWithTheReason()
    {
        var verdict = E2eEngineUninstallChecks.Judge("f5", null, new EngineStorageRefusal("unauthorized", null), After(), ActiveXtts);

        Assert.Equal(new[] { "refused: unauthorized" }, verdict.Problems);
    }

    // ── Candidate ──

    [Fact]
    public void Candidate_IsTheSmallestRemovableNonActiveInstalledPassedEngineWithBytes()
    {
        var list = List(ActiveXtts, Row("qwen-1.7b", 3_000, 500), Row("pocket", 200, 100), Row("f5", 50, 0, removable: false),
            Row("moss", 10), Row("omnivoice", 400, installed: false));

        var candidate = E2eEngineUninstallChecks.Candidate(["xtts", "qwen-1.7b", "pocket", "f5", "omnivoice"], list);

        Assert.Equal("pocket", candidate?.id);
    }

    [Fact]
    public void Candidate_OnlyZeroByteCandidates_IsNone()
    {
        var list = List(ActiveXtts, Row("pocket", 0, 0));

        Assert.Null(E2eEngineUninstallChecks.Candidate(["xtts", "pocket"], list));
    }

    [Fact]
    public void Candidate_OnlyTheActiveEnginePassed_IsNone()
    {
        var list = List(ActiveXtts, Row("pocket", 200));

        Assert.Null(E2eEngineUninstallChecks.Candidate(["xtts"], list));
    }

    // ── the active engine's row in the window ──

    private static readonly string Reason = EngineUninstallText.Refusal("active_engine");

    private static OwnedWindowState Window(params string[] texts) => new(OwnedWindowIds.EngineStorage, true, true, default, default,
        new Vector2(1920, 1080), texts.Select(t => new OwnedWindowText(t, 300, 50, false)).ToList());

    private static OwnedWindowControl Control(string id, bool enabled) =>
        new($"engine:{id}", OwnedWindowControlKind.Button, [], null, 0, 0, enabled ? 1 : 0);

    [Fact]
    public void ActiveRow_DimmedWithTheReason_IsFine()
    {
        Assert.Null(E2eEngineUninstallChecks.ActiveRowProblem("xtts", "f5", Window(Reason), [Control("xtts", false), Control("f5", true)]));
    }

    [Theory]
    [InlineData("...")]
    [InlineData("…")]
    public void ActiveRow_CutReason_CountsByItsStart(string ellipsis)
    {
        Assert.Null(E2eEngineUninstallChecks.ActiveRowProblem("xtts", "f5", Window(Reason[..20] + ellipsis),
            [Control("xtts", false), Control("f5", true)]));
    }

    [Fact]
    public void ActiveRow_AnotherReason_IsAProblem()
    {
        var other = EngineUninstallText.Refusal("invalid_config");

        Assert.Equal($"the window does not show '{Reason}'", E2eEngineUninstallChecks.ActiveRowProblem("xtts", "f5", Window(other),
            [Control("xtts", false), Control("f5", true)]));
    }

    [Fact]
    public void ActiveRow_EnabledMissingOrListNotApplied_IsAProblem()
    {
        Assert.Equal("Remove of the active engine xtts is enabled",
            E2eEngineUninstallChecks.ActiveRowProblem("xtts", "f5", Window(Reason), [Control("xtts", true), Control("f5", true)]));
        Assert.Equal("no row of the active engine xtts",
            E2eEngineUninstallChecks.ActiveRowProblem("xtts", "f5", Window(Reason), [Control("f5", true)]));
        Assert.Equal("f5 is not removable any more, the list is not applied",
            E2eEngineUninstallChecks.ActiveRowProblem("xtts", "f5", Window(Reason), [Control("xtts", false), Control("f5", false)]));
    }

    [Fact]
    public void ActiveRow_WindowClosed_IsAProblem()
    {
        Assert.Equal("EKEngineStorage is not open", E2eEngineUninstallChecks.ActiveRowProblem("xtts", "f5",
            Window(Reason) with { IsOpen = false }, [Control("xtts", false), Control("f5", true)]));
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, "Remove of the active engine xtts opened EKEngineStorageConfirm")]
    [InlineData(false, true, "Remove of the active engine xtts started an uninstall")]
    public void ActiveRemove_MustOpenNoPopupAndStartNothing(bool popupOpen, bool busy, string? expected)
    {
        Assert.Equal(expected, E2eEngineUninstallChecks.ActiveRemoveProblem("xtts", popupOpen, busy));
    }

    [Fact]
    public void RemovableOther_IsAPassedRemovableEngine_NeverTheActiveOne()
    {
        var list = List(Row("xtts", 100, active: true), Row("moss", 10), Row("f5", 50, removable: false), Row("pocket", 200));

        Assert.Equal("pocket", E2eEngineUninstallChecks.RemovableOther(["xtts", "f5", "pocket"], list)?.id);
        Assert.Null(E2eEngineUninstallChecks.RemovableOther(["xtts", "f5"], list));
    }

    // ── the removed engine's row around the reinstall ──

    [Fact]
    public void NotRemoved_OnlyARowThatIsNotInstalled_CountsAsRemoved()
    {
        Assert.Null(E2eEngineUninstallChecks.NotRemovedReason("f5", After()));
        Assert.Equal("f5: nothing was removed, reinstall not shown.",
            E2eEngineUninstallChecks.NotRemovedReason("f5", After(removed: Row("f5", 500))));
        Assert.Equal("moss: nothing was removed, reinstall not shown.", E2eEngineUninstallChecks.NotRemovedReason("moss", After()));
    }

    [Fact]
    public void Reinstalled_TheRowMustBeInstalledAndActive()
    {
        Assert.Null(E2eEngineUninstallChecks.ReinstalledProblem("f5", List(Row("f5", 500, active: true))));
        Assert.Equal("f5 after the reinstall: installed True, active False",
            E2eEngineUninstallChecks.ReinstalledProblem("f5", List(ActiveXtts, Row("f5", 500))));
        Assert.Equal("f5 after the reinstall: installed False, active True",
            E2eEngineUninstallChecks.ReinstalledProblem("f5", List(Row("f5", 0, installed: false, active: true))));
        Assert.Equal("f5 missing from the engine list", E2eEngineUninstallChecks.ReinstalledProblem("f5", List(ActiveXtts)));
    }

    // ── active refusal, health, root ──

    [Fact]
    public void ActiveRefusal_RefusedWithActiveEngine_IsFine()
    {
        Assert.Null(E2eEngineUninstallChecks.ActiveRefusalProblem("xtts", true, null, new EngineStorageRefusal("active_engine", "m")));
    }

    [Fact]
    public void ActiveRefusal_NotSentRemovedOrOtherReason_IsAProblem()
    {
        Assert.Equal("uninstall of the active engine xtts was not sent",
            E2eEngineUninstallChecks.ActiveRefusalProblem("xtts", false, null, null));
        Assert.Equal("the wrapper removed the active engine xtts (status ok)",
            E2eEngineUninstallChecks.ActiveRefusalProblem("xtts", true, new EchokrauTtsUninstallResult { status = "ok" }, null));
        Assert.Equal("uninstall of the active engine xtts: expected active_engine, got unknown_engine",
            E2eEngineUninstallChecks.ActiveRefusalProblem("xtts", true, null, new EngineStorageRefusal("unknown_engine", null)));
    }

    [Theory]
    [InlineData("xtts", "xtts", null)]
    [InlineData("xtts", "f5", "/health backend xtts -> f5")]
    [InlineData("xtts", null, "/health does not answer after the uninstall")]
    public void Health_MustAnswerWithTheSameBackend(string before, string? after, string? expected)
    {
        Assert.Equal(expected, E2eEngineUninstallChecks.HealthProblem(before, after));
    }

    [Fact]
    public void RootProblem_OnlyTheE2eConfigOnTheRunsRoot_IsAllowed()
    {
        Assert.Null(E2eEngineUninstallChecks.RootProblem(true, AlltalkInstanceType.Local, @"E:\EkE2E\", "E:/EkE2E"));
        Assert.NotNull(E2eEngineUninstallChecks.RootProblem(false, AlltalkInstanceType.Local, @"E:\EkE2E", @"E:\EkE2E"));
        Assert.NotNull(E2eEngineUninstallChecks.RootProblem(true, AlltalkInstanceType.Remote, @"E:\EkE2E", @"E:\EkE2E"));
        Assert.Equal(@"TtsInstallRoot C:\LocalTTS is not the run's install root.",
            E2eEngineUninstallChecks.RootProblem(true, AlltalkInstanceType.Local, @"C:\LocalTTS", @"E:\EkE2E"));
    }

    [Fact]
    public void Detail_NamesEngineFreedBytesAndNotes()
    {
        Assert.Equal("f5: freed 1000 bytes; trash pending: 4 bytes",
            E2eEngineUninstallChecks.Detail("f5", Ok(), new List<string> { "trash pending: 4 bytes" }));
    }

    // -- engine-storage-locked --

    private static EchokrauTtsUninstallResult Partial(params (string Root, string Reason)[] left) => new()
    {
        status = "partial",
        left = left.Select(l => new EchokrauTtsUninstallLeft { path = "pocket", root = l.Root, reason = l.Reason }).ToList(),
    };

    private static EchokrauTtsEnginesResponse Locked(bool installed, bool removable, long bytes, long trash) => new()
    {
        managed = true, trash_bytes = trash,
        engines = [new EchokrauTtsEngineRow { id = "pocket", installed = installed, removable = removable, model_bytes = bytes }],
    };

    [Theory]
    [InlineData("models", "rename_failed", false, true, 0, null)]
    [InlineData("cache", "rename_failed", false, true, 0, "expected partial with a rename_failed models entry, got partial (cache/pocket rename_failed)")]
    [InlineData("models", "trash_pending", false, true, 0, "expected partial with a rename_failed models entry, got partial (models/pocket trash_pending)")]
    [InlineData("models", "rename_failed", true, true, 0, "pocket with files in use: installed True, removable True")]
    [InlineData("models", "rename_failed", false, false, 0, "pocket with files in use: installed False, removable False")]
    [InlineData("models", "rename_failed", false, true, 5, "5 bytes in the trash although the folder could not be moved")]
    public void HeldFiles(string root, string reason, bool installed, bool removable, long trash, string? expected)
        => Assert.Equal(expected, E2eEngineUninstallChecks.HeldFilesProblem("pocket", Partial((root, reason)), null,
            Locked(installed, removable, 700, trash)));

    [Fact]
    public void LockedAnswers_Refused_NameTheReason()
    {
        var refusal = new EngineStorageRefusal("busy", "in progress");

        Assert.Equal("refused: busy in progress", E2eEngineUninstallChecks.HeldFilesProblem("pocket", null, refusal, null));
        Assert.Equal("refused: busy in progress", E2eEngineUninstallChecks.LoadedDllProblem(null, refusal, null));
    }

    [Fact]
    public void LoadedDll_OnlyTrashPending_WithBytes()
    {
        var pending = Partial(("models", "trash_pending"));

        Assert.Null(E2eEngineUninstallChecks.LoadedDllProblem(pending, null, Locked(false, false, 0, 5)));
        Assert.Equal("the trash is empty although a DLL in it is loaded",
            E2eEngineUninstallChecks.LoadedDllProblem(pending, null, Locked(false, false, 0, 0)));
        Assert.Equal("expected partial with only trash_pending, got partial (models/pocket trash_pending, cache/pocket rename_failed)",
            E2eEngineUninstallChecks.LoadedDllProblem(Partial(("models", "trash_pending"), ("cache", "rename_failed")), null, Locked(false, false, 0, 5)));
        Assert.Equal("expected partial with only trash_pending, got ok ()",
            E2eEngineUninstallChecks.LoadedDllProblem(new EchokrauTtsUninstallResult { status = "ok" }, null, Locked(false, false, 0, 5)));
    }

    [Theory]
    [InlineData(false, false, 0, 0, null)]
    [InlineData(false, false, 0, 5, "5 bytes still in the trash after the release and a restart")]
    [InlineData(true, false, 0, 0, "pocket after the release: installed True, removable False, 0 bytes")]
    [InlineData(false, true, 7, 0, "pocket after the release: installed False, removable True, 7 bytes")]
    public void Released(bool installed, bool removable, long bytes, long trash, string? expected)
        => Assert.Equal(expected, E2eEngineUninstallChecks.ReleasedProblem("pocket", Locked(installed, removable, bytes, trash)));

    [Theory]
    [InlineData("other", null, true, 1, "the window does not show 'other'")]
    [InlineData("hint", "hint", true, 1, "the window shows 'hint'")]
    [InlineData("hint", "other", true, 0, "restart not offered")]
    [InlineData("hint", "other", false, 1, "restart offered")]
    [InlineData("hint", "other", true, 1, null)]
    public void Advice(string? shown, string? hidden, bool restart, int restartEnabled, string? expected)
    {
        var window = new OwnedWindowState(OwnedWindowIds.EngineStorage, true, true, default, default, default,
            [new OwnedWindowText("hint", 100, 50, true)]);
        var controls = new[] { new OwnedWindowControl("restart", OwnedWindowControlKind.Button, [], null, 0, 1, restartEnabled) };

        Assert.Equal(expected, E2eEngineUninstallChecks.AdviceProblem(window, controls, shown, hidden, restart));
    }
}
