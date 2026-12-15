using System.Globalization;
using System.Text;

namespace CppSpy.Core.Analysis;

public sealed class BytePattern
{
    private readonly byte[] _bytes;
    private readonly bool[] _fixed;
    private readonly int _anchor;
    private readonly int _anchorLength;

    internal BytePattern(byte[] bytes, bool[] isFixed)
    {
        _bytes = bytes;
        _fixed = isFixed;
        _anchor = Array.IndexOf(isFixed, true);
        int end = _anchor;
        while (end < isFixed.Length && isFixed[end]) end++;
        _anchorLength = end - _anchor;
    }

    public int Length => _bytes.Length;

    public static Result<BytePattern> Parse(string text)
    {
        var bytes = new List<byte>();
        var isFixed = new List<bool>();
        foreach (string token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "?" || token == "??")
            {
                bytes.Add(0);
                isFixed.Add(false);
                continue;
            }
            if (token.Length % 2 != 0) return Result<BytePattern>.Fail($"bad byte '{token}' in pattern");
            for (int i = 0; i < token.Length; i += 2)
            {
                string pair = token.Substring(i, 2);
                if (pair == "??") { bytes.Add(0); isFixed.Add(false); continue; }
                if (!byte.TryParse(pair, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte value))
                    return Result<BytePattern>.Fail($"bad byte '{pair}' in pattern");
                bytes.Add(value);
                isFixed.Add(true);
            }
        }
        if (bytes.Count == 0) return Result<BytePattern>.Fail("pattern is empty");
        if (!isFixed.Contains(true)) return Result<BytePattern>.Fail("pattern has no fixed bytes");
        return Result<BytePattern>.Ok(new BytePattern(bytes.ToArray(), isFixed.ToArray()));
    }

    public bool MatchesAt(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset + _bytes.Length > data.Length) return false;
        for (int i = 0; i < _bytes.Length; i++)
            if (_fixed[i] && data[offset + i] != _bytes[i]) return false;
        return true;
    }

    public List<int> FindAll(ReadOnlySpan<byte> data, int limit = int.MaxValue, CancellationToken cancellationToken = default)
    {
        var hits = new List<int>();
        ReadOnlySpan<byte> anchor = _bytes.AsSpan(_anchor, _anchorLength);
        int from = _anchor;
        while (hits.Count < limit && from + anchor.Length <= data.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int index = data[from..].IndexOf(anchor);
            if (index < 0) break;
            int start = from + index - _anchor;
            if (start + _bytes.Length > data.Length) break;
            if (MatchesAt(data, start)) hits.Add(start);
            from += index + 1;
        }
        return hits;
    }

    public List<ulong> FindIn(BinaryImage image, int limit = int.MaxValue, CancellationToken cancellationToken = default)
    {
        var hits = new List<ulong>();
        foreach (var (address, memory) in CodeOf(image))
        {
            foreach (int offset in FindAll(memory.Span, limit - hits.Count, cancellationToken)) hits.Add(address + (ulong)offset);
            if (hits.Count >= limit) break;
        }
        return hits;
    }

    public override string ToString()
    {
        var text = new StringBuilder(_bytes.Length * 3);
        for (int i = 0; i < _bytes.Length; i++)
        {
            if (i > 0) text.Append(' ');
            text.Append(_fixed[i] ? _bytes[i].ToString("X2", CultureInfo.InvariantCulture) : "??");
        }
        return text.ToString();
    }

    internal static List<(ulong Address, ReadOnlyMemory<byte> Memory)> CodeOf(BinaryImage image)
    {
        var code = new List<(ulong, ReadOnlyMemory<byte>)>();
        var sections = image.Sections
            .Where(s => s.IsExec && s.IsAlloc && s.HasFileData && s.Size > 0 && !s.Name.StartsWith(".plt", StringComparison.Ordinal))
            .OrderBy(s => s.Addr);
        foreach (var section in sections)
            if (image.ReadAt(section.Addr, (int)Math.Min(section.Size, int.MaxValue)) is { } memory) code.Add((section.Addr, memory));
        return code;
    }
}
