namespace CppSpy.Core.Scripting.Apk;

internal sealed record DerNode(byte Tag, byte[] Content, byte[] Raw)
{
    public DerReader Children() => new(Content);
}

internal sealed class DerReader
{
    private readonly byte[] _data;
    private int _at;

    public DerReader(byte[] data)
    {
        _data = data;
    }

    public bool AtEnd => _at >= _data.Length;

    public DerNode Read()
    {
        int start = _at;
        byte tag = NextByte();
        int length = ReadLength();
        if (length < 0 || length > _data.Length - _at) throw new InvalidDataException("the signature is truncated");
        byte[] content = _data.AsSpan(_at, length).ToArray();
        _at += length;
        return new DerNode(tag, content, _data.AsSpan(start, _at - start).ToArray());
    }

    private byte NextByte()
    {
        if (_at >= _data.Length) throw new InvalidDataException("the signature is truncated");
        return _data[_at++];
    }

    private int ReadLength()
    {
        byte first = NextByte();
        if (first < 0x80) return first;
        int count = first & 0x7F;
        if (count == 0 || count > 4) throw new InvalidDataException("the signature has a bad length");
        int length = 0;
        for (int i = 0; i < count; i++) length = (length << 8) | NextByte();
        return length;
    }
}
