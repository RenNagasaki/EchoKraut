using System;
using System.IO;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class VoicePackTargetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ek-voicepack-" + Guid.NewGuid().ToString("N"));
    private static readonly string InstallRoot = Path.Combine("games", "tts");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static Configuration Config(TTSBackends backend, AlltalkInstanceType type, string installRoot)
    {
        var config = new Configuration { BackendSelection = backend, TtsInstallRoot = installRoot };
        config.EchokrauTts.InstanceType = type;
        config.Alltalk.InstanceType = type;
        return config;
    }

    [Fact]
    public void For_LocalEchokrauTts_IsItsSamplesFolder()
    {
        var target = VoicePackTarget.For(Config(TTSBackends.EchokrauTTS, AlltalkInstanceType.Local, InstallRoot));

        Assert.Equal(new VoicePackTarget(Path.Combine(InstallRoot, "echokrautts"), "samples"), target);
        Assert.Equal(Path.Combine(InstallRoot, "echokrautts", "samples"), target.EngineFolder);
    }

    [Fact]
    public void For_LocalAllTalk_IsItsVoicesFolder()
    {
        var target = VoicePackTarget.For(Config(TTSBackends.Alltalk, AlltalkInstanceType.Local, InstallRoot));

        Assert.Equal(new VoicePackTarget(Path.Combine(InstallRoot, "alltalk_tts"), "voices"), target);
    }

    [Theory]
    [InlineData(AlltalkInstanceType.Remote)]
    [InlineData(AlltalkInstanceType.None)]
    public void For_NotLocal_IsTheSaveLocationVoicesFolder(AlltalkInstanceType type)
    {
        var target = VoicePackTarget.For(Config(TTSBackends.EchokrauTTS, type, InstallRoot));

        Assert.Equal(new VoicePackTarget(null, "Voices"), target);
        Assert.Null(target.EngineFolder);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void For_LocalWithoutAnInstallRoot_IsTheSaveLocationVoicesFolder(string installRoot)
        => Assert.Equal(new VoicePackTarget(null, "Voices"),
            VoicePackTarget.For(Config(TTSBackends.EchokrauTTS, AlltalkInstanceType.Local, installRoot)));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void NeedsConfirm_EngineFolder_OnlyWhenItHoldsFiles(bool folderHasFiles, bool expected)
        => Assert.Equal(expected,
            VoicePackTarget.NeedsConfirm(new VoicePackTarget(InstallRoot, "samples"), folderHasFiles));

    [Fact]
    public void NeedsConfirm_NotAnEngineFolder_NeverAsks()
        => Assert.False(VoicePackTarget.NeedsConfirm(new VoicePackTarget(null, "Voices"), true));

    [Fact]
    public void FolderHasFiles_FolderWithAFile_IsTrue()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Male_All_NPC001.wav"), "x");

        Assert.True(VoicePackTarget.FolderHasFiles(_root));
    }

    [Fact]
    public void FolderHasFiles_EmptyFolder_IsFalse()
    {
        Directory.CreateDirectory(_root);

        Assert.False(VoicePackTarget.FolderHasFiles(_root));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void FolderHasFiles_NoPath_IsFalse(string? folder)
        => Assert.False(VoicePackTarget.FolderHasFiles(folder));

    [Fact]
    public void FolderHasFiles_MissingFolder_IsFalse()
        => Assert.False(VoicePackTarget.FolderHasFiles(_root));
}
