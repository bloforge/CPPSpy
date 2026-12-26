using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class PltResolver
{
    private const int Window = 4;

    public static List<Function> Resolve(BinaryImage image)
    {
        var stubs = new List<Function>();
        if (image.GotSlots.Count == 0) return stubs;

        var pltSections = image.Sections.Where(s => s.Name.StartsWith(".plt", StringComparison.Ordinal) && s.HasFileData && s.Size >= 16).ToList();
        if (pltSections.Count > 0)
        {
            foreach (var section in pltSections) ScanRange(image, section.Addr, section.Size, stubs);
            return stubs;
        }

        foreach (var segment in image.Segments.Where(s => s.Type == "LOAD" && s.IsExec && s.FileSize > 0))
            ScanRange(image, segment.Addr, segment.FileSize, stubs);
        return stubs;
    }

    private static void ScanRange(BinaryImage image, ulong address, ulong size, List<Function> stubs)
    {
        if (image.ReadAt(address, (int)Math.Min(size, int.MaxValue)) is not { } memory) return;
        var code = memory.Span;
        int words = code.Length / 4;
        for (int i = 0; i < words; i++)
        {
            uint word = Word(code, i);
            if (!A64.IsAdrp(word) || A64.Rd(word) != 16) continue;

            for (int j = i + 1; j <= i + Window && j < words; j++)
            {
                uint load = Word(code, j);
                if (!A64.IsLdrImm64(load) || A64.Rn(load) != 16 || A64.Rd(load) != 17) continue;

                ulong got = A64.AdrpTarget(address + (ulong)i * 4, word) + A64.LdrImm64Offset(load);
                if (!image.GotSlots.TryGetValue(got, out var import)) break;

                ulong start = address + (ulong)i * 4;
                if (i > 0 && Word(code, i - 1) == 0xD503245F) start -= 4;
                int end = j + 1, limit = Math.Min(words, j + 1 + Window);
                while (end < limit && !A64.IsBr(Word(code, end - 1))) end++;
                if (!A64.IsBr(Word(code, end - 1))) break;
                ulong stubSize = address + (ulong)end * 4 - start;

                import.PltAddr = start;
                stubs.Add(new Function { Addr = start, Size = stubSize, Name = import.Name + "@plt", FromSymbol = true, IsPlt = true });
                i = end - 1;
                break;
            }
        }
    }

    private static uint Word(ReadOnlySpan<byte> code, int index) =>
        BinaryPrimitives.ReadUInt32LittleEndian(code[(index * 4)..]);
}
