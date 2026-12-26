using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Il2Cpp;

internal static class CodeFingerprint
{
    private const uint LowOffset = 0xFFFu << 10;

    public static ulong Compute(ReadOnlySpan<byte> code, ulong address, Func<ulong, string> nameOfCall, Func<ulong, int, string> nameOfData)
    {
        Span<ulong> pages = stackalloc ulong[32];
        uint live = 0;
        ulong hash = 14695981039346656037;
        for (int position = 0; position + 4 <= code.Length; position += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[position..]);
            ulong programCounter = address + (ulong)position;
            int destination = A64.Rd(word), source = A64.Rn(word);
            if (A64.IsB(word) || A64.IsBl(word))
            {
                ulong target = A64.BranchTarget(programCounter, word)!.Value;
                if (target >= address && target < address + (ulong)code.Length) hash = Add(hash, word);
                else hash = Add(Add(hash, word & 0xFC000000), nameOfCall(target));
                if (A64.IsBl(word)) live &= ~0x7FFFFu;
            }
            else if (A64.IsAdrp(word))
            {
                pages[destination] = A64.AdrpTarget(programCounter, word);
                live |= 1u << destination;
                hash = Add(hash, word & 0x9F00001F);
            }
            else if (A64.IsAddImm64(word) && (live >> source & 1) != 0)
            {
                hash = Add(Add(hash, word & ~LowOffset), nameOfData(pages[source] + A64.AddImmValue(word), 0));
                live &= ~(1u << destination);
            }
            else if ((word & 0x3B000000) == 0x39000000 && (live >> source & 1) != 0)
            {
                int scale = (word & 0x04800000) == 0x04800000 ? 4 : (int)(word >> 30);
                ulong offset = (ulong)((word >> 10) & 0xFFF) << scale;
                hash = Add(Add(hash, word & ~LowOffset), nameOfData(pages[source] + offset, 1 << scale));
                live = AfterWrite(word, live);
            }
            else if (A64.IsAdr(word) || A64.IsLiteralLoad(word))
            {
                bool isAdr = A64.IsAdr(word);
                ulong target = isAdr ? A64.AdrTarget(programCounter, word) : A64.LdrLiteralTarget(programCounter, word);
                hash = Add(Add(hash, word & (isAdr ? 0x9F00001F : 0xFF00001F)), nameOfData(target, isAdr ? 0 : LiteralSize(word)));
                if (isAdr || ((word & 0x04000000) == 0 && word >> 30 != 3)) live &= ~(1u << destination);
            }
            else
            {
                hash = Add(hash, word);
                live = AfterWrite(word, live);
            }
        }
        return hash;
    }

    private static uint AfterWrite(uint word, uint live)
    {
        if (IsBranchOrHint(word)) return (word & 0xFFFFFC1F) == 0xD63F0000 ? live & ~0x7FFFFu : live;
        if (IsWriteback(word)) live &= ~(1u << A64.Rn(word));
        bool isMemory = (word & 0x0A000000) == 0x08000000;
        bool isVector = (word & 0x04000000) != 0, isStore = (word & 0x00C00000) == 0;
        if (isMemory && (isVector || isStore)) return live;
        live &= ~(1u << A64.Rd(word));
        if ((word & 0x3A000000) == 0x28000000) live &= ~(1u << (int)(word >> 10 & 0x1F));
        return live;
    }

    private static bool IsBranchOrHint(uint word) => (word & 0x1C000000) == 0x14000000 && (word & 0xFFF00000) != 0xD5300000;

    private static int LiteralSize(uint word)
    {
        int opc = (int)(word >> 30);
        if ((word & 0x04000000) != 0) return opc == 3 ? 0 : 4 << opc;
        return opc switch { 0 or 2 => 4, 1 => 8, _ => 0 };
    }

    private static bool IsWriteback(uint word) => (word & 0x3B200400) == 0x38000400 || (word & 0x3A800000) == 0x28800000;

    private static ulong Add(ulong hash, uint word)
    {
        for (int shift = 0; shift < 32; shift += 8) hash = unchecked((hash ^ (word >> shift & 0xFF)) * 1099511628211);
        return hash;
    }

    private static ulong Add(ulong hash, string text)
    {
        foreach (char character in text) hash = unchecked((hash ^ character) * 1099511628211);
        return unchecked((hash ^ 0xFFFF) * 1099511628211);
    }
}
