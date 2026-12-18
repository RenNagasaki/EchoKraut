using System;
using System.IO;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public sealed class LocalSaveFolderTests : IDisposable
{
    private readonly string _root;

    public LocalSaveFolderTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LocalSaveFolderTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Ensure_MissingNestedAbsolutePath_CreatesFolderAndReturnsTrue()
    {
        var path = Path.Combine(_root, "a", "b", "c");

        Assert.True(LocalSaveFolder.Ensure(path));
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public void Ensure_ExistingFolderWithFile_ReturnsTrueAndKeepsFile()
    {
        var file = Path.Combine(_root, "clip.wav");
        File.WriteAllText(file, "data");

        Assert.True(LocalSaveFolder.Ensure(_root));
        Assert.Equal("data", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ensure_BlankPath_ReturnsFalseAndCreatesNothing(string? path)
    {
        Assert.False(LocalSaveFolder.Ensure(path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void Ensure_RelativePath_ReturnsFalseAndCreatesNothingInCurrentDirectory()
    {
        var existedBefore = Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "Saves"));

        Assert.False(LocalSaveFolder.Ensure("Saves"));
        Assert.Equal(existedBefore, Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "Saves")));
    }

    [Fact]
    public void Ensure_PathBelowExistingFile_ReturnsFalse()
    {
        var file = Path.Combine(_root, "blocker");
        File.WriteAllText(file, "x");

        Assert.False(LocalSaveFolder.Ensure(Path.Combine(file, "sub")));
        Assert.True(File.Exists(file));
    }

    [WindowsFact]
    public void Ensure_PathWithInvalidCharacter_ReturnsFalse()
    {
        var path = Path.Combine(_root, "bad|name");

        Assert.False(LocalSaveFolder.Ensure(path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }
}
