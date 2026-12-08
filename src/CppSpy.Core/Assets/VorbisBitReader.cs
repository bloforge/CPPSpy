namespace CppSpy.Core.Assets;

internal sealed class VorbisBitReader
{
    private readonly byte[] _data;
    private readonly long _bitLength;
    private long _position;

    public VorbisBitReader(byte[] data)
    {
        _data = data;
        _bitLength = (long)data.Length * 8;
    }

    public long BitsLeft => _bitLength - _position;

    public uint Read(int count)
    {
        if (count < 0 || count > 32) throw new VorbisFormatException("bit width out of range");
        if (count > BitsLeft) throw new VorbisFormatException("unexpected end of vorbis header or packet");
        uint value = 0;
        for (int i = 0; i < count; i++)
        {
            int bit = (_data[_position >> 3] >> (int)(_position & 7)) & 1;
            value |= (uint)bit << i;
            _position++;
        }
        return value;
    }

    public bool ReadBit() => Read(1) != 0;

    public int ReadInt(int count) => (int)Read(count);

    public float ReadFloat32()
    {
        uint raw = Read(32);
        int mantissa = (int)(raw & 0x1fffff);
        int exponent = (int)((raw & 0x7fe00000) >> 21);
        if ((raw & 0x80000000) != 0) mantissa = -mantissa;
        return (float)Math.ScaleB((double)mantissa, exponent - 788);
    }

    public void Skip(long bits)
    {
        if (bits < 0 || bits > BitsLeft) throw new VorbisFormatException("unexpected end of vorbis header or packet");
        _position += bits;
    }

    public static int Ilog(uint value)
    {
        int bits = 0;
        while (value != 0)
        {
            bits++;
            value >>= 1;
        }
        return bits;
    }
}
