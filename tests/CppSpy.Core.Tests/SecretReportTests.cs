using CppSpy.Core.Analysis;
using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class SecretReportTests
{
    private static string[] Lines(string text) => text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');

    private static BinaryImage Image(params DetectedString[] strings)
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
        image.Strings.AddRange(strings);
        return image;
    }

    [Fact]
    public void AnEmptyReportSaysNoSecretsWereFound()
    {
        Assert.Equal(new[] { "CPPSpy secrets report", "no secrets found" }, Lines(SecretReport.Format(Array.Empty<(SecretSeverity, string, string, string)>())));
    }

    [Fact]
    public void EachFindingIsOneLineWithItsSeverityRuleLocationAndFullText()
    {
        var rows = new[]
        {
            (SecretSeverity.High, "Discord webhook", "binary string at 0x1A2B0", "https://discord.com/api/webhooks/1/abc"),
            (SecretSeverity.Medium, "JSON Web Token", "managed string literal #3", "eyJhbGciOiJIUzI1.payload_part.signature_part"),
        };
        Assert.Equal(
            new[]
            {
                "CPPSpy secrets report",
                "2 finding(s): 1 likely secret(s), 1 worth a look",
                "",
                "[likely secret] Discord webhook (binary string at 0x1A2B0): https://discord.com/api/webhooks/1/abc",
                "[worth a look] JSON Web Token (managed string literal #3): eyJhbGciOiJIUzI1.payload_part.signature_part",
            },
            Lines(SecretReport.Format(rows)));
    }

    [Fact]
    public void LineBreaksAndTabsInsideAFindingAreWrittenAsEscapes()
    {
        var rows = new[] { (SecretSeverity.High, "Private key", "managed string literal #0", "-----BEGIN PRIVATE KEY-----\nabc\r\n\tdef") };
        Assert.Equal(
            "[likely secret] Private key (managed string literal #0): -----BEGIN PRIVATE KEY-----\\nabc\\r\\n\\tdef",
            Lines(SecretReport.Format(rows))[^1]);
    }

    [Fact]
    public void CreateListsLikelySecretsBeforeWorthALook()
    {
        var image = Image(
            new DetectedString(0x1000, 0x1000, "eyJhbGciOiJIUzI1.payload_part.signature_part", StringEncoding.Utf8),
            new DetectedString(0x2000, 0x2000, "AKIAABCDEFGHIJKLMNOP", StringEncoding.Utf8));
        var findings = new[]
        {
            new SecretFinding("JSON Web Token", SecretSeverity.Medium, image.Strings[0]),
            new SecretFinding("AWS access key", SecretSeverity.High, image.Strings[1]),
        };
        var lines = Lines(SecretReport.Create(image, findings));
        Assert.Equal("[likely secret] AWS access key (binary string at 0x2000): AKIAABCDEFGHIJKLMNOP", lines[3]);
        Assert.Equal("[worth a look] JSON Web Token (binary string at 0x1000): eyJhbGciOiJIUzI1.payload_part.signature_part", lines[4]);
    }

    [Fact]
    public void CreateWithoutFindingsWritesTheEmptyReport()
    {
        Assert.Equal(new[] { "CPPSpy secrets report", "no secrets found" }, Lines(SecretReport.Create(Image(), Array.Empty<SecretFinding>())));
    }
}
