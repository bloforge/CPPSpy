namespace CppSpy.Core.Tests;

public class TabKeyTests
{
    [Theory]
    [InlineData("fn:11008", "fn", 0x11008UL)]
    [InlineData("fn:FF", "fn", 0xFFUL)]
    [InlineData("type:12", "type", 12UL)]
    [InlineData("script:4", "script", 4UL)]
    public void TryParseReadsEachKindWithItsBase(string text, string kind, ulong value)
    {
        Assert.True(TabKey.TryParse(text, out var key));
        Assert.Equal(new TabKey(kind, value), key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hex")]
    [InlineData("hex:4096")]
    [InlineData("symbols")]
    [InlineData("fn:")]
    [InlineData(":12")]
    [InlineData("type:-1")]
    [InlineData("type:1x")]
    [InlineData("fn:XYZ")]
    [InlineData("type:99999999999999999999999999")]
    public void TryParseRejectsKeysThatAreNotRestorable(string text)
    {
        Assert.False(TabKey.TryParse(text, out _));
    }

    [Fact]
    public void ToStringUsesHexForFunctionsAndDecimalForTypes()
    {
        Assert.Equal("fn:11008", new TabKey("fn", 0x11008UL).ToString());
        Assert.Equal("type:12", new TabKey("type", 12UL).ToString());
        Assert.Equal("script:4", new TabKey("script", 4UL).ToString());
    }

    [Fact]
    public void EncodeThenDecodeKeepsTheOrderAndTheKeys()
    {
        var tabs = new[] { new TabKey("fn", 0x11008UL), new TabKey("type", 7UL), new TabKey("script", 3UL) };
        string json = TabKey.Encode(tabs);
        Assert.Equal("[\"fn:11008\",\"type:7\",\"script:3\"]", json);
        Assert.Equal(tabs, TabKey.Decode(json));
    }

    [Fact]
    public void EncodeWritesAnEmptyArrayForNoTabs()
    {
        Assert.Equal("[]", TabKey.Encode(Array.Empty<TabKey>()));
        Assert.Empty(TabKey.Decode("[]"));
    }

    [Fact]
    public void EncodeKeepsAtMostSixtyFourTabs()
    {
        var tabs = Enumerable.Range(0, 100).Select(i => new TabKey("type", (ulong)i));
        var decoded = TabKey.Decode(TabKey.Encode(tabs));
        Assert.Equal(64, decoded.Count);
        Assert.Equal(new TabKey("type", 63UL), decoded[^1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"fn\":\"11008\"}")]
    [InlineData("42")]
    [InlineData("null")]
    public void DecodeReturnsNothingForDamagedOrMissingMetadata(string? json)
    {
        Assert.Empty(TabKey.Decode(json));
    }

    [Fact]
    public void DecodeSkipsEntriesThatAreNotKeysOrNull()
    {
        var keys = TabKey.Decode("[\"hex\",null,\"fn:11008\",\"type:x\",\"script:4\"]");
        Assert.Equal(new[] { new TabKey("fn", 0x11008UL), new TabKey("script", 4UL) }, keys);
    }
}
