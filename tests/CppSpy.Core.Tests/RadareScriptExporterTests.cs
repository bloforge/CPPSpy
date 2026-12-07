using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class RadareScriptExporterTests
{
    [Fact]
    public void NamesBecomeFlags()
    {
        string text = RadareScriptExporter.Lines(
            [(0x1000UL, "Player_Update", true), (0x2000UL, "Player_TypeInfo", false)],
            []);

        Assert.Equal("f sym.Player_Update @ 0x1000\nf Player_TypeInfo @ 0x2000\n", text);
    }

    [Fact]
    public void CommentsKeepTheAddressAfterTheSeekMarker()
    {
        string text = RadareScriptExporter.Lines([], [(0x3000UL, "hello world")]);

        Assert.Equal("CCu base64:aGVsbG8gd29ybGQ= @ 0x3000\n", text);
    }

    [Fact]
    public void TextThatRizinWouldReadAsCommandsIsEncoded()
    {
        string text = RadareScriptExporter.Lines([], [(0x10UL, "a > b; !c")]);

        Assert.Equal("CCu base64:YSA+IGI7ICFj @ 0x10\n", text);
    }

    [Fact]
    public void LongCommentsAreCutAt200Characters()
    {
        string text = RadareScriptExporter.Lines([], [(0x10UL, new string('x', 300))]);

        Assert.Equal("CCu base64:" + Convert.ToBase64String(Enumerable.Repeat((byte)'x', 200).ToArray()) + " @ 0x10\n", text);
    }

    [Fact]
    public void NamesKeepOnlyCharactersThatAreSafeInAFlag() =>
        Assert.Equal("f sym.a_b_c @ 0x10\n", RadareScriptExporter.Lines([(0x10UL, "a;b>c", true)], []));

    [Fact]
    public void EmptyCommentsAreSkipped()
    {
        string text = RadareScriptExporter.Lines([], [(0x10UL, "   ")]);

        Assert.Equal("", text);
    }
}
