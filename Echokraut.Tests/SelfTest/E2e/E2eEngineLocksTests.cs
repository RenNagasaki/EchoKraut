using System;
using System.IO;
using Echokraut.Services.SelfTest.E2e;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public sealed class E2eEngineLocksTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ek-locks-" + Guid.NewGuid().ToString("N"));
    private readonly string _file;

    public E2eEngineLocksTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        _file = Path.Combine(_root, "sub", "model.bin");
        File.WriteAllText(_file, "x");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private bool OpensExclusively()
    {
        try
        {
            using var file = new FileStream(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    [Fact]
    public void HoldFiles_KeepsTheFileInUse_UntilTheRelease()
    {
        using var locks = new E2eEngineLocks();

        Assert.Equal((1, 0, null), locks.HoldFiles(_root));
        Assert.False(OpensExclusively());

        locks.ReleaseFiles();
        Assert.True(OpensExclusively());
    }

    [Fact]
    public void Dispose_ReleasesTheFiles_Twice()
    {
        var locks = new E2eEngineLocks();
        locks.HoldFiles(_root);

        locks.Dispose();
        locks.Dispose();

        Assert.True(OpensExclusively());
    }

    [Fact]
    public void AfterDispose_NothingIsHeldOrCopied()
    {
        var locks = new E2eEngineLocks();
        locks.Dispose();

        Assert.Equal((0, 0, "the locks are released already"), locks.HoldFiles(_root));
        Assert.Equal("the locks are released already", locks.LoadDll(_root));

        Assert.True(OpensExclusively());
        Assert.False(File.Exists(Path.Combine(_root, E2eEngineLocks.DllName)));
    }

    [Fact]
    public void HoldFiles_NothingToHold_IsAnError()
    {
        File.Delete(_file);
        using var locks = new E2eEngineLocks();

        Assert.Equal($"no file below {_root} could be opened (0 unreadable)", locks.HoldFiles(_root).Error);
        Assert.StartsWith("no folder", locks.HoldFiles(Path.Combine(_root, "missing")).Error);
    }

    [WindowsFact]
    public void LoadDll_AllowsTheMoveOfItsFolder_ButNotTheDelete_UntilTheRelease()
    {
        using var locks = new E2eEngineLocks();
        var folder = Path.Combine(_root, "sub");
        var moved = Path.Combine(_root, "trash");

        Assert.Null(locks.LoadDll(folder));
        Directory.Move(folder, moved);
        var dll = Path.Combine(moved, E2eEngineLocks.DllName);
        Assert.Throws<UnauthorizedAccessException>(() => File.Delete(dll));

        locks.ReleaseDll();
        File.Delete(dll);
        Assert.False(File.Exists(dll));
    }
}
