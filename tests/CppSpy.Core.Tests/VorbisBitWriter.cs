namespace CppSpy.Core.Tests;

internal sealed class VorbisBitWriter
{
    private readonly List<bool> _bits = [];

    public VorbisBitWriter Write(uint value, int count)
    {
        for (int i = 0; i < count; i++) _bits.Add(((value >> i) & 1) != 0);
        return this;
    }

    public VorbisBitWriter WriteBit(bool bit)
    {
        _bits.Add(bit);
        return this;
    }

    public byte[] ToBytes()
    {
        var bytes = new byte[(_bits.Count + 7) / 8];
        for (int i = 0; i < _bits.Count; i++)
        {
            if (_bits[i]) bytes[i / 8] |= (byte)(1 << (i % 8));
        }
        return bytes;
    }
}
