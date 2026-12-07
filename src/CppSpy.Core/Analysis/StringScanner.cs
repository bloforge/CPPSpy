using System.Text;

namespace CppSpy.Core.Analysis;

public static class StringScanner
{
    public const int DefaultMinLength = 4;

    public static List<DetectedString> Scan(BinaryImage image, int minLength = DefaultMinLength)
    {
        var ranges = DataRanges(image).ToList();
        var parts = new List<DetectedString>[ranges.Count * 2];
        Parallel.For(0, parts.Length, i =>
        {
            var part = parts[i] = new List<DetectedString>();
            var (start, end) = ranges[i / 2];
            if (i % 2 == 0) ScanUtf8(image, start, end, minLength, part);
            else ScanUtf16(image, start, end, minLength, part);
        });
        var found = parts.SelectMany(part => part).ToList();
        found.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return found;
    }

    private static IEnumerable<(int Start, int End)> DataRanges(BinaryImage image)
    {
        var ranges = image.Sections
            .Where(s => s.IsAlloc && !s.IsExec && s.HasFileData && s.Size > 0 && !s.Name.StartsWith(EncryptedData.SectionName, StringComparison.Ordinal))
            .Select(s => (s.Offset, s.Size))
            .ToList();
        if (ranges.Count == 0)
            ranges = image.Segments.Where(s => s.Type == "LOAD" && s.FileSize > 0)
                .Select(s => (s.Offset, s.FileSize)).ToList();

        foreach (var (offset, size) in ranges)
        {
            if (offset >= (ulong)image.Raw.Length) continue;
            ulong end = Math.Min(offset + size, (ulong)image.Raw.Length);
            yield return ((int)offset, (int)end);
        }
    }

    private static void ScanUtf8(BinaryImage image, int start, int end, int minLength, List<DetectedString> output)
    {
        var raw = image.Raw;
        int i = start;
        while (i < end)
        {
            int runStart = i, chars = 0;
            while (i < end)
            {
                int length = Utf8CharLength(raw, i, end);
                if (length == 0) break;
                i += length;
                chars++;
            }
            if (chars >= minLength)
                output.Add(Make(image, runStart, Encoding.UTF8.GetString(raw, runStart, i - runStart), StringEncoding.Utf8));
            if (i == runStart) i++;
            else if (i < end) i++;
        }
    }

    private static void ScanUtf16(BinaryImage image, int start, int end, int minLength, List<DetectedString> output)
    {
        var raw = image.Raw;

        int i = (start + 1) & ~1;
        while (i + 1 < end)
        {
            int runStart = i;
            while (i + 1 < end && raw[i + 1] == 0 && IsPrintableAscii(raw[i])) i += 2;
            int chars = (i - runStart) / 2;
            if (chars >= minLength) output.Add(Make(image, runStart, Utf16Text(raw, runStart, chars), StringEncoding.Utf16Le));
            if (i == runStart) i += 2;
        }
    }

    private static string Utf16Text(byte[] raw, int start, int chars) =>
        string.Create(chars, (raw, start), static (text, state) =>
        {
            for (int k = 0; k < text.Length; k++) text[k] = (char)state.raw[state.start + k * 2];
        });

    private static DetectedString Make(BinaryImage image, int offset, string text, StringEncoding encoding) =>
        new(image.OffsetToVaddr((ulong)offset) ?? (ulong)offset, (ulong)offset, text, encoding);

    private static bool IsPrintableAscii(byte character) => character is >= 0x20 and <= 0x7E || character == '\t';

    private static int Utf8CharLength(byte[] raw, int index, int end)
    {
        byte leadByte = raw[index];
        if (IsPrintableAscii(leadByte)) return 1;
        if (leadByte < 0xC2 || leadByte > 0xF4) return 0;
        int length = leadByte < 0xE0 ? 2 : leadByte < 0xF0 ? 3 : 4;
        if (index + length > end) return 0;
        for (int k = 1; k < length; k++)
            if ((raw[index + k] & 0xC0) != 0x80) return 0;

        if (length == 3 && ((leadByte == 0xE0 && raw[index + 1] < 0xA0) || (leadByte == 0xED && raw[index + 1] >= 0xA0))) return 0;
        if (length == 4 && ((leadByte == 0xF0 && raw[index + 1] < 0x90) || (leadByte == 0xF4 && raw[index + 1] >= 0x90))) return 0;
        if (length == 2 && leadByte == 0xC2 && raw[index + 1] < 0xA0) return 0;
        return length;
    }
}
