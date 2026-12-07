using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class FunctionFinder
{
    private const uint StpFpLrPreMask = 0xFFC07FFF, StpFpLrPre = 0xA9807BFD;

    private const uint StpFpLrOffMask = 0xFFC07FFF, StpFpLrOff = 0xA9007BFD;

    private const uint SubSpMask = 0xFF8003FF, SubSp = 0xD10003FF;
    private const uint Paciasp = 0xD503233F;
    private const int SubSpLookahead = 6;

    public static List<Function> Find(BinaryImage image)
    {
        var execSections = image.Sections
            .Where(s => s.IsExec && s.IsAlloc && s.HasFileData && s.Size > 0 && !s.Name.StartsWith(".plt", StringComparison.Ordinal))
            .OrderBy(s => s.Addr).ToList();

        var byAddress = new SortedDictionary<ulong, Function>();

        foreach (var stub in PltResolver.Resolve(image)) byAddress[stub.Addr] = stub;
        if (execSections.Count == 0) return byAddress.Values.ToList();

        foreach (var symbol in image.DefinedSymbols)
        {
            if (symbol.Kind != SymbolKind.Function || symbol.Addr == 0) continue;
            ulong address = symbol.Addr & ~1UL;
            if (!InAny(execSections, address) || byAddress.ContainsKey(address)) continue;
            byAddress[address] = new Function { Addr = address, Size = symbol.Size, Name = symbol.Name, FromSymbol = true };
        }

        foreach (var (start, size, lsda) in EhFrameParser.Parse(image))
        {
            if (!InAny(execSections, start)) continue;
            if (byAddress.TryGetValue(start, out var known))
            {
                if (known.Size == 0) known.Size = size;
                known.Lsda = lsda;
                continue;
            }
            byAddress[start] = new Function { Addr = start, Size = size, Name = CppSpy.Core.Naming.NativeNames.Unnamed(start), Lsda = lsda };
        }

        var covered = new Coverage(byAddress.Values.Where(f => f.Size > 0));
        var candidates = new List<ulong>();
        foreach (var section in execSections)
        {
            if (image.ReadAt(section.Addr, (int)Math.Min(section.Size, int.MaxValue)) is not { } memory) continue;
            var code = memory.Span;
            int words = code.Length / 4;
            for (int i = 0; i < words; i++)
            {
                ulong instructionAddress = section.Addr + (ulong)i * 4;
                uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[(i * 4)..]);

                if (IsPrologue(code, i, words, word))
                    AddCandidate(candidates, byAddress, covered, instructionAddress);

                if (A64.IsBl(word) && A64.BranchTarget(instructionAddress, word) is { } target && InAny(execSections, target))
                    AddCandidate(candidates, byAddress, covered, target);
            }
        }

        var ordered = Merge(byAddress.Values.ToList(), candidates);
        for (int i = 0; i < ordered.Count; i++)
        {
            var function = ordered[i];
            if (function.Size != 0) continue;
            var section = execSections.First(s => function.Addr >= s.Addr && function.Addr < s.Addr + s.Size);
            ulong limit = section.Addr + section.Size;
            if (i + 1 < ordered.Count && ordered[i + 1].Addr < limit) limit = ordered[i + 1].Addr;
            function.Size = limit - function.Addr;
        }
        return ordered;
    }

    private static bool InAny(List<Section> sections, ulong address) =>
        sections.Any(s => address >= s.Addr && address < s.Addr + s.Size);

    private static List<Function> Merge(List<Function> known, List<ulong> candidates)
    {
        candidates.Sort();
        var ordered = new List<Function>(known.Count + candidates.Count);
        int next = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (i > 0 && candidates[i] == candidates[i - 1]) continue;
            while (next < known.Count && known[next].Addr < candidates[i]) ordered.Add(known[next++]);
            ordered.Add(new Function { Addr = candidates[i], Name = CppSpy.Core.Naming.NativeNames.Unnamed(candidates[i]) });
        }
        while (next < known.Count) ordered.Add(known[next++]);
        return ordered;
    }

    private static void AddCandidate(List<ulong> candidates, SortedDictionary<ulong, Function> byAddress, Coverage covered, ulong address)
    {
        if ((address & 3) != 0 || byAddress.ContainsKey(address) || covered.Contains(address)) return;
        candidates.Add(address);
    }

    private static bool IsPrologue(ReadOnlySpan<byte> code, int index, int words, uint word)
    {
        if (IsBti(word)) return true;

        if (HasProloguePrefix(code, index)) return false;

        if ((word & StpFpLrPreMask) == StpFpLrPre || word == Paciasp) return true;
        if ((word & SubSpMask) != SubSp) return false;

        for (int j = index + 1; j <= index + SubSpLookahead && j < words; j++)
        {
            uint candidate = BinaryPrimitives.ReadUInt32LittleEndian(code[(j * 4)..]);
            if ((candidate & StpFpLrOffMask) == StpFpLrOff || (candidate & StpFpLrPreMask) == StpFpLrPre) return true;
        }
        return false;
    }

    private static bool HasProloguePrefix(ReadOnlySpan<byte> code, int index)
    {
        if (index == 0) return false;

        uint previous = BinaryPrimitives.ReadUInt32LittleEndian(code[((index - 1) * 4)..]);
        if (IsBti(previous) || previous == Paciasp || (previous & SubSpMask) == SubSp) return true;

        if (index < 2) return false;
        uint beforePrevious = BinaryPrimitives.ReadUInt32LittleEndian(code[((index - 2) * 4)..]);
        return IsBti(beforePrevious) && previous == Paciasp;
    }

    private static bool IsBti(uint word) =>
        word is 0xD503245F or 0xD503249F or 0xD50324DF;

    private sealed class Coverage
    {
        private readonly ulong[] _starts, _ends;

        public Coverage(IEnumerable<Function> functions)
        {
            var sorted = functions.OrderBy(f => f.Addr).ToArray();
            _starts = sorted.Select(f => f.Addr).ToArray();
            _ends = sorted.Select(f => f.End).ToArray();
        }

        public bool Contains(ulong address)
        {
            int index = Array.BinarySearch(_starts, address);
            if (index < 0) index = ~index - 1;
            return index >= 0 && address < _ends[index];
        }
    }
}
