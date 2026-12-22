using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Runtime;

public static class MetadataInitProbe
{
    private const int MethodLimit = 4000;
    private const int MethodWords = 64;
    private const int VotesNeeded = 4;

    public static ulong? Find(Il2CppProgram program, IReadOnlySet<ulong> slots)
    {
        var votes = new Dictionary<ulong, int>();
        int read = 0;
        foreach (var method in program.Methods)
        {
            if (method.Address == 0) continue;
            if (++read > MethodLimit) break;
            if (program.Image.ReadAt(method.Address, MethodWords * 4) is { } code) Count(program.Image, method.Address, code.Span, slots, votes);
        }
        if (votes.Count == 0) return null;
        var (address, count) = votes.MaxBy(vote => vote.Value);
        return count >= VotesNeeded && count * 2 > votes.Values.Sum() ? address : null;
    }

    internal static void Count(BinaryImage image, ulong address, ReadOnlySpan<byte> code, IReadOnlySet<ulong> slots, Dictionary<ulong, int> votes)
    {
        Span<ulong> registers = stackalloc ulong[32];
        registers.Clear();
        for (int i = 0; i + 4 <= code.Length; i += 4)
        {
            ulong pc = address + (ulong)i;
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[i..]);
            if (A64.IsRet(word) || A64.IsB(word)) return;
            if (A64.IsBl(word))
            {
                if (slots.Contains(registers[0]) && A64.BranchTarget(pc, word) is { } target) votes[target] = votes.GetValueOrDefault(target) + 1;
                registers[..19].Clear();
                continue;
            }
            int destination = A64.Rd(word), source = A64.Rn(word);
            if (A64.IsAdrp(word)) registers[destination] = A64.AdrpTarget(pc, word);
            else if (A64.IsAddImm64(word) && registers[source] != 0) registers[destination] = registers[source] + A64.AddImmValue(word);
            else if (A64.IsLdrImm64(word) && registers[source] != 0) registers[destination] = image.Relocations.TryGet(registers[source] + A64.LdrImm64Offset(word), out ulong value) ? value : 0;
            else if ((word & 0xFFE0FFE0) == 0xAA0003E0) registers[destination] = registers[(int)((word >> 16) & 31)];
            else if (!A64.IsBCond(word) && !A64.IsCbzCbnz(word) && !A64.IsTbzTbnz(word) && destination != 31) registers[destination] = 0;
        }
    }
}
