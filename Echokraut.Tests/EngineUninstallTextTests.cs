using System.Globalization;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class EngineUninstallTextTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly string[] ContractRefusals =
    [
        "unauthorized", "not_local", "cross_origin", "confirm_mismatch", "json_required", "unknown_engine",
        "wrapper_too_old", "not_managed", "unsafe_models_dir", "invalid_config", "active_engine", "busy",
        "unreachable", "timeout",
    ];

    private static readonly string[] ContractLeftReasons =
    [
        "rename_failed", "trash_pending", "foreign_trash", "marker_failed", "outside_models_dir", "shared_root",
        "contains_shared", "trash_failed",
    ];

    [Fact]
    public void EveryRefusalReason_HasItsOwnText()
    {
        var texts = ContractRefusals.Select(EngineUninstallText.Refusal).ToList();

        Assert.All(texts, t => Assert.DoesNotContain("refused the request (", t));
        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.Equal(ContractRefusals.OrderBy(r => r), EngineUninstallText.RefusalReasons.OrderBy(r => r));
    }

    [Fact]
    public void WrapperTooOld_And_Timeout_AreNotUnreachable()
    {
        Assert.Equal(EngineUninstallText.WrapperTooOld, EngineUninstallText.Refusal(EngineStorageRefusal.WrapperTooOld));
        Assert.Equal(EngineUninstallText.Timeout, EngineUninstallText.Refusal(new EngineStorageRefusal(EngineStorageRefusal.Timeout, null)));
    }

    [Theory]
    [InlineData("x_new")]
    [InlineData("http_500")]
    public void UnknownRefusal_IsGeneric_AndNamesTheRawReason(string reason)
        => Assert.Equal($"EchokrauTTS refused the request ({reason}).", EngineUninstallText.Refusal(reason));

    [Fact]
    public void EveryLeftReason_HasItsOwnText()
    {
        var texts = ContractLeftReasons
            .Select(r => EngineUninstallText.Left(new EchokrauTtsUninstallLeft { path = "p", reason = r }))
            .ToList();

        Assert.All(texts, t => Assert.DoesNotContain("kept (", t));
        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.Equal(ContractLeftReasons.OrderBy(r => r), EngineUninstallText.LeftReasons.OrderBy(r => r));
    }

    [Fact]
    public void Left_NamesThePath_AndTheReason()
        => Assert.Equal("qwen: " + EngineUninstallText.ContainsShared,
            EngineUninstallText.Left(new EchokrauTtsUninstallLeft { path = "qwen", reason = "contains_shared" }));

    [Fact]
    public void UnknownLeftReason_IsGeneric_AndNamesIt()
        => Assert.Equal("qwen: kept (x_new)",
            EngineUninstallText.Left(new EchokrauTtsUninstallLeft { path = "qwen", reason = "x_new" }));

    [Fact]
    public void Left_AppendsTheOsError()
        => Assert.Equal(".venv-cuda: " + EngineUninstallText.RenameFailed + " (Access is denied)",
            EngineUninstallText.Left(new EchokrauTtsUninstallLeft { path = ".venv-cuda", reason = "rename_failed", error = "Access is denied" }));

    [Fact]
    public void ResultLines_Ok_WithDisk()
    {
        var result = new EchokrauTtsUninstallResult
        {
            status = "ok", freed_bytes = 2048,
            disk = [new EchokrauTtsUninstallDisk { path = "C:\\", free_before = 1024, free_after = 3072 }],
        };

        Assert.Equal(["Qwen 1.7B removed, 2.0 KB freed.", "Free space on C:\\: 1.0 KB -> 3.0 KB"],
            EngineUninstallText.ResultLines(result, "Qwen 1.7B", Invariant));
    }

    [Fact]
    public void ResultLines_NullDiskValue_IsLeftOut_NeverPrintsNull()
    {
        var result = new EchokrauTtsUninstallResult
        {
            status = "ok", freed_bytes = 2048,
            disk =
            [
                new EchokrauTtsUninstallDisk { path = "C:\\", free_before = 1024, free_after = null },
                new EchokrauTtsUninstallDisk { path = "D:\\", free_before = null, free_after = 1024 },
            ],
        };

        var lines = EngineUninstallText.ResultLines(result, "F5", Invariant);

        Assert.Equal(["F5 removed, 2.0 KB freed."], lines);
        Assert.All(lines, l => Assert.DoesNotContain("null", l));
    }

    [Fact]
    public void ResultLines_Partial_NamesTrashPendingBytes_AndEveryLeftEntry()
    {
        var result = new EchokrauTtsUninstallResult
        {
            status = "partial", freed_bytes = 3072,
            left =
            [
                new EchokrauTtsUninstallLeft { path = "qwen", reason = "trash_pending", bytes = 1024 },
                new EchokrauTtsUninstallLeft { path = ".venv-cuda", reason = "rename_failed", bytes = 512, error = "in use" },
                new EchokrauTtsUninstallLeft { path = "models/qwen", root = "models", reason = "rename_failed", bytes = 5 },
            ],
        };

        Assert.Equal(
        [
            "Qwen partly removed, 3.0 KB freed. Not everything could be removed:",
            "1.0 KB of it is freed when EchokrauTTS restarts.",
            "A file is in use. Close the program that uses it, then remove Qwen again.",
            "qwen: " + EngineUninstallText.TrashPending,
            ".venv-cuda: " + EngineUninstallText.RenameFailed + " (in use)",
            "models/qwen: " + EngineUninstallText.RenameFailed,
        ], EngineUninstallText.ResultLines(result, "Qwen", Invariant));
    }

    [Theory]
    [InlineData("trash_pending", "models")]
    [InlineData("rename_failed", "cache")] // The row of an engine with only its cache left cannot be removed again.
    public void ResultLines_Partial_DoesNotAskToRemoveAgain_WhenThatWouldNotHelp(string reason, string root)
    {
        var result = new EchokrauTtsUninstallResult
        {
            status = "partial", freed_bytes = 1024, left = [new EchokrauTtsUninstallLeft { path = "f5", root = root, reason = reason }],
        };

        var lines = EngineUninstallText.ResultLines(result, "F5", Invariant);

        Assert.Equal(2, lines.Count);
        Assert.Equal(EngineUninstallText.Left(result.left[0]), lines[1]);
    }

    [Fact]
    public void ConfirmParagraphs_NameTheEngine_TheBytes_AndTheReinstall()
        => Assert.Equal(["Remove Qwen 1.7B?", "This frees 3.0 GB.", EngineUninstallText.ConfirmReinstall],
            EngineUninstallText.ConfirmParagraphs("Qwen 1.7B", 3_221_225_472, Invariant));

    [Fact]
    public void ConfirmParagraphs_WithoutBytes_LeaveTheBytesOut()
        => Assert.Equal(["Remove F5?", EngineUninstallText.ConfirmReinstall], EngineUninstallText.ConfirmParagraphs("F5", 0));

    [Fact]
    public void AllKeys_AreTranslated() => LocAssert.Translated(EngineUninstallText.Keys);
}
