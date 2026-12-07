using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class RadareScriptExporterTests
{
    [Fact]
    public void FunctionsUseAfPlusAndOtherNamesUseFlags()
    {
        string text = RadareScriptExporter.Lines(
            [(0x1000UL, "Player_Update", true), (0x2000UL, "Player_TypeInfo", false)],
            []);

        Assert.Equal("af+ 0x1000 Player_Update\nf Player_TypeInfo @ 0x2000\n", text);
    }

    [Fact]
    public void CommentsKeepTheAddressAfterTheSeekMarker()
    {
        string text = RadareScriptExporter.Lines([], [(0x3000UL, "hello world")]);

        Assert.Equal("CC hello world @ 0x3000\n", text);
    }

    [Fact]
    public void CommentCharactersThatRizinReadsAsSyntaxAreReplaced()
    {
        string text = RadareScriptExporter.Lines([], [(0x10UL, "a;b@c`d\"e\n")]);

        Assert.Equal("CC a_b_c_d_e_ @ 0x10\n", text);
    }

    [Fact]
    public void LongCommentsAreCutAt200Characters()
    {
        string text = RadareScriptExporter.Lines([], [(0x10UL, new string('x', 300))]);

        Assert.Equal("CC " + new string('x', 200) + " @ 0x10\n", text);
    }

    [Fact]
    public void EmptyCommentsAreSkipped()
    {
        string text = RadareScriptExporter.Lines([], [(0x10UL, "   ")]);

        Assert.Equal("", text);
    }
}
