using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public sealed class PtrReader
{
    private readonly BinaryImage _img;
    private readonly byte[] _raw;

    public PtrReader(BinaryImage image)
    {
        _img = image;
        _raw = image.Raw;
    }

    public BinaryImage Image => _img;

    public bool IsMapped(ulong addr, int len = 1) =>
        _img.VaddrToOffset(addr) is { } off && off + (ulong)len <= (ulong)_raw.Length && _img.VaddrToOffset(addr + (ulong)len - 1) is not null;

    private (ulong Start, ulong End)[]? _executable;

    public bool IsExecutable(ulong addr)
    {
        foreach (var (start, end) in _executable ??= ExecutableRanges(_img))
            if (addr >= start && addr < end) return true;
        return false;
    }

    private static (ulong Start, ulong End)[] ExecutableRanges(BinaryImage image)
    {
        var ranges = new List<(ulong Start, ulong End)>();
        foreach (var section in image.Sections)
            if (section.IsExec && section.IsAlloc) ranges.Add((section.Addr, section.Addr + section.Size));
        foreach (var segment in image.Segments)
            if (segment.Type == "LOAD" && segment.IsExec) ranges.Add((segment.Addr, segment.Addr + segment.MemSize));
        return ranges.ToArray();
    }

    private int Off(ulong addr, int len)
    {
        if (_img.VaddrToOffset(addr) is not { } off || off + (ulong)len > (ulong)_raw.Length)
            throw new ArgumentOutOfRangeException(nameof(addr), $"0x{addr:X} is not mapped");
        return (int)off;
    }

    public byte U8(ulong addr) => _raw[Off(addr, 1)];
    public ushort U16(ulong addr) => BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(Off(addr, 2)));
    public uint U32(ulong addr) => BinaryPrimitives.ReadUInt32LittleEndian(_raw.AsSpan(Off(addr, 4)));
    public int I32(ulong addr) => BinaryPrimitives.ReadInt32LittleEndian(_raw.AsSpan(Off(addr, 4)));
    public ulong U64(ulong addr) => BinaryPrimitives.ReadUInt64LittleEndian(_raw.AsSpan(Off(addr, 8)));

    public ulong Ptr(ulong addr) => _img.Relocations.TryGet(addr, out var pointer) ? pointer : U64(addr);

    public bool TryPtr(ulong addr, out ulong value)
    {
        value = 0;
        if (!IsMapped(addr, 8)) return false;
        value = Ptr(addr);
        return true;
    }

    public string CString(ulong addr, int max = 512)
    {
        int offset = Off(addr, 1), limit = Math.Min(_raw.Length, offset + max);
        var bytes = _raw.AsSpan(offset, Math.Max(0, limit - offset));
        int length = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(length < 0 ? bytes : bytes[..length]);
    }

    public bool LooksLikeName(ulong addr, out string name)
    {
        name = "";
        if (!IsMapped(addr, 2)) return false;
        name = CString(addr, 128);
        if (name.Length == 0) return false;
        foreach (char c in name) if (c < 0x20 || c > 0x7E) return false;
        return true;
    }
}
