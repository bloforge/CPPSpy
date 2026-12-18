using System.Buffers.Binary;
using System.Collections.Concurrent;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

public static class ConstantSearch
{
    public const int MaxHits = 2000;

    public static List<Use> Find(BinaryImage image, ConstantQuery query, int limit = MaxHits, CancellationToken cancellationToken = default)
    {
        ArchGate.Require(image, "constant search");
        var found = new ConcurrentBag<Use>();
        var functions = image.Functions.ToArray().Where(function => !function.IsPlt && function.Size > 0).ToArray();
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        Parallel.ForEach(functions, options, function => Scan(image, function, query, found));
        return found.OrderBy(use => use.Site).Take(Math.Min(limit, MaxHits)).ToList();
    }

    private static void Scan(BinaryImage image, Function function, ConstantQuery query, ConcurrentBag<Use> found)
    {
        if (image.ReadAt(function.Addr, (int)Math.Min(function.Size, int.MaxValue)) is not { } memory) return;
        var code = memory.Span;
        for (int position = 0; position + 4 <= code.Length; position += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[position..]);
            ulong address = function.Addr + (ulong)position;
            bool matches = ConstantMatcher.MatchesSingle(word, query);
            if (!matches && position + 8 <= code.Length)
                matches = ConstantMatcher.MatchesPair(word, BinaryPrimitives.ReadUInt32LittleEndian(code[(position + 4)..]), query);
            if (!matches && A64.IsLiteralLoad(word))
                matches = image.ReadAt(A64.LdrLiteralTarget(address, word), 8) is { } pool && ConstantMatcher.MatchesLiteral(word, pool.Span, query);
            if (matches) found.Add(new Use(address, function.Addr, UseKind.Constant));
        }
    }
}
