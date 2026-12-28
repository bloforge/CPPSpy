using System.Buffers.Binary;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class NoReturnOracleTests
{
    private const ulong Base = 0x100000;
    private const int Chain = 13;

    private static BinaryImage ChainImage()
    {
        var words = new List<uint>();
        var functions = new List<Function>();
        for (int i = 0; i < Chain - 1; i++)
        {
            functions.Add(new Function { Addr = Base + (ulong)words.Count * 4, Size = 8, Name = "f" + i });
            words.Add(0x94000002);
            words.Add(0xD65F03C0);
        }
        functions.Add(new Function { Addr = Base + (ulong)words.Count * 4, Size = 4, Name = "f" + (Chain - 1) });
        words.Add(0xD4200000);
        var raw = new byte[words.Count * 4];
        for (int i = 0; i < words.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = functions,
        };
    }

    [Fact]
    public void AnswerDoesNotDependOnWhatWasAskedBefore()
    {
        var image = ChainImage();
        ulong middle = Base + 5 * 8;
        bool fresh = new NoReturnOracle(image).IsNoReturn(middle);

        var oracle = new NoReturnOracle(image);
        oracle.IsNoReturn(Base);

        Assert.True(fresh);
        Assert.Equal(fresh, oracle.IsNoReturn(middle));
    }
}
