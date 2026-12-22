using System.Buffers.Binary;
using System.Threading.Tasks;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class FunctionFinder
{
    private const int ChunkWords = 1 << 18;

    private sealed record CodeChunk(Section Section, ReadOnlyMemory<byte> Memory, int Start, int End);

    private const uint StpFpLrPreMask = 0xFFC07FFF, StpFpLrPre = 0xA9807BFD;

    private const uint StpFpLrOffMask = 0xFFC07FFF, StpFpLrOff = 0xA9007BFD;

    private const uint SubSpMask = 0xFF8003FF, SubSp = 0xD10003FF;
    private const uint Paciasp = 0xD503233F;
    private const int SubSpLookahead = 6;

    public static List<Function> Find(BinaryImage image) => Find(image, ChunkWords);

    internal static List<Function> Find(BinaryImage image, int chunkWords)
    {
        var execSections = image.Sections
            .Where(s => s.IsExec && s.IsAlloc && s.HasFileData && s.Size > 0 && !s.Name.StartsWith(".plt", StringComparison.Ordinal))
            .OrderBy(s => s.Addr).ToList();

        var byAddress = new Dictionary<ulong, Function>();

        foreach (var stub in PltResolver.Resolve(image)) byAddress[stub.Addr] = stub;
        if (execSections.Count == 0) return ByAddress(byAddress.Values);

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
        var scans = new List<(Section Section, ReadOnlyMemory<byte> Memory)>();
        foreach (var section in execSections)
            if (image.ReadAt(section.Addr, (int)Math.Min(section.Size, int.MaxValue)) is { } memory) scans.Add((section, memory));

        var chunks = ChunksOf(scans, chunkWords);
        var addresses = new HashSet<ulong>(byAddress.Keys);
        var found = new List<ulong>[chunks.Count];
        Parallel.For(0, chunks.Count, index => found[index] = ScanChunk(chunks[index], execSections, addresses, covered));

        var ordered = Merge(ByAddress(byAddress.Values), found.SelectMany(list => list).ToList());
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

    private static List<Function> ByAddress(IEnumerable<Function> functions)
    {
        var ordered = functions.ToList();
        ordered.Sort((left, right) => left.Addr.CompareTo(right.Addr));
        return ordered;
    }

    private static bool InAny(List<Section> sections, ulong address)
    {
        foreach (var section in sections)
            if (address >= section.Addr && address < section.Addr + section.Size) return true;
        return false;
    }

    private static List<CodeChunk> ChunksOf(List<(Section Section, ReadOnlyMemory<byte> Memory)> scans, int chunkWords)
    {
        var chunks = new List<CodeChunk>();
        foreach (var (section, memory) in scans)
        {
            int words = memory.Length / 4;
            for (int start = 0; start < words; start += chunkWords)
                chunks.Add(new CodeChunk(section, memory, start, Math.Min(words, start + chunkWords)));
        }
        return chunks;
    }

    private static List<ulong> ScanChunk(CodeChunk chunk, List<Section> execSections, HashSet<ulong> addresses, Coverage covered)
    {
        var candidates = new List<ulong>();
        var code = chunk.Memory.Span;
        int words = code.Length / 4;
        for (int i = chunk.Start; i < chunk.End; i++)
        {
            ulong instructionAddress = chunk.Section.Addr + (ulong)i * 4;
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[(i * 4)..]);

            if (IsPrologue(code, i, words, word))
                AddCandidate(candidates, addresses, covered, instructionAddress);

            if (A64.IsBl(word) && A64.BranchTarget(instructionAddress, word) is { } target && InAny(execSections, target))
                AddCandidate(candidates, addresses, covered, target);
        }
        return candidates;
    }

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

    private static void AddCandidate(List<ulong> candidates, HashSet<ulong> addresses, Coverage covered, ulong address)
    {
        if ((address & 3) != 0 || addresses.Contains(address) || covered.Contains(address)) return;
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
