namespace CppSpy.Core.Assets;

internal sealed class VorbisBitReader
{
    private byte[] _data = [];
    private long _bitLength;
    private int _nextByte;
    private ulong _cache;
    private int _cached;
    private long _consumed;

    public VorbisBitReader(byte[] data) => Reset(data);

    public long BitsLeft => _bitLength - _consumed;

    public void Reset(byte[] data)
    {
        _data = data;
        _bitLength = (long)data.Length * 8;
        _nextByte = 0;
        _cache = 0;
        _cached = 0;
        _consumed = 0;
    }

    public uint Read(int count)
    {
        if (count < 0 || count > 32) throw new VorbisFormatException("bit width out of range");
        if (count > BitsLeft) throw new VorbisFormatException("unexpected end of vorbis header or packet");
        if (_cached < count) Fill();
        uint value = (uint)(_cache & ((1UL << count) - 1));
        _cache >>= count;
        _cached -= count;
        _consumed += count;
        return value;
    }

    public uint Peek(int count)
    {
        if (_cached < count) Fill();
        return (uint)(_cache & ((1UL << count) - 1));
    }

    public void Consume(int count)
    {
        if (count > BitsLeft) throw new VorbisFormatException("unexpected end of vorbis header or packet");
        if (_cached < count) Fill();
        _cache >>= count;
        _cached -= count;
        _consumed += count;
    }

    public bool ReadBit()
    {
        if (BitsLeft < 1) throw new VorbisFormatException("unexpected end of vorbis header or packet");
        if (_cached < 1) Fill();
        bool bit = (_cache & 1) != 0;
        _cache >>= 1;
        _cached--;
        _consumed++;
        return bit;
    }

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
        while (bits > 0)
        {
            int step = (int)Math.Min(bits, 32);
            Consume(step);
            bits -= step;
        }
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

    private void Fill()
    {
        while (_cached <= 56 && _nextByte < _data.Length)
        {
            _cache |= (ulong)_data[_nextByte++] << _cached;
            _cached += 8;
        }
    }
}
