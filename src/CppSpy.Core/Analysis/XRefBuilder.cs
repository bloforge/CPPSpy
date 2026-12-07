using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class XRefBuilder
{
    private const int PairWindow = 8;
    private const int ChunkCount = 64;
    private const long MaxRefreshBytes = 8 << 20;

    public static XRefIndex Build(BinaryImage image, CancellationToken cancellationToken = default)
    {
        image.ChangedCode.Clear();
        var stringsByAddress = image.SortedStrings;
        var functions = image.Functions.OrderBy(f => f.Addr).ToArray();
        int chunkCount = Math.Min(Math.Max(1, functions.Length), ChunkCount);
        int chunkSize = (functions.Length + chunkCount - 1) / chunkCount;
        var parts = new XRefIndex[chunkCount];

        Parallel.For(0, chunkCount, new ParallelOptions { CancellationToken = cancellationToken }, chunk =>
        {
            var part = new XRefIndex();
            int end = Math.Min(functions.Length, (chunk + 1) * chunkSize);
            for (int i = chunk * chunkSize; i < end; i++)
                ScanInto(image, functions[i], part, stringsByAddress, cancellationToken);
            part.Freeze();
            parts[chunk] = part;
        });

        return XRefIndex.Merge(parts);
    }

    public static XRefIndex Refresh(BinaryImage image)
    {
        if (image.ChangedCode.Count == 0) return image.XRefs;
        if (image.XRefs.Count == 0 || image.ChangedCode.Any(change => image.SectionAt(change.Start)?.IsExec != true)) return Build(image);

        var ranges = image.ChangedCode.ToList();
        var affected = new List<Function>();
        for (int before = -1; before != affected.Count;)
        {
            before = affected.Count;
            ranges = Union(ranges);
            affected = image.Functions.Where(f => !f.IsPlt && f.Size > 0 && Touches(ranges, f)).ToList();
            ranges.AddRange(affected.Select(f => (f.Addr, f.End)));
        }
        ranges = Union(ranges);
        if (affected.Sum(f => (long)f.Size) > MaxRefreshBytes) return Build(image);

        image.ChangedCode.Clear();
        var part = new XRefIndex();
        foreach (var function in affected.OrderBy(f => f.Addr)) ScanInto(image, function, part, image.SortedStrings, CancellationToken.None);
        part.Freeze();
        return image.XRefs.Replace(ranges, part);
    }

    private static bool Touches(List<(ulong Start, ulong End)> ranges, Function function)
    {
        int low = 0, high = ranges.Count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (ranges[middle].End <= function.Addr) low = middle + 1;
            else high = middle;
        }
        return low < ranges.Count && ranges[low].Start < function.End;
    }

    private static List<(ulong Start, ulong End)> Union(List<(ulong Start, ulong End)> ranges)
    {
        var merged = new List<(ulong Start, ulong End)>();
        foreach (var range in ranges.OrderBy(r => r.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
            else merged.Add(range);
        }
        return merged;
    }

    private static void ScanInto(BinaryImage image, Function function, XRefIndex index, DetectedString[] stringsByAddress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (function.IsPlt || function.Size == 0) return;
        if (image.ReadAt(function.Addr, (int)Math.Min(function.Size, int.MaxValue)) is not { } memory) return;
        ScanFunction(image, function, memory.Span, index);
        NativeStringReferenceScanner.AddCallSiteReferences(image, function, index, stringsByAddress, memory.Span, cancellationToken);
    }

    private static void ScanFunction(BinaryImage image, Function function, ReadOnlySpan<byte> code, XRefIndex index)
    {
        Span<ulong> page = stackalloc ulong[32];
        Span<int> pageAt = stackalloc int[32];
        pageAt.Fill(int.MinValue);

        int words = code.Length / 4;
        for (int i = 0; i < words; i++)
        {
            ulong programCounter = function.Addr + (ulong)i * 4;
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[(i * 4)..]);

            if (A64.BranchTarget(programCounter, word) is { } target)
            {
                var kind = A64.IsBl(word) ? XRefKind.Call : XRefKind.Jump;
                index.Add(programCounter, target, kind);
            }
            else if (A64.IsAdrp(word))
            {
                int destinationRegister = A64.Rd(word);
                page[destinationRegister] = A64.AdrpTarget(programCounter, word);
                pageAt[destinationRegister] = i;
            }
            else if (A64.IsAdr(word))
            {
                AddData(image, index, programCounter, A64.AdrTarget(programCounter, word));
            }
            else if (A64.IsLiteralLoad(word))
            {
                AddData(image, index, programCounter, A64.LdrLiteralTarget(programCounter, word));
            }
            else if (A64.IsAddImm64(word) && Live(pageAt, A64.Rn(word), i))
            {
                AddData(image, index, programCounter, page[A64.Rn(word)] + A64.AddImmValue(word));
                pageAt[A64.Rn(word)] = int.MinValue;
            }
            else if ((A64.IsLdrImm64(word) || A64.IsLdrImm32(word)) && Live(pageAt, A64.Rn(word), i))
            {
                uint offset = A64.IsLdrImm64(word) ? A64.LdrImm64Offset(word) : A64.LdrImm32Offset(word);
                AddData(image, index, programCounter, page[A64.Rn(word)] + offset);
                pageAt[A64.Rn(word)] = int.MinValue;
            }
        }
    }

    private static bool Live(Span<int> pageAt, int register, int instructionIndex) => (long)instructionIndex - pageAt[register] is > 0 and <= PairWindow;

    private static void AddData(BinaryImage image, XRefIndex index, ulong source, ulong destination)
    {
        if (image.VaddrToOffset(destination) is null) return;
        index.Add(source, destination, XRefKind.Data);
    }
}
