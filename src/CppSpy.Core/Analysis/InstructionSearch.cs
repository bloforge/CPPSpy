using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class InstructionSearch
{
    private const int FirstBatch = 256;
    private const int LargestBatch = 16384;
    private const int CacheBits = 22;
    private const ulong TemplateAddress = 0x10000000;

    public static List<SearchHit> Find(BinaryImage image, string query, int limit = 500, CancellationToken cancellationToken = default)
    {
        ArchGate.Require(image, "instruction search");
        query = query.Trim();
        var hits = new List<SearchHit>();
        if (query.Length == 0 || limit <= 0) return hits;

        var functions = image.Functions.ToArray().Where(function => !function.IsPlt && function.Size > 0).OrderBy(function => function.Addr).ToArray();
        var prefixes = new ConcurrentDictionary<uint, string?>();
        var verdicts = new ulong[1 << CacheBits];
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        int start = 0;
        for (int batch = FirstBatch; start < functions.Length && hits.Count < limit; batch = Math.Min(batch * 2, LargestBatch))
        {
            int first = start;
            var found = new List<SearchHit>?[Math.Min(batch, functions.Length - start)];
            Parallel.For(0, found.Length, options, i => found[i] = Scan(image, functions[first + i], query, limit, prefixes, verdicts));
            foreach (var list in found)
                if (list is not null) hits.AddRange(list.Take(limit - hits.Count));
            start += found.Length;
        }
        return hits;
    }

    internal static string Text(uint word, ulong address)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        var instruction = Arm64Disassembler.Disassemble(bytes, address)[0];
        return $"{instruction.Mnemonic} {instruction.OpStr}";
    }

    private static List<SearchHit>? Scan(BinaryImage image, Function function, string query, int limit, ConcurrentDictionary<uint, string?> prefixes, ulong[] verdicts)
    {
        if (image.ReadAt(function.Addr, (int)Math.Min(function.Size, int.MaxValue)) is not { } memory) return null;
        var code = memory.Span;
        List<SearchHit>? hits = null;
        for (int position = 0; position + 4 <= code.Length; position += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[position..]);
            ulong address = function.Addr + (ulong)position;
            bool matches = Relative(word, address) is { } relative
                ? MatchesRelative(word, address, relative.Mask, relative.Target, query, prefixes)
                : MatchesFixed(word, query, verdicts);
            if (!matches) continue;
            (hits ??= new()).Add(new SearchHit(HitKind.Instruction, address, Text(word, address)));
            if (hits.Count >= limit) break;
        }
        return hits;
    }

    private static bool MatchesFixed(uint word, string query, ulong[] verdicts)
    {
        ref ulong slot = ref verdicts[(word * 0x9E3779B1) >> (32 - CacheBits)];
        ulong known = Volatile.Read(ref slot);
        if (known >> 2 == word && (known & 3) != 0) return (known & 3) == 2;
        bool matches = Text(word, TemplateAddress).Contains(query, StringComparison.OrdinalIgnoreCase);
        Volatile.Write(ref slot, ((ulong)word << 2) | (matches ? 2UL : 1UL));
        return matches;
    }

    private static bool MatchesRelative(uint word, ulong address, uint mask, ulong target, string query, ConcurrentDictionary<uint, string?> prefixes)
    {
        string? prefix = prefixes.GetOrAdd(word & ~mask, Prefix);
        if (prefix is null || target < 10) return Text(word, address).Contains(query, StringComparison.OrdinalIgnoreCase);
        Span<char> text = stackalloc char[prefix.Length + 16];
        prefix.CopyTo(text);
        target.TryFormat(text[prefix.Length..], out int digits, "x", CultureInfo.InvariantCulture);
        return ((ReadOnlySpan<char>)text[..(prefix.Length + digits)]).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Prefix(uint word)
    {
        string text = Text(word, TemplateAddress);
        string target = TemplateAddress.ToString("x", CultureInfo.InvariantCulture);
        return text.EndsWith("#0x" + target, StringComparison.Ordinal) ? text[..^target.Length] : null;
    }

    private static (uint Mask, ulong Target)? Relative(uint word, ulong address)
    {
        if (A64.IsAdrp(word)) return (0x60FFFFE0, A64.AdrpTarget(address, word));
        if (A64.IsAdr(word)) return (0x60FFFFE0, A64.AdrTarget(address, word));
        if ((word & 0x3B000000) == 0x18000000) return (0x00FFFFE0, A64.LdrLiteralTarget(address, word));
        if (A64.BranchTarget(address, word) is not { } target) return null;
        if (A64.IsB(word) || A64.IsBl(word)) return (0x03FFFFFF, target);
        return (A64.IsTbzTbnz(word) ? 0x0007FFE0u : 0x00FFFFE0u, target);
    }
}
