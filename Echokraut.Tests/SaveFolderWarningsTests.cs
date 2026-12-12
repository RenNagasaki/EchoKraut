using System;
using System.Collections.Generic;
using System.IO;
using Echokraut.Services;
using Xunit;

namespace Echokraut.Tests;

public sealed class SaveFolderWarningsTests : IDisposable
{
    private readonly string _root;
    private readonly List<string> _warnings = new();
    private readonly SaveFolderWarnings _sut;

    public SaveFolderWarningsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "SaveFolderWarningsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _sut = new SaveFolderWarnings(_warnings.Add);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string PathBelowFile(string fileName)
    {
        var file = Path.Combine(_root, fileName);
        File.WriteAllText(file, "x");
        return Path.Combine(file, "sub");
    }

    [Fact]
    public void SamePathFailingTwice_WarnsOnce()
    {
        var bad = PathBelowFile("blocker");

        Assert.False(_sut.EnsureOrWarnOnce(bad));
        Assert.False(_sut.EnsureOrWarnOnce(bad));

        Assert.Equal(new[] { bad }, _warnings);
    }

    [Fact]
    public void SecondFailingPath_WarnsOnceMore()
    {
        var first = PathBelowFile("blocker1");
        var second = PathBelowFile("blocker2");

        _sut.EnsureOrWarnOnce(first);
        _sut.EnsureOrWarnOnce(first);
        _sut.EnsureOrWarnOnce(second);

        Assert.Equal(new[] { first, second }, _warnings);
    }

    [Fact]
    public void SucceedingPath_DoesNotWarn()
    {
        var good = Path.Combine(_root, "audio");

        Assert.True(_sut.EnsureOrWarnOnce(good));

        Assert.Empty(_warnings);
        Assert.True(Directory.Exists(good));
    }
}
