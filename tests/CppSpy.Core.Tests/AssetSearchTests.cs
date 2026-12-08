using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class AssetSearchTests
{
    private static AssetCatalog Catalog()
    {
        const string body = "hello WORLD, see xyz";
        byte[] text = new Writer().Prefixed("notes").I32(body.Length).Raw(Bytes(body)).Pad4().ToArray();
        byte[] named = new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray();
        return AssetCatalog.Load([("assets/bin/Data/level0", BuildSerialized(17, [(49, false)], [(1, 0, text), (2, 0, named)]))]);
    }

    [Fact]
    public void FindsTextInsideATextAssetIgnoringCase()
    {
        var result = AssetSearch.Run(Catalog().Rows, null, "world", false, 10, null, CancellationToken.None);

        Assert.True(result.IsOk, result.Error);
        var hit = Assert.Single(result.Value!.Hits);
        Assert.Equal("text", hit.Kind);
        Assert.Equal(1, hit.PathId);
        Assert.Contains("hello WORLD", hit.Snippet);
    }

    [Fact]
    public void FindsAnObjectNameAsItsOwnKind()
    {
        var result = AssetSearch.Run(Catalog().Rows, null, "notes", false, 10, null, CancellationToken.None);

        Assert.Equal("name", Assert.Single(result.Value!.Hits).Kind);
    }

    [Fact]
    public void FindsHexBytesInTheRawObject()
    {
        var result = AssetSearch.Run(Catalog().Rows, null, "00 00 00 03 78 79 7a", true, 10, null, CancellationToken.None);

        var hit = Assert.Single(result.Value!.Hits);
        Assert.Equal("bytes", hit.Kind);
        Assert.Equal(2, hit.PathId);
    }

    [Fact]
    public void StopsAtTheResultLimitAndSaysSo()
    {
        var result = AssetSearch.Run(Catalog().Rows, null, "xyz", false, 1, null, CancellationToken.None);

        Assert.Single(result.Value!.Hits);
        Assert.True(result.Value.LimitReached);
    }

    [Fact]
    public void RefusesEmptyTextAndBadHex()
    {
        var rows = Catalog().Rows;

        Assert.Equal("search text is empty", AssetSearch.Run(rows, null, "", false, 10, null, CancellationToken.None).Error);
        Assert.Equal("hex pattern has a character that is not a hex digit", AssetSearch.Run(rows, null, "7g", true, 10, null, CancellationToken.None).Error);
        Assert.Equal("hex pattern has an odd number of digits", AssetSearch.Run(rows, null, "787", true, 10, null, CancellationToken.None).Error);
    }

    [Fact]
    public void ParsesHexWithSpacesAndCommas()
    {
        Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, ByteSearch.ParseHex("de ad,BE ef").Value);
    }

    [Fact]
    public void IndexOfHonoursTheCaseFlag()
    {
        byte[] data = Bytes("Hello WORLD");

        Assert.Equal(6, ByteSearch.IndexOf(data, Bytes("world"), ignoreCase: true));
        Assert.Equal(-1, ByteSearch.IndexOf(data, Bytes("world"), ignoreCase: false));
        Assert.Equal(-1, ByteSearch.IndexOf(data, Bytes("missing"), ignoreCase: true));
    }

    [Fact]
    public void SnippetReplacesNonPrintableBytes()
    {
        Assert.Equal("abc.def", ByteSearch.Snippet([(byte)'a', (byte)'b', (byte)'c', 0, (byte)'d', (byte)'e', (byte)'f'], 3, 1));
    }
}
