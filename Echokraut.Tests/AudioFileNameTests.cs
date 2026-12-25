using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class AudioFileNameTests
{
    private const string GeroltPrefix =
        "A genuine, bona fide bleedin' masterpiece fashioned for the realm's greatest adventurer by her greatest livin' - hic! - blacksmith.";

    internal const string Hvergelmir = GeroltPrefix + "hyperconductive Hvergelmir!";
    internal const string Draconomicon = GeroltPrefix + "hyperconductive copy of the Draconomicon!";

    internal const string LegacyGeroltStem =
        "agenuinebonafidebleedin'masterpiecefashionedfortherealm'sgreatestadventurerbyhergreatestlivin'hicblacksmithhyperconducti";

    internal const string HvergelmirStem =
        "agenuinebonafidebleedin'masterpiecefashionedfortherealm'sgreatestadventurerbyhergreatestlivin'hicblacksmithhype_12f17ca6";

    internal const string DraconomiconStem =
        "agenuinebonafidebleedin'masterpiecefashionedfortherealm'sgreatestadventurerbyhergreatestlivin'hicblacksmithhype_a9567fe6";

    private const string Exactly120Text =
        "The Scions of the Seventh Dawn await you in Revenant's Toll, so make haste and speak with Tataru at the Rising Stones, my friend. Do not tarry too long.";

    private const string Exactly120Stem =
        "thescionsoftheseventhdawnawaityouinrevenant'stollsomakehasteandspeakwithtataruattherisingstonesmyfrienddonottarrytoolong";

    [Fact]
    public void Normalize_KeepsTheFullTextWithoutTruncation()
    {
        Assert.Equal(
            "agenuinebonafidebleedin'masterpiecefashionedfortherealm'sgreatestadventurerbyhergreatestlivin'hicblacksmithhyperconductivehvergelmir",
            AudioFileName.Normalize(Hvergelmir));
        Assert.Equal(132, AudioFileName.Normalize(Hvergelmir).Length);
        Assert.Equal(143, AudioFileName.Normalize(Draconomicon).Length);
    }

    [Fact]
    public void Stem_LongTexts_GetPrefixUnderscoreAndHash()
    {
        Assert.Equal(HvergelmirStem, AudioFileName.Stem(Hvergelmir));
        Assert.Equal(DraconomiconStem, AudioFileName.Stem(Draconomicon));
    }

    [Fact]
    public void Stem_TextOfExactly120NormalizedChars_KeepsTheOldName()
    {
        Assert.Equal(120, AudioFileName.Normalize(Exactly120Text).Length);
        Assert.Equal(Exactly120Stem, AudioFileName.Stem(Exactly120Text));
    }

    [Fact]
    public void Stem_TextOf121NormalizedChars_IsHashed()
    {
        Assert.Equal(new string('a', 111) + "_e9615320", AudioFileName.Stem(new string('a', 121)));
    }

    [Fact]
    public void Stem_ShortText_KeepsTheOldName()
    {
        Assert.Equal("wellmetfriend", AudioFileName.Stem("Well met, friend."));
    }

    [Fact]
    public void Stem_EmptyText_IsEmpty()
    {
        Assert.Equal("", AudioFileName.Stem(""));
    }

    [Theory]
    [InlineData(LegacyGeroltStem)]
    [InlineData(LegacyGeroltStem + "_2")]
    [InlineData(LegacyGeroltStem + "_13")]
    [InlineData(Exactly120Stem)]
    public void IsLegacyTruncatedStem_True(string stem)
    {
        Assert.True(AudioFileName.IsLegacyTruncatedStem(stem));
    }

    [Theory]
    [InlineData(HvergelmirStem)]
    [InlineData(HvergelmirStem + "_2")]
    [InlineData("wellmetfriend")]
    [InlineData("wellmetfriend_2")]
    [InlineData("")]
    public void IsLegacyTruncatedStem_False(string stem)
    {
        Assert.False(AudioFileName.IsLegacyTruncatedStem(stem));
    }

    [Fact]
    public void IsLegacyTruncatedStem_HashedStemWithAllDigitHash_IsFalse()
    {
        var stem = LegacyGeroltStem[..111] + "_12345678";

        Assert.False(AudioFileName.IsLegacyTruncatedStem(stem));
    }
}
