using System.Text.Json;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class CallMapJsonTests
{
    private static BinaryImage Image()
    {
        var xRefs = new XRefIndex();
        xRefs.Add(0x1008, 0x2000, XRefKind.Call);
        xRefs.Add(0x100C, 0x3000, XRefKind.Data);
        xRefs.Add(0x2004, 0x2010, XRefKind.Jump);
        xRefs.Freeze();
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = Array.Empty<byte>(),
            Functions =
            [
                new Function { Addr = 0x2000, Size = 0x20, Name = "helper" },
                new Function { Addr = 0x1000, Size = 0x40, Name = "caller", UserName = "Game_Start" },
            ],
            Strings = [new DetectedString(0x3000, 0x3000, "hello world", StringEncoding.Utf8)],
            XRefs = xRefs,
        };
    }

    private static JsonElement Function(JsonDocument document, string address) =>
        document.RootElement.GetProperty("functions").EnumerateArray().Single(f => f.GetProperty("address").GetString() == address);

    [Fact]
    public void FunctionsAreSortedByAddress()
    {
        using var document = JsonDocument.Parse(CallMapJson.Build(Image()));

        var addresses = document.RootElement.GetProperty("functions").EnumerateArray().Select(f => f.GetProperty("address").GetString()).ToArray();

        Assert.Equal(new[] { "0x1000", "0x2000" }, addresses);
    }

    [Fact]
    public void CallerListsCalleeAndCalleeListsCaller()
    {
        using var document = JsonDocument.Parse(CallMapJson.Build(Image()));
        var caller = Function(document, "0x1000");
        var callee = Function(document, "0x2000");

        var callees = caller.GetProperty("callees").EnumerateArray().Single();
        Assert.Equal("0x2000", callees.GetProperty("address").GetString());
        Assert.Equal("helper", callees.GetProperty("name").GetString());
        Assert.Empty(caller.GetProperty("callers").EnumerateArray());

        var callers = callee.GetProperty("callers").EnumerateArray().Single();
        Assert.Equal("0x1000", callers.GetProperty("address").GetString());
        Assert.Equal("Game_Start", callers.GetProperty("name").GetString());
        Assert.Empty(callee.GetProperty("callees").EnumerateArray());
    }

    [Fact]
    public void FunctionListsTheNativeStringsItReferences()
    {
        using var document = JsonDocument.Parse(CallMapJson.Build(Image()));
        var caller = Function(document, "0x1000");

        var text = caller.GetProperty("nativeStrings").EnumerateArray().Single();
        Assert.Equal("0x3000", text.GetProperty("address").GetString());
        Assert.Equal("hello world", text.GetProperty("value").GetString());
        Assert.Equal(0x40, caller.GetProperty("size").GetInt32());
        Assert.Equal("0x1000", caller.GetProperty("rva").GetString());
        Assert.False(caller.GetProperty("managed").GetBoolean());
        Assert.Empty(Function(document, "0x2000").GetProperty("nativeStrings").EnumerateArray());
    }

    [Fact]
    public void BuildStopsWhenCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => CallMapJson.Build(Image(), cancel.Token));
    }
}
