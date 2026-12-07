using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class JumpTableResolver
{
    private const int MaxCases = 4096, Lookback = 32;

    public static void Resolve(BinaryImage image, Function function)
    {
        if (!image.IsArm64) return;
        function.JumpTables.Clear();
        var instructions = function.Instructions;
        var words = instructions.Select(WordOf).ToArray();
        for (int i = 0; i < words.Length; i++)
        {
            if (!A64.IsBr(words[i])) continue;
            if (TryResolve(image, function, words, i) is { } targets) function.JumpTables[instructions[i].Addr] = targets;
        }
    }

    private static IReadOnlyList<ulong>? TryResolve(BinaryImage image, Function function, uint[] words, int branch)
    {
        int addIndex = FindDef(words, branch, A64.Rn(words[branch]));
        if (addIndex < 0 || !TryAddRegisters(words[addIndex], out var add)) return null;
        var orders = add.Shift == 0 && add.ExtendBits == 64 ? new[] { (add.Rn, add.Rm), (add.Rm, add.Rn) } : new[] { (add.Rn, add.Rm) };
        foreach (var (baseReg, entryReg) in orders)
        {
            int loadIndex = FindDef(words, addIndex, entryReg);
            if (loadIndex < 0 || !TryIndexedLoad(words[loadIndex], out var load)) continue;
            if (Address(function, words, FindDef(words, addIndex, baseReg)) is not { } relativeTo) continue;
            if (Address(function, words, FindDef(words, loadIndex, load.TableReg)) is not { } tableBase) continue;
            if (CaseCount(words, loadIndex, load.IndexReg) is not { } count) continue;

            var targets = new List<ulong>(count);
            for (int i = 0; i < count; i++)
            {
                if (ReadEntry(image, tableBase + (ulong)(i * load.Size), load.Size, load.Signed) is not { } entry) return null;
                ulong target = unchecked(relativeTo + (ulong)(Extend(entry, add.ExtendBits, add.ExtendSigned) << add.Shift));
                if (!function.Contains(target) || (target & 3) != 0) return null;
                targets.Add(target);
            }
            return targets;
        }
        return null;
    }

    private static int FindDef(uint[] words, int before, int register)
    {
        for (int j = before - 1; j >= 0 && j >= before - Lookback; j--)
        {
            uint word = words[j];
            if (A64.IsBl(word) || A64.IsBlr(word) || A64.IsB(word) || A64.IsBr(word) || A64.IsRet(word)) return -1;
            if (Writes(word, register)) return j;
        }
        return -1;
    }

    private static bool Writes(uint word, int register)
    {
        if (A64.Rd(word) != register) return false;
        if (A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsTbzTbnz(word) || A64.IsBtiOrHint(word)) return false;
        if ((word & 0x0A000000) == 0x08000000)
        {
            if ((word & 0x04000000) != 0) return false;
            if ((word & 0x38000000) == 0x38000000) return ((word >> 22) & 3) != 0;
            return (word & 0x00400000) != 0;
        }
        return (word & 0x0E000000) != 0x0E000000;
    }

    private static ulong? Address(Function function, uint[] words, int index)
    {
        if (index < 0) return null;
        uint word = words[index];
        ulong address = function.Instructions[index].Addr;
        if (A64.IsAdr(word)) return A64.AdrTarget(address, word);
        if (A64.IsAdrp(word)) return A64.AdrpTarget(address, word);
        if (A64.IsAddImm64(word) && Address(function, words, FindDef(words, index, A64.Rn(word))) is { } baseAddress)
            return baseAddress + A64.AddImmValue(word);
        return null;
    }

    private static int? CaseCount(uint[] words, int loadIndex, int indexReg)
    {
        for (int j = loadIndex - 1; j >= 0 && j >= loadIndex - Lookback; j--)
        {
            uint word = words[j];
            if (A64.IsBl(word) || A64.IsBlr(word) || A64.IsRet(word)) return null;
            if ((word & 0x7F80001F) != 0x7100001F || A64.Rn(word) != indexReg) continue;
            long bound = A64.AddImmValue(word);
            for (int k = j + 1; k < loadIndex; k++)
            {
                if (!A64.IsBCond(words[k])) continue;
                long count = (words[k] & 0xF) switch
                {
                    8 or 9 => bound + 1,
                    2 or 3 => bound,
                    _ => 0,
                };
                return count is > 0 and <= MaxCases ? (int)count : null;
            }
            return null;
        }
        return null;
    }

    private static long? ReadEntry(BinaryImage image, ulong address, int size, bool signed)
    {
        if (image.ReadAt(address, size) is not { } memory || memory.Length < size) return null;
        var span = memory.Span;
        return size switch
        {
            1 => signed ? (sbyte)span[0] : span[0],
            2 => signed ? BinaryPrimitives.ReadInt16LittleEndian(span) : BinaryPrimitives.ReadUInt16LittleEndian(span),
            _ => signed ? BinaryPrimitives.ReadInt32LittleEndian(span) : BinaryPrimitives.ReadUInt32LittleEndian(span),
        };
    }

    private static long Extend(long value, int bits, bool signed)
    {
        if (bits == 64) return value;
        long masked = value & ((1L << bits) - 1);
        return signed ? A64.SignExtend((uint)masked, bits) : masked;
    }

    private readonly record struct AddOperands(int Rn, int Rm, int Shift, int ExtendBits, bool ExtendSigned);

    private static bool TryAddRegisters(uint word, out AddOperands add)
    {
        add = default;
        int rn = A64.Rn(word), rm = (int)((word >> 16) & 0x1F);
        if ((word & 0xFF200000) == 0x8B000000)
        {
            int shift = (int)((word >> 10) & 0x3F);
            if (((word >> 22) & 3) != 0 || shift > 4) return false;
            add = new AddOperands(rn, rm, shift, 64, false);
            return true;
        }
        if ((word & 0xFFE00000) == 0x8B200000)
        {
            uint option = (word >> 13) & 7;
            int shift = (int)((word >> 10) & 7);
            if (shift > 4) return false;
            add = new AddOperands(rn, rm, shift, 8 << (int)(option & 3), option >= 4);
            return true;
        }
        return false;
    }

    private readonly record struct IndexedLoad(int TableReg, int IndexReg, int Size, bool Signed);

    private static bool TryIndexedLoad(uint word, out IndexedLoad load)
    {
        load = default;
        if ((word & 0x3F200C00) != 0x38200800) return false;
        int sizeBits = (int)(word >> 30), opc = (int)((word >> 22) & 3);
        bool scaled = (word & 0x1000) != 0;
        bool signed = opc >= 2;
        if (opc == 0 || sizeBits == 3 || (sizeBits == 2 && opc == 3)) return false;
        if (sizeBits > 0 && !scaled) return false;
        load = new IndexedLoad(A64.Rn(word), (int)((word >> 16) & 0x1F), 1 << sizeBits, signed);
        return true;
    }

    private static uint WordOf(Instruction instruction) =>
        instruction.Bytes.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(instruction.Bytes) : 0;
}
