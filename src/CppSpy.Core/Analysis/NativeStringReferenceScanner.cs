using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

internal sealed record NativeCallArgument(int Register, ulong Value, DetectedString? String);

internal sealed record NativeCallSiteArguments(IReadOnlyList<NativeCallArgument> Arguments);

/// <summary>
/// Adds call-site cross-references for native strings passed in the AArch64
/// integer argument registers. This is deliberately a bounded, conservative
/// straight-line analysis: it records only addresses that resolve into a
/// string already found by StringScanner.
/// </summary>
internal static class NativeStringReferenceScanner
{
    private const int MaxValueAge = 64;
    private const int ArgumentRegisterCount = 8;
    private const int VolatileRegisterCount = 19;

    public static void AddCallSiteReferences(
        BinaryImage image,
        Function function,
        XRefIndex index,
        IReadOnlyList<DetectedString> strings,
        ReadOnlySpan<byte> code,
        CancellationToken cancellationToken) =>
        ScanCallSites(image, function, index, strings, code, cancellationToken, null);

    public static IReadOnlyDictionary<ulong, NativeCallSiteArguments> AnalyzeCallSiteArguments(
        BinaryImage image,
        Function function,
        IReadOnlyList<DetectedString> strings,
        ReadOnlySpan<byte> code,
        CancellationToken cancellationToken = default)
    {
        var callSites = new Dictionary<ulong, NativeCallSiteArguments>();
        ScanCallSites(image, function, null, strings, code, cancellationToken, callSites);
        return callSites;
    }

    private static void ScanCallSites(
        BinaryImage image,
        Function function,
        XRefIndex? index,
        IReadOnlyList<DetectedString> strings,
        ReadOnlySpan<byte> code,
        CancellationToken cancellationToken,
        Dictionary<ulong, NativeCallSiteArguments>? callSites)
    {
        if ((strings.Count == 0 && callSites is null) || function.Size < 4) return;

        Span<ulong> values = stackalloc ulong[31];
        Span<int> writtenAt = stackalloc int[31];
        Span<bool> known = stackalloc bool[31];
        Span<bool> scalar = stackalloc bool[31];
        Span<ulong> callStrings = stackalloc ulong[ArgumentRegisterCount];
        writtenAt.Fill(int.MinValue);

        for (int i = 0; i < code.Length / 4; i++)
        {
            if ((i & 0xFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            ulong pc = function.Addr + (ulong)i * 4;
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(code[(i * 4)..]);

            for (int register = 0; register < known.Length; register++)
            {
                if (known[register] && i - writtenAt[register] > MaxValueAge)
                {
                    known[register] = false;
                    scalar[register] = false;
                }
            }

            if (A64.IsBl(word) || A64.IsBlr(word))
            {
                int callStringCount = 0;
                List<NativeCallArgument>? arguments = callSites is null
                    ? null
                    : new List<NativeCallArgument>(ArgumentRegisterCount);

                for (int register = 0; register < ArgumentRegisterCount; register++)
                {
                    if (!known[register]) continue;
                    var detected = FindContainingString(strings, values[register]);
                    if (detected is not null)
                    {
                        bool duplicate = false;
                        for (int previous = 0; previous < callStringCount; previous++)
                            if (callStrings[previous] == detected.Addr) { duplicate = true; break; }

                        if (!duplicate)
                        {
                            callStrings[callStringCount++] = detected.Addr;
                            index?.Add(pc, detected.Addr, XRefKind.Data);
                        }
                    }

                    if (arguments is not null &&
                        (detected is not null || (scalar[register] && values[register] <= uint.MaxValue)))
                        arguments.Add(new NativeCallArgument(register, values[register], detected));
                }

                if (arguments is { Count: > 0 })
                    callSites![pc] = new NativeCallSiteArguments(arguments);

                for (int register = 0; register < VolatileRegisterCount; register++)
                {
                    known[register] = false;
                    scalar[register] = false;
                }
                continue;
            }

            if (A64.BranchTarget(pc, word) is not null || A64.IsBr(word) || A64.IsRet(word))
            {
                known.Clear();
                scalar.Clear();
                continue;
            }

            if (A64.IsAdrp(word) || A64.IsAdr(word))
            {
                int destination = A64.Rd(word);
                if (destination < 31)
                {
                    values[destination] = A64.IsAdrp(word)
                        ? A64.AdrpTarget(pc, word)
                        : A64.AdrTarget(pc, word);
                    known[destination] = true;
                    scalar[destination] = false;
                    writtenAt[destination] = i;
                }
                continue;
            }

            if (TryMoveRegister(word, out int moveDestination, out int moveSource))
            {
                if (moveDestination < 31)
                {
                    known[moveDestination] = moveSource < 31 && known[moveSource];
                    scalar[moveDestination] = moveSource < 31 && scalar[moveSource];
                    if (known[moveDestination])
                        values[moveDestination] = values[moveSource];
                    writtenAt[moveDestination] = i;
                }
                continue;
            }

            if (TryMoveWide(word, i, values, writtenAt, known, scalar))
                continue;

            if (TryAddSubImmediate(word, i, values, writtenAt, known, scalar))
                continue;

            if (TryAddSubRegister(word, i, values, writtenAt, known, scalar))
                continue;

            if (A64.IsLdrLiteral(word))
            {
                int destination = A64.Rd(word);
                ulong literalAddress = A64.LdrLiteralTarget(pc, word);
                if (((word >> 30) & 3) == 1 &&
                    TryReadStringPointer(image, strings, literalAddress, out ulong literalValue, out var literalString))
                {
                    values[destination] = literalValue;
                    known[destination] = true;
                    scalar[destination] = false;
                    writtenAt[destination] = i;
                    index?.Add(pc, literalString.Addr, XRefKind.Data);
                }
                else
                {
                    Invalidate(destination, i, writtenAt, known, scalar);
                }
                continue;
            }

            if (IsIntegerLoad(word))
            {
                int destination = A64.Rd(word);
                if (TryGetLoadSlot(word, values, known, out ulong slot) &&
                    TryReadStringPointer(image, strings, slot, out ulong loadedValue, out var loadedString))
                {
                    values[destination] = loadedValue;
                    known[destination] = true;
                    scalar[destination] = false;
                    writtenAt[destination] = i;
                    index?.Add(pc, loadedString.Addr, XRefKind.Data);
                }
                else
                {
                    Invalidate(destination, i, writtenAt, known, scalar);
                }

                if (IsIntegerPairLoad(word))
                    Invalidate((int)((word >> 10) & 0x1F), i, writtenAt, known, scalar);
                continue;
            }

            if (WritesIntegerDestination(word))
                Invalidate(A64.Rd(word), i, writtenAt, known, scalar);
        }
    }

    private static bool TryMoveRegister(uint word, out int destination, out int source)
    {
        destination = A64.Rd(word);
        source = (int)((word >> 16) & 0x1F);
        uint move = word & 0xFFE0FFE0;
        return move is 0xAA0003E0 or 0x2A0003E0;
    }

    private static bool TryMoveWide(
        uint word,
        int instructionIndex,
        Span<ulong> values,
        Span<int> writtenAt,
        Span<bool> known,
        Span<bool> scalar)
    {
        if ((word & 0x1F800000) != 0x12800000) return false;

        int destination = A64.Rd(word);
        if (destination >= 31) return true;

        bool is64Bit = (word & 0x80000000) != 0;
        int operation = (int)((word >> 29) & 3);
        int halfword = (int)((word >> 21) & 3);
        if (operation == 1 || (!is64Bit && halfword > 1))
        {
            Invalidate(destination, instructionIndex, writtenAt, known, scalar);
            return true;
        }

        ulong immediate = (word >> 5) & 0xFFFF;
        int shift = halfword * 16;
        immediate <<= shift;

        switch (operation)
        {
            case 0: // MOVN
                values[destination] = ~immediate;
                known[destination] = true;
                scalar[destination] = true;
                break;
            case 2: // MOVZ
                values[destination] = immediate;
                known[destination] = true;
                scalar[destination] = true;
                break;
            case 3: // MOVK
                if (known[destination])
                {
                    ulong mask = 0xFFFFUL << shift;
                    values[destination] = (values[destination] & ~mask) | immediate;
                }
                else
                {
                    known[destination] = false;
                    scalar[destination] = false;
                }
                break;
        }

        if (known[destination] && !is64Bit)
            values[destination] &= uint.MaxValue;

        writtenAt[destination] = instructionIndex;
        return true;
    }

    private static bool TryAddSubImmediate(
        uint word,
        int instructionIndex,
        Span<ulong> values,
        Span<int> writtenAt,
        Span<bool> known,
        Span<bool> scalar)
    {
        if ((word & 0x1F000000) != 0x11000000) return false;

        int destination = A64.Rd(word);
        int source = A64.Rn(word);
        if (destination >= 31) return true;

        bool is64Bit = (word & 0x80000000) != 0;
        ulong immediate = (word >> 10) & 0xFFF;
        if (((word >> 22) & 1) != 0) immediate <<= 12;
        bool subtract = ((word >> 30) & 1) != 0;

        if (source < 31 && known[source])
        {
            values[destination] = subtract
                ? unchecked(values[source] - immediate)
                : unchecked(values[source] + immediate);
            if (!is64Bit) values[destination] &= uint.MaxValue;
            known[destination] = true;
            scalar[destination] = scalar[source];
        }
        else
        {
            known[destination] = false;
            scalar[destination] = false;
        }

        writtenAt[destination] = instructionIndex;
        return true;
    }

    private static bool TryAddSubRegister(
        uint word,
        int instructionIndex,
        Span<ulong> values,
        Span<int> writtenAt,
        Span<bool> known,
        Span<bool> scalar)
    {
        if ((word & 0x1F200000) != 0x0B000000) return false;

        int destination = A64.Rd(word);
        int left = A64.Rn(word);
        int right = (int)((word >> 16) & 0x1F);
        if (destination >= 31) return true;

        bool is64Bit = (word & 0x80000000) != 0;
        int shiftType = (int)((word >> 22) & 3);
        int shiftAmount = (int)((word >> 10) & 0x3F);
        bool subtract = ((word >> 30) & 1) != 0;

        if (shiftType == 0 && left < 31 && right < 31 && known[left] && known[right])
        {
            ulong operand = unchecked(values[right] << shiftAmount);
            values[destination] = subtract
                ? unchecked(values[left] - operand)
                : unchecked(values[left] + operand);
            if (!is64Bit) values[destination] &= uint.MaxValue;
            known[destination] = true;
            scalar[destination] = scalar[left] && scalar[right];
        }
        else
        {
            known[destination] = false;
            scalar[destination] = false;
        }

        writtenAt[destination] = instructionIndex;
        return true;
    }

    private static bool TryGetLoadSlot(uint word, Span<ulong> values, Span<bool> known, out ulong slot)
    {
        slot = 0;
        int baseRegister = A64.Rn(word);
        if (baseRegister >= 31 || !known[baseRegister]) return false;
        if (((word >> 30) & 3) != 3 || ((word >> 22) & 3) != 1) return false;

        if ((word & 0x3B000000) == 0x39000000)
        {
            ulong immediate = (word >> 10) & 0xFFF;
            immediate <<= (int)((word >> 30) & 3);
            slot = unchecked(values[baseRegister] + immediate);
            return true;
        }

        if ((word & 0x3B200C00) == 0x38000000)
        {
            long immediate = A64.SignExtend((word >> 12) & 0x1FF, 9);
            slot = unchecked(values[baseRegister] + (ulong)immediate);
            return true;
        }

        return false;
    }

    private static bool TryReadStringPointer(
        BinaryImage image,
        IReadOnlyList<DetectedString> strings,
        ulong slot,
        out ulong pointer,
        out DetectedString detectedString)
    {
        pointer = 0;
        detectedString = null!;

        if (image.Relocations.TryGet(slot, out ulong relocatedValue) &&
            FindContainingString(strings, relocatedValue) is { } relocatedString)
        {
            pointer = relocatedValue;
            detectedString = relocatedString;
            return true;
        }

        if (image.ReadAt(slot, sizeof(ulong)) is not { Length: >= sizeof(ulong) } memory)
            return false;

        ulong rawValue = BinaryPrimitives.ReadUInt64LittleEndian(memory.Span);
        if (FindContainingString(strings, rawValue) is not { } rawString)
            return false;

        pointer = rawValue;
        detectedString = rawString;
        return true;
    }

    private static bool IsIntegerLoad(uint word)
    {
        bool generalPurposeRegister = ((word >> 26) & 1) == 0;
        bool loadOperation = ((word >> 22) & 3) != 0;
        bool singleOrIndexedLoad = (word & 0x3A000000) == 0x38000000;
        bool exclusiveLoad = (word & 0x3F000000) == 0x08000000;
        return generalPurposeRegister && loadOperation &&
            (singleOrIndexedLoad || exclusiveLoad || IsIntegerPairLoad(word));
    }

    private static bool IsIntegerPairLoad(uint word) =>
        (word & 0x3A000000) == 0x28000000 &&
        ((word >> 26) & 1) == 0 &&
        ((word >> 22) & 1) != 0;

    private static bool WritesIntegerDestination(uint word) =>
        (word & 0x1F000000) == 0x0A000000 ||
        (word & 0x1F000000) == 0x0B000000 ||
        (word & 0x1F800000) == 0x12000000 ||
        (word & 0x1F800000) == 0x13000000 ||
        (word & 0x1F800000) == 0x13800000 ||
        (word & 0x1FE00000) == 0x1A800000 ||
        (word & 0x5FE00000) == 0x5AC00000 ||
        (word & 0x5FE00000) == 0x1AC00000 ||
        (word & 0x1F000000) == 0x1B000000 ||
        (word & 0xFFF00000) == 0xD5300000;

    private static void Invalidate(
        int register,
        int instructionIndex,
        Span<int> writtenAt,
        Span<bool> known,
        Span<bool> scalar)
    {
        if (register >= 31) return;
        known[register] = false;
        scalar[register] = false;
        writtenAt[register] = instructionIndex;
    }

    private static DetectedString? FindContainingString(IReadOnlyList<DetectedString> strings, ulong address)
    {
        int low = 0, high = strings.Count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (strings[middle].Addr <= address) low = middle + 1;
            else high = middle;
        }

        if (low == 0) return null;

        ulong nearestStart = strings[low - 1].Addr;
        for (int i = low - 1; i >= 0 && strings[i].Addr == nearestStart; i--)
        {
            var candidate = strings[i];
            ulong byteLength = candidate.Encoding == StringEncoding.Utf16Le
                ? (ulong)Encoding.Unicode.GetByteCount(candidate.Text)
                : (ulong)Encoding.UTF8.GetByteCount(candidate.Text);
            if (address - candidate.Addr < byteLength)
                return candidate;
        }

        return null;
    }
}
