using Dalamud.Game;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Xunit;

namespace Echokraut.Tests;

[Collection(LocOverrideCollection.Name)]
public class LongLineCacheTextTests
{
    [Fact]
    public void EveryKey_IsTranslated()
    {
        LocAssert.Translated(LongLineCacheText.Keys);
    }

    [Theory]
    [InlineData(ClientLanguage.German)]
    [InlineData(ClientLanguage.French)]
    [InlineData(ClientLanguage.Japanese)]
    public void CountedTexts_KeepTheirPlaceholderInEveryTranslation(ClientLanguage language)
    {
        Assert.Contains("{0}", Loc.Translation(LongLineCacheText.ConfirmBody, language));
        Assert.Contains("{0}", Loc.Translation(LongLineCacheText.Discarded, language));
    }

    [Fact]
    public void Body_English_CarriesTheClipCount()
    {
        using (Loc.Override(ClientLanguage.English))
            Assert.Equal("3 cached clip(s) of long lines are discarded. Their audio files are deleted and generated " +
                         "again the next time the line plays or through batch generation.", LongLineCacheText.Body(3));
    }

    [Fact]
    public void Body_German_CarriesTheClipCount()
    {
        using (Loc.Override(ClientLanguage.German))
            Assert.StartsWith("12 gespeicherte(r) Clip(s) langer Zeilen werden verworfen.", LongLineCacheText.Body(12));
    }

    [Fact]
    public void Result_English_CarriesTheClipCount()
    {
        using (Loc.Override(ClientLanguage.English))
            Assert.Equal("Discarded 0 cached clip(s) of long lines.", LongLineCacheText.Result(0));
    }
}
