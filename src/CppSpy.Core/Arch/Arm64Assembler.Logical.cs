using System.Numerics;

namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint LogicalImmediate(string mnemonic, Register destination, Register source, long value)
    {
        if (source.IsSp) throw new AsmException($"{mnemonic} takes a general register as its source, not sp");
        if (mnemonic == "ands" && destination.IsSp) throw new AsmException("ands cannot write sp; use a general register or xzr");
        RequireSameWidth(destination, source);
        int size = destination.Wide ? 64 : 32;
        string kind = destination.Wide ? "x" : "w";
        if (!TryBits(value, size, out ulong bits) || !TryBitmask(bits, size, out uint n, out uint immr, out uint imms))
            throw new AsmException($"immediate {value} is not a bitmask for a {kind} register; it must be one run of ones repeated across the register, such as 0xff or 0x5555");
        uint opcode = mnemonic switch { "and" => 0x12000000u, "orr" => 0x32000000u, "eor" => 0x52000000u, _ => 0x72000000u };
        return opcode | (destination.Wide ? 0x80000000u : 0) | n << 22 | immr << 16 | imms << 10 | source.Num << 5 | destination.Num;
    }

    private static bool TryBits(long value, int size, out ulong bits)
    {
        bits = (ulong)value;
        if (size == 64) return true;
        bits = (uint)value;
        return value is >= int.MinValue and <= uint.MaxValue;
    }

    private static bool TryBitmask(ulong value, int size, out uint n, out uint immr, out uint imms)
    {
        for (int element = 2; element <= size; element <<= 1)
        {
            ulong elementMask = ElementMask(element);
            ulong pattern = value & elementMask;
            if (Repeat(pattern, element, size) != value) continue;
            int ones = BitOperations.PopCount(pattern);
            if (ones == 0 || ones == element) break;
            for (int rotation = 0; rotation < element; rotation++)
            {
                if (RotateRight(ElementMask(ones), rotation, element) != pattern) continue;
                n = element == 64 ? 1u : 0u;
                immr = (uint)rotation;
                imms = (uint)((~(2 * element - 1) & 0x3F) | (ones - 1));
                return true;
            }
            break;
        }
        (n, immr, imms) = (0, 0, 0);
        return false;
    }

    private static ulong ElementMask(int bits) => bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;

    private static ulong Repeat(ulong element, int bits, int size)
    {
        ulong result = 0;
        for (int shift = 0; shift < size; shift += bits) result |= element << shift;
        return result;
    }

    private static ulong RotateRight(ulong value, int rotation, int bits) =>
        rotation == 0 ? value : ((value >> rotation) | (value << (bits - rotation))) & ElementMask(bits);
}
