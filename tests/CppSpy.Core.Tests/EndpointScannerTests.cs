using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class EndpointScannerTests
{
    private static string[] Lines(string text) => text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');

    [Theory]
    [InlineData("connect to https://api.example.com/v1/login?x=1.", "https://api.example.com/v1/login?x=1", "url")]
    [InlineData("wss://chat.example.net:8443/socket", "wss://chat.example.net:8443/socket", "websocket")]
    [InlineData("https://my-game.firebaseio.com/users.json", "https://my-game.firebaseio.com/users.json", "cloud url")]
    [InlineData("server=10.0.0.12:7777", "10.0.0.12:7777", "ipv4")]
    [InlineData("192.168.1.1", "192.168.1.1", "ipv4")]
    [InlineData("host: cdn.example.org", "cdn.example.org", "host")]
    [InlineData("bucket.s3.amazonaws.com", "bucket.s3.amazonaws.com", "cloud host")]
    [InlineData("firestore.googleapis.com", "firestore.googleapis.com", "cloud host")]
    public void FindsEndpointsOfEachKind(string text, string endpoint, string kind)
    {
        Assert.Equal(new[] { (endpoint, kind) }, EndpointScanner.Find(text));
    }

    [Theory]
    [InlineData("1.2.3.4.5")]
    [InlineData("v1.2.3.4")]
    [InlineData("version 2019.4.31.1")]
    [InlineData("libil2cpp.so")]
    [InlineData("Assembly-CSharp.dll")]
    [InlineData("icons/player.png")]
    [InlineData("System.IO")]
    [InlineData("UnityEngine.Networking.UnityWebRequest")]
    [InlineData("com.unity.purchasing")]
    [InlineData("org.example.app")]
    [InlineData("support@example.com")]
    [InlineData("https://")]
    public void IgnoresVersionsFileNamesNamespacesAndMail(string text)
    {
        Assert.Empty(EndpointScanner.Find(text));
    }

    [Fact]
    public void AHostInsideAUrlIsReportedOnlyAsTheUrl()
    {
        Assert.Equal(new[] { ("http://1.2.3.4:80/a", "url"), ("cdn.example.com", "host") }, EndpointScanner.Find("http://1.2.3.4:80/a and cdn.example.com"));
    }

    [Fact]
    public void TheReportSortsByEndpointThenPlaceWithOrdinalOrder()
    {
        var hits = new[]
        {
            new EndpointHit("b.example.com", "host", "native string at 0x10", []),
            new EndpointHit("B.example.com", "host", "string literal #2", ["Net.Client.Login"]),
            new EndpointHit("b.example.com", "host", "asset level0 #5", []),
        };
        Assert.Equal(
            new[] { "endpoint,kind,found in,used by", "B.example.com,host,string literal #2,Net.Client.Login", "b.example.com,host,asset level0 #5,", "b.example.com,host,native string at 0x10," },
            Lines(EndpointReport.Csv(hits)));
        var markdown = Lines(EndpointReport.Markdown(hits));
        Assert.Equal("2 endpoint(s) in 3 place(s)", markdown[2]);
        Assert.Equal("| B.example.com | host | string literal #2 | Net.Client.Login |", markdown[10]);
        Assert.Equal("| b.example.com | host | native string at 0x10 |  |", markdown[12]);
    }

    [Fact]
    public void ScanDeduplicatesNativeStringsAndAddsAssetTexts()
    {
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = Array.Empty<byte>(),
        };
        image.Strings.Add(new DetectedString(0x20, 0x20, "https://b.example.com https://b.example.com", StringEncoding.Utf8));
        image.Strings.Add(new DetectedString(0x10, 0x10, "a.example.io", StringEncoding.Utf8));
        var texts = new[] { new CppSpy.Core.Assets.AssetText("level0", 7, "MonoBehaviour", "Config", "Config", "server", "10.1.2.3", null) };
        var hits = EndpointScanner.Scan(image, null, texts, CancellationToken.None);
        Assert.Equal(
            new[] { ("10.1.2.3", "asset level0 #7 server"), ("a.example.io", "native string at 0x10"), ("https://b.example.com", "native string at 0x20") },
            hits.Select(hit => (hit.Endpoint, hit.Where)));
    }

    [Fact]
    public void AnEmptyReportSaysNoEndpointsWereFound()
    {
        Assert.Equal(new[] { "# CPPSpy network endpoints", "", "no endpoints found" }, Lines(EndpointReport.Markdown([])));
    }
}
