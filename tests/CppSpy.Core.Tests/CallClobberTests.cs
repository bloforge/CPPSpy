using System.Buffers.Binary;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class CallClobberTests
{
    private const ulong Base = 0x100000;

    [Fact]
    public void CallOverwritesCallerSavedRegisters()
    {
        uint[] words = { 0x94000002, 0xD65F03C0, 0xD65F03C0 };
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
        };
        var result = new Lifter(image).Lift(Base, 8);
        Assert.True(result.IsOk, result.Error);
        var call = result.Value!.Blocks.SelectMany(block => block.Stmts).OfType<CallStmt>().Single();
        var written = call.Outputs.Where(output => output.Class == RegClass.Int).Select(output => output.Reg).ToHashSet();
        for (int register = 0; register < 18; register++) Assert.Contains(register, written);
        Assert.DoesNotContain(19, written);
    }
}
