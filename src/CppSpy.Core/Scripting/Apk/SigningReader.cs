using System.Buffers.Binary;

namespace CppSpy.Core.Scripting.Apk;

internal sealed class SigningReader
{
    private readonly byte[] _data;
    private int _at;
    private readonly int _end;

    public SigningReader(byte[] data) : this(data, 0, data.Length)
    {
    }

    private SigningReader(byte[] data, int start, int length)
    {
        _data = data;
        _at = start;
        _end = start + length;
    }

    public bool AtEnd => _at >= _end;

    public uint ReadU32()
    {
        Need(4);
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(_at));
        _at += 4;
        return value;
    }

    public ulong ReadU64()
    {
        Need(8);
        ulong value = BinaryPrimitives.ReadUInt64LittleEndian(_data.AsSpan(_at));
        _at += 8;
        return value;
    }

    public byte[] ReadBytes(long count)
    {
        Need(count);
        var bytes = _data.AsSpan(_at, (int)count).ToArray();
        _at += (int)count;
        return bytes;
    }

    public byte[] ReadLp()
    {
        int length = (int)ReadU32();
        Need(length);
        var bytes = _data.AsSpan(_at, length).ToArray();
        _at += length;
        return bytes;
    }

    public SigningReader ReadSub()
    {
        int length = (int)ReadU32();
        Need(length);
        var sub = new SigningReader(_data, _at, length);
        _at += length;
        return sub;
    }

    private void Need(long count)
    {
        if (count < 0 || _at + count > _end) throw new InvalidDataException("the signing block is truncated");
    }
}
