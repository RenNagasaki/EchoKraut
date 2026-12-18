using System.Numerics;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class EngineChoiceViewTests
{
    [Fact]
    public void Offered_OnEchokrauTts_OnlyEchokrauTts()
    {
        Assert.Equal(new[] { TTSBackends.EchokrauTTS }, EngineChoiceView.Offered(TTSBackends.EchokrauTTS));
    }

    [Fact]
    public void Offered_OnAllTalk_AllTalkThenEchokrauTts()
    {
        Assert.Equal(new[] { TTSBackends.Alltalk, TTSBackends.EchokrauTTS }, EngineChoiceView.Offered(TTSBackends.Alltalk));
    }

    [Theory]
    [InlineData(TTSBackends.Alltalk, TTSBackends.Alltalk, true)]
    [InlineData(TTSBackends.EchokrauTTS, TTSBackends.Alltalk, true)]
    [InlineData(TTSBackends.Alltalk, TTSBackends.EchokrauTTS, false)]
    [InlineData(TTSBackends.EchokrauTTS, TTSBackends.EchokrauTTS, true)]
    public void IsOffered(TTSBackends engine, TTSBackends current, bool expected)
    {
        Assert.Equal(expected, EngineChoiceView.IsOffered(engine, current));
    }

    [Theory]
    [InlineData(TTSBackends.Alltalk, true)]
    [InlineData(TTSBackends.EchokrauTTS, false)]
    public void SelectorShown_OnlyWhileAllTalkIsCurrent(TTSBackends current, bool expected)
    {
        Assert.Equal(expected, EngineChoiceView.SelectorShown(current));
    }

    [Theory]
    [InlineData(TTSBackends.Alltalk, TTSBackends.EchokrauTTS, true)]
    [InlineData(TTSBackends.Alltalk, TTSBackends.Alltalk, false)]
    [InlineData(TTSBackends.EchokrauTTS, TTSBackends.Alltalk, false)]
    [InlineData(TTSBackends.EchokrauTTS, TTSBackends.EchokrauTTS, false)]
    public void NeedsConfirm_OnlyLeavingAllTalk(TTSBackends from, TTSBackends to, bool expected)
    {
        Assert.Equal(expected, EngineChoiceView.NeedsConfirm(from, to));
    }

    [Theory]
    [InlineData(TTSBackends.Alltalk, "AllTalk")]
    [InlineData(TTSBackends.EchokrauTTS, "EchokrauTTS")]
    public void Label_IsTheProductName(TTSBackends engine, string expected)
    {
        Assert.Equal(expected, EngineChoiceView.Label(engine));
    }

    [Fact]
    public void ChoiceLook_SelectedAndEnabled_GoldText()
    {
        var look = EngineChoiceView.ChoiceLook(selected: true, enabled: true);
        Assert.Equal(new ChoiceButtonLook(new Vector4(0.83f, 0.69f, 0.42f, 1f), true), look);
    }

    [Fact]
    public void ChoiceLook_NotSelected_DefaultColours()
    {
        var look = EngineChoiceView.ChoiceLook(selected: false, enabled: true);
        Assert.Equal(new ChoiceButtonLook(null, true), look);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChoiceLook_Disabled_WinsOverSelected(bool selected)
    {
        var look = EngineChoiceView.ChoiceLook(selected, enabled: false);
        Assert.Equal(new ChoiceButtonLook(null, false), look);
    }
}
