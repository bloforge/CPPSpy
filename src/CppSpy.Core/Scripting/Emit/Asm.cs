using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Scripting.Emit;

internal static class Asm
{
    public static uint Word(string text, int wordIndex)
    {
        var encoded = Arm64Assembler.Assemble(text, (ulong)wordIndex * 4);
        if (!encoded.IsOk) throw new EmitException(encoded.Error!);
        return BinaryPrimitives.ReadUInt32LittleEndian(encoded.Value!);
    }

    public static string Reg(int number, bool wide) => (wide ? "x" : "w") + number;

    public static string Fp(int number, bool single) => (single ? "s" : "d") + number;

    public static string Hex(long value) => "0x" + value.ToString("x");
}
