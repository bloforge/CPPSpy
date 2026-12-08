namespace CppSpy.Core.Assets;

internal sealed class CrunchBitReader
{
    private readonly byte[] _data;
    private readonly int _end;
    private long _bit;

    public CrunchBitReader(byte[] data, int start, int length)
    {
        _data = data;
        _end = start + length;
        _bit = (long)start * 8;
    }

    public int Bit()
    {
        long index = _bit >> 3;
        int value = index < _end ? _data[index] >> (7 - (int)(_bit & 7)) & 1 : 0;
        _bit++;
        return value;
    }

    public uint Bits(int count)
    {
        uint value = 0;
        for (int i = 0; i < count; i++) value = value << 1 | (uint)Bit();
        return value;
    }
}
