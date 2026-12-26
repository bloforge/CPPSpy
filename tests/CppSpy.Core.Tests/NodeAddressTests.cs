using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class NodeAddressTests
{
    [Fact]
    public void ReadsAddressOfBinaryItems()
    {
        Assert.Equal(0x1000UL, NodeAddress.Of(new Section(".text", 0x1000, 0, 0x10, "PROGBITS", "AX"), null));
        Assert.Equal(0x2000UL, NodeAddress.Of(new DetectedString(0x2000, 0, "hi", StringEncoding.Utf8), null));
        Assert.Equal(0x3000UL, NodeAddress.Of(new Bookmark(0x3000, "start", ""), null));
    }

    [Fact]
    public void UsesPltAddressForImports()
    {
        var import = new Symbol("malloc", 0, 0, SymbolKind.Function) { PltAddr = 0x4000 };
        Assert.Equal(0x4000UL, NodeAddress.Of(import, null));
    }

    [Fact]
    public void ImportWithoutAddressHasNone()
    {
        Assert.Null(NodeAddress.Of(new Symbol("free", 0, 0, SymbolKind.Function), null));
    }

    [Fact]
    public void TagsWithoutAddressHaveNone()
    {
        Assert.Null(NodeAddress.Of(new ScriptTag(3), null));
        Assert.Null(NodeAddress.Of(new MethodTag(1), null));
        Assert.Null(NodeAddress.Of(null, null));
    }
}
