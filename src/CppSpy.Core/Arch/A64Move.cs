namespace CppSpy.Core.Arch;

public static class A64Move
{
    public const int MovN = 0;
    public const int MovZ = 2;
    public const int MovK = 3;

    public static bool IsMovWide(uint word) => (word & 0x1F800000) == 0x12800000 && ((word >> 29) & 3) != 1;
    public static bool Wide(uint word) => (word >> 31) != 0;
    public static int Opc(uint word) => (int)((word >> 29) & 3);
    public static int Rd(uint word) => (int)(word & 31);

    public static bool TryMovWide(uint word, ulong previous, out ulong value)
    {
        value = 0;
        if (!IsMovWide(word)) return false;
        int shift = (int)((word >> 21) & 3) * 16;
        if (!Wide(word) && shift > 16) return false;
        ulong imm = (ulong)((word >> 5) & 0xFFFF) << shift;
        ulong mask = 0xFFFFUL << shift;
        switch (Opc(word))
        {
            case MovZ: value = imm; break;
            case MovN: value = ~imm; break;
            case MovK: value = (previous & ~mask) | imm; break;
            default: return false;
        }
        if (!Wide(word)) value &= 0xFFFFFFFF;
        return true;
    }

    public static bool TryFmovImmediate(uint word, out ulong bits, out bool isDouble)
    {
        bits = 0;
        isDouble = false;
        if ((word & 0xFF201FE0) != 0x1E201000) return false;
        int ftype = (int)((word >> 22) & 3);
        if (ftype != 0 && ftype != 1) return false;
        uint imm8 = (word >> 13) & 0xFF;
        uint sign = imm8 >> 7;
        uint b6 = (imm8 >> 6) & 1;
        uint top = (imm8 >> 4) & 3;
        uint frac = imm8 & 0xF;
        isDouble = ftype == 1;
        if (!isDouble)
        {
            uint exp = ((b6 ^ 1) << 7) | ((b6 == 1 ? 0x1Fu : 0u) << 2) | top;
            bits = (sign << 31) | (exp << 23) | (frac << 19);
        }
        else
        {
            ulong exp = ((ulong)(b6 ^ 1) << 10) | ((b6 == 1 ? 0xFFul : 0ul) << 2) | top;
            bits = ((ulong)sign << 63) | (exp << 52) | ((ulong)frac << 48);
        }
        return true;
    }
}
