namespace CppSpy.Core.Arch;

public static class A64
{
    public const uint Nop = 0xD503201F;

    public static bool IsBl(uint word) => (word & 0xFC000000) == 0x94000000;
    public static bool IsB(uint word) => (word & 0xFC000000) == 0x14000000;
    public static bool IsBCond(uint word) => (word & 0xFF000010) == 0x54000000;
    public static bool IsCbzCbnz(uint word) => (word & 0x7E000000) == 0x34000000;
    public static bool IsTbzTbnz(uint word) => (word & 0x7E000000) == 0x36000000;
    public static bool IsBr(uint word) => (word & 0xFFFFFC1F) == 0xD61F0000;
    public static bool IsBlr(uint word) => (word & 0xFFFFFC1F) == 0xD63F0000;
    public static bool IsRet(uint word) => (word & 0xFFFFFC1F) == 0xD65F0000;
    public static bool IsAdrp(uint word) => (word & 0x9F000000) == 0x90000000;
    public static bool IsAdr(uint word) => (word & 0x9F000000) == 0x10000000;
    public static bool IsAddImm64(uint word) => (word & 0xFF800000) == 0x91000000;
    public static bool IsLdrImm64(uint word) => (word & 0xFFC00000) == 0xF9400000;
    public static bool IsLdrImm32(uint word) => (word & 0xFFC00000) == 0xB9400000;
    public static bool IsLdrLiteral(uint word) => (word & 0xBF000000) == 0x18000000;
    public static bool IsLiteralLoad(uint word) => (word & 0x3B000000) == 0x18000000;
    public static bool IsBtiOrHint(uint word) => (word & 0xFFFFF01F) == 0xD503201F;

    public static int Rd(uint word) => (int)(word & 0x1F);
    public static int Rn(uint word) => (int)((word >> 5) & 0x1F);

    public static ulong? BranchTarget(ulong address, uint word)
    {
        long offset;
        if (IsB(word) || IsBl(word)) offset = SignExtend(word & 0x3FFFFFF, 26) * 4;
        else if (IsBCond(word) || IsCbzCbnz(word)) offset = SignExtend((word >> 5) & 0x7FFFF, 19) * 4;
        else if (IsTbzTbnz(word)) offset = SignExtend((word >> 5) & 0x3FFF, 14) * 4;
        else return null;
        return unchecked(address + (ulong)offset);
    }

    public static ulong AdrpTarget(ulong address, uint word)
    {
        long immediate = SignExtend(((word >> 29) & 3) | (((word >> 5) & 0x7FFFF) << 2), 21) << 12;
        return unchecked((address & ~0xFFFUL) + (ulong)immediate);
    }

    public static ulong AdrTarget(ulong address, uint word)
    {
        long immediate = SignExtend(((word >> 29) & 3) | (((word >> 5) & 0x7FFFF) << 2), 21);
        return unchecked(address + (ulong)immediate);
    }

    public static ulong LdrLiteralTarget(ulong address, uint word) =>
        unchecked(address + (ulong)(SignExtend((word >> 5) & 0x7FFFF, 19) * 4));

    public static uint AddImmValue(uint word) => ((word >> 10) & 0xFFF) << (((word >> 22) & 1) != 0 ? 12 : 0);
    public static uint LdrImm64Offset(uint word) => ((word >> 10) & 0xFFF) * 8;
    public static uint LdrImm32Offset(uint word) => ((word >> 10) & 0xFFF) * 4;

    public static long SignExtend(uint value, int bits)
    {
        long extended = value;
        long sign = 1L << (bits - 1);
        return (extended ^ sign) - sign;
    }
}
