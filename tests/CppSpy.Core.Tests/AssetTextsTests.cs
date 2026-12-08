using CppSpy.Core.Analysis;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class AssetTextsTests
{
    private static AssetCatalog Catalog()
    {
        byte[] plain = new Writer().Prefixed("ui").I32(11).Raw(Bytes("Play now!!!")).Pad4().ToArray();
        const string webhook = "https://discord.com/api/webhooks/123456789012345678/abcdefGHIJ";
        byte[] keyed = new Writer().Prefixed("keys").I32(webhook.Length).Raw(Bytes(webhook)).Pad4().ToArray();
        return AssetCatalog.Load([("assets/bin/Data/level0", BuildSerialized(17, [(49, false)], [(1, 0, plain), (2, 0, keyed)]))]);
    }

    [Fact]
    public void CollectsEveryTextAssetAndTagsSecrets()
    {
        var result = AssetTexts.Collect(Catalog().Rows, null, 100, null, CancellationToken.None);

        Assert.Equal(2, result.Texts.Count);
        Assert.Null(result.Texts.Single(text => text.PathId == 1).SecretCategory);
        Assert.Equal("Discord webhook", result.Texts.Single(text => text.PathId == 2).SecretCategory);
        Assert.False(result.LimitReached);
    }

    [Fact]
    public void StopsAtTheLimit()
    {
        var result = AssetTexts.Collect(Catalog().Rows, null, 1, null, CancellationToken.None);

        Assert.Single(result.Texts);
        Assert.True(result.LimitReached);
    }

    [Fact]
    public void RawStringsNeedPaddingAndLetters()
    {
        byte[] little = [5, 0, 0, 0, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', 0, 0, 0];
        byte[] big = [0, 0, 0, 5, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', 0, 0, 0];
        byte[] symbols = [4, 0, 0, 0, (byte)'#', (byte)'$', (byte)'%', (byte)'&'];
        byte[] unpadded = [5, 0, 0, 0, (byte)'a', (byte)'b', (byte)'c', (byte)'d', (byte)'e', 1, 0, 0];

        Assert.Equal(["hello"], RawStrings.Find(little, bigEndian: false));
        Assert.Equal(["hello"], RawStrings.Find(big, bigEndian: true));
        Assert.Empty(RawStrings.Find(symbols, bigEndian: false));
        Assert.Empty(RawStrings.Find(unpadded, bigEndian: false));
    }

    [Theory]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXXXXXX", "Slack webhook")]
    [InlineData("AKIA1234567890ABCDEF", "AWS access key")]
    [InlineData("hello there", null)]
    [InlineData("short", null)]
    public void CategoryOfNamesTheSecretShape(string text, string? category) =>
        Assert.Equal(category, SecretScanner.CategoryOf(text));
}
