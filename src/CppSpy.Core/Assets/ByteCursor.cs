using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

internal sealed class ByteCursor(byte[] data, int start, int end, bool bigEndian)
{
    public byte[] Data { get; } = data;
    public int Position { get; set; } = start;
    public int End { get; } = end;
    public bool BigEndian { get; set; } = bigEndian;

    public int Remaining => End - Position;

    public void Need(long count)
    {
        if (count < 0 || count > Remaining) throw new AssetFormatException($"read of {count} bytes at 0x{Position:X} runs past the end");
    }

    public void Skip(long count)
    {
        Need(count);
        Position += (int)count;
    }

    public void Align4()
    {
        int aligned = (Position + 3) & ~3;
        if (aligned > End) throw new AssetFormatException("align runs past the end");
        Position = aligned;
    }

    public byte ReadByte()
    {
        Need(1);
        return Data[Position++];
    }

    public bool ReadBool() => ReadByte() != 0;

    public ushort ReadUInt16()
    {
        Need(2);
        var value = BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(Position, 2)) : BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(Position, 2));
        Position += 2;
        return value;
    }

    public uint ReadUInt32()
    {
        Need(4);
        var value = BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(Position, 4)) : BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(Position, 4));
        Position += 4;
        return value;
    }

    public int ReadInt32() => (int)ReadUInt32();

    public float ReadSingle() => BitConverter.Int32BitsToSingle(ReadInt32());

    public ulong ReadUInt64()
    {
        Need(8);
        var value = BigEndian ? BinaryPrimitives.ReadUInt64BigEndian(Data.AsSpan(Position, 8)) : BinaryPrimitives.ReadUInt64LittleEndian(Data.AsSpan(Position, 8));
        Position += 8;
        return value;
    }

    public long ReadInt64() => (long)ReadUInt64();

    public byte[] ReadBytes(long count)
    {
        Need(count);
        var bytes = Data.AsSpan(Position, (int)count).ToArray();
        Position += (int)count;
        return bytes;
    }

    public string ReadNullTerminated()
    {
        int terminator = Array.IndexOf(Data, (byte)0, Position, End - Position);
        if (terminator < 0) throw new AssetFormatException("string is not terminated");
        string text = Encoding.UTF8.GetString(Data, Position, terminator - Position);
        Position = terminator + 1;
        return text;
    }

    public string ReadLengthPrefixedString()
    {
        int length = ReadInt32();
        if (length < 0) throw new AssetFormatException("negative string length");
        Need(length);
        string text = Encoding.UTF8.GetString(Data, Position, length);
        Position += length;
        Align4();
        return text;
    }
}
