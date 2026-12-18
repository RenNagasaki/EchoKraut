using System.Collections.Generic;
using System.Linq;
using Echokraut.Services;
using Echokraut.Windows.E2eUi;
using Xunit;

namespace Echokraut.Tests.SelfTest.E2e;

public class SecretTextFilterTests
{
    private static OwnedWindowText Text(string text) => new(text, 200, 100, Wraps: false);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void Enter_SecretComesFromTheParentOrTheNodeItself(bool parentSecret, bool isSecretRoot, bool expected)
    {
        Assert.Equal(expected, new TextWalkFlags(false, parentSecret).Enter(false, isSecretRoot).Secret);
    }

    [Fact]
    public void Enter_KeepsTheVerbatimMarkApartFromTheSecretMark()
    {
        Assert.Equal(new TextWalkFlags(true, false), default(TextWalkFlags).Enter(isVerbatimRoot: true, isSecretRoot: false));
    }

    [Fact]
    public void TextBelowASecretRoot_IsNotCollected()
    {
        var texts = new List<OwnedWindowText>();
        var root = default(TextWalkFlags).Enter(false, isSecretRoot: true);
        var componentChild = root.Enter(false, false);

        SecretTextFilter.Add(texts, Text("api-key-value"), componentChild);

        Assert.Empty(texts);
    }

    [Fact]
    public void SiblingOfASecretRoot_KeepsTheFlagsOfItsChainOwner_AndIsCollected()
    {
        var texts = new List<OwnedWindowText>();
        var owner = default(TextWalkFlags);
        _ = owner.Enter(false, isSecretRoot: true);
        var sibling = owner.Enter(false, false);

        SecretTextFilter.Add(texts, Text("Voice chat"), sibling);

        Assert.Equal(["Voice chat"], texts.Select(t => t.Text));
    }

    [Fact]
    public void TextBelowAVerbatimRoot_IsCollectedAndMarked()
    {
        var texts = new List<OwnedWindowText>();

        SecretTextFilter.Add(texts, Text("log row"), default(TextWalkFlags).Enter(isVerbatimRoot: true, isSecretRoot: false));

        Assert.Equal([("log row", true)], texts.Select(t => (t.Text, t.Verbatim)));
    }
}
