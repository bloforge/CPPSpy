using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class SignatureMaker
{
    public const int MaxInstructions = 64;
    private const int MinFixedBytes = 8;
    private const int AdrpWindow = 4;

    private const uint Imm26 = 0x03FFFFFF;
    private const uint Imm19 = 0x00FFFFE0;
    private const uint Imm14 = 0x0007FFE0;
    private const uint AdrImm = 0x60FFFFE0;
    private const uint Imm12 = 0x003FFC00;

    public static Result<string> Create(BinaryImage image, ulong address, CancellationToken cancellationToken = default)
    {
        var code = BytePattern.CodeOf(image);
        int section = code.FindIndex(c => address >= c.Address && address < c.Address + (ulong)c.Memory.Length);
        if (section < 0) return Result<string>.Fail($"0x{address:X} is not in an executable section");

        var memory = code[section].Memory;
        int start = (int)(address - code[section].Address);
        int count = (memory.Length - start) / 4;
        if (image.FunctionAt(address) is { Size: > 0 } function && function.Addr == address) count = Math.Min(count, (int)(function.Size / 4));
        count = Math.Min(count, MaxInstructions);
        if (count == 0) return Result<string>.Fail($"no instructions at 0x{address:X}");

        var bytes = memory.Span.Slice(start, count * 4).ToArray();
        var isFixed = Mask(bytes, address);
        int length = FirstLength(isFixed);
        if (length == 0) return Result<string>.Fail($"no fixed bytes in the first {count} instructions at 0x{address:X}");

        var pattern = Pattern(bytes, isFixed, length);
        var candidates = new List<(int Section, int Offset)>();
        for (int i = 0; i < code.Count; i++)
            foreach (int offset in pattern.FindAll(code[i].Memory.Span, int.MaxValue, cancellationToken)) candidates.Add((i, offset));

        while (true)
        {
            if (candidates.Count == 1) return Result<string>.Ok(Pattern(bytes, isFixed, Trimmed(isFixed, length)).ToString());
            if (length >= bytes.Length) return Result<string>.Fail($"no unique signature within {count} instructions at 0x{address:X}");
            length += 4;
            pattern = Pattern(bytes, isFixed, length);
            var kept = new List<(int Section, int Offset)>();
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (pattern.MatchesAt(code[candidate.Section].Memory.Span, candidate.Offset)) kept.Add(candidate);
            }
            candidates = kept;
        }
    }

    internal static bool[] Mask(byte[] bytes, ulong address)
    {
        var isFixed = new bool[bytes.Length];
        var adrp = new Dictionary<int, int>();
        for (int i = 0; i * 4 < bytes.Length; i++)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
            uint varying = Varying(word, i, adrp);
            for (int b = 0; b < 4; b++) isFixed[i * 4 + b] = ((varying >> (b * 8)) & 0xFF) == 0;
        }
        return isFixed;
    }

    private static uint Varying(uint word, int index, Dictionary<int, int> adrp)
    {
        if (A64.IsAdrp(word))
        {
            adrp[A64.Rd(word)] = index;
            return AdrImm;
        }
        if (A64.IsB(word) || A64.IsBl(word)) return Imm26;
        if (A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsLiteralLoad(word)) return Imm19;
        if (A64.IsTbzTbnz(word)) return Imm14;
        if (A64.IsAdr(word)) return AdrImm;
        if (!IsAddImm(word) && !IsLoadStoreImm(word)) return 0;
        int source = A64.Rn(word);
        if (!adrp.TryGetValue(source, out int at) || index - at > AdrpWindow) return 0;
        if (A64.Rd(word) == source) adrp.Remove(source);
        return Imm12;
    }

    private static bool IsAddImm(uint word) => (word & 0x7F800000) == 0x11000000;

    private static bool IsLoadStoreImm(uint word) => (word & 0x3B000000) == 0x39000000;

    private static int FirstLength(bool[] isFixed)
    {
        int fixedBytes = 0;
        for (int length = 4; length <= isFixed.Length; length += 4)
        {
            for (int i = length - 4; i < length; i++) if (isFixed[i]) fixedBytes++;
            if (fixedBytes >= MinFixedBytes) return length;
        }
        return fixedBytes > 0 ? isFixed.Length : 0;
    }

    private static int Trimmed(bool[] isFixed, int length)
    {
        while (length > 0 && !isFixed[length - 1]) length--;
        return length;
    }

    private static BytePattern Pattern(byte[] bytes, bool[] isFixed, int length) =>
        new(bytes[..length], isFixed[..length]);
}
