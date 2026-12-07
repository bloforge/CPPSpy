using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

internal sealed class CodeReferences
{
    private readonly HashSet<ulong> _slots;
    private readonly HashSet<ulong> _pages;
    private readonly Func<ulong, bool> _isCallTarget;

    public CodeReferences(IEnumerable<ulong> slots, Func<ulong, bool> isCallTarget)
    {
        _slots = slots.ToHashSet();
        _pages = _slots.Select(slot => slot & ~0xFFFUL).ToHashSet();
        _isCallTarget = isCallTarget;
    }

    public bool AnyIn(ReadOnlySpan<byte> code, ulong address)
    {
        List<ulong>? pages = null;
        for (int position = 0; position + 4 <= code.Length; position += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[position..]);
            ulong programCounter = address + (ulong)position;
            if (A64.IsBl(word) || A64.IsB(word))
            {
                if (_isCallTarget(A64.BranchTarget(programCounter, word)!.Value)) return true;
            }
            else if (A64.IsAdrp(word))
            {
                ulong page = A64.AdrpTarget(programCounter, word);
                if (_pages.Contains(page) && pages?.Contains(page) != true) (pages ??= new()).Add(page);
            }
            else if (A64.IsAdr(word) && _slots.Contains(A64.AdrTarget(programCounter, word))) return true;
            else if (A64.IsLiteralLoad(word) && _slots.Contains(A64.LdrLiteralTarget(programCounter, word))) return true;
        }
        return pages is not null && UsesSlotOn(pages, code);
    }

    private bool UsesSlotOn(List<ulong> pages, ReadOnlySpan<byte> code)
    {
        for (int position = 0; position + 4 <= code.Length; position += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[position..]);
            ulong offset;
            if (A64.IsAddImm64(word)) offset = A64.AddImmValue(word);
            else if (A64.IsLdrImm64(word)) offset = A64.LdrImm64Offset(word);
            else continue;
            foreach (ulong page in pages)
                if (_slots.Contains(page + offset)) return true;
        }
        return pages.Any(_slots.Contains);
    }
}
