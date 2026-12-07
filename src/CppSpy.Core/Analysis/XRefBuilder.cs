using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class XRefBuilder
{
    private const int PairWindow = 8;

    public static XRefIndex Build(BinaryImage image, CancellationToken cancellationToken = default)
    {
        var index = new XRefIndex();
        var stringsByAddress = image.Strings.OrderBy(s => s.Addr).ToArray();

        foreach (var function in image.Functions.OrderBy(f => f.Addr))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (function.IsPlt || function.Size == 0) continue;
            if (image.ReadAt(function.Addr, (int)Math.Min(function.Size, int.MaxValue)) is not { } memory) continue;
            ScanFunction(image, function, memory.Span, index);
            NativeStringReferenceScanner.AddCallSiteReferences(image, function, index, stringsByAddress, memory.Span, cancellationToken);
        }
        index.Freeze();
        return index;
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
