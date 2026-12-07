using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

internal static class AssetTestFiles
{
    internal sealed class Writer
    {
        private readonly MemoryStream _stream = new();

        public long Length => _stream.Length;

        public Writer U16(ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
            _stream.Write(bytes);
            return this;
        }

        public Writer U32(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            _stream.Write(bytes);
            return this;
        }

        public Writer I32(int value) => U32((uint)value);

        public Writer I64(long value)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, value);
            _stream.Write(bytes);
            return this;
        }

        public Writer Byte(byte value)
        {
            _stream.WriteByte(value);
            return this;
        }

        public Writer Zeros(int count)
        {
            _stream.Write(new byte[count]);
            return this;
        }

        public Writer Str(string text)
        {
            _stream.Write(Encoding.UTF8.GetBytes(text));
            _stream.WriteByte(0);
            return this;
        }

        public Writer Prefixed(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            I32(bytes.Length);
            _stream.Write(bytes);
            return Pad4();
        }

        public Writer Raw(byte[] bytes)
        {
            _stream.Write(bytes);
            return this;
        }

        public Writer Pad4()
        {
            while (_stream.Length % 4 != 0) _stream.WriteByte(0);
            return this;
        }

        public Writer Pad16()
        {
            while (_stream.Length % 16 != 0) _stream.WriteByte(0);
            return this;
        }

        public byte[] ToArray() => _stream.ToArray();
    }

    internal static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    internal static byte[] Lz4Literal(byte[] bytes)
    {
        var output = new List<byte>();
        int count = bytes.Length;
        if (count < 15) output.Add((byte)(count << 4));
        else
        {
            output.Add(0xF0);
            int rest = count - 15;
            while (rest >= 255)
            {
                output.Add(255);
                rest -= 255;
            }
            output.Add((byte)rest);
        }
        output.AddRange(bytes);
        return output.ToArray();
    }

    internal static byte[] BuildSerialized(uint version, IReadOnlyList<(int ClassId, bool HasScriptHash)> types,
        IReadOnlyList<(long PathId, int TypeIndex, byte[] Payload)> objects, params string[] externals)
    {
        var meta = new Writer().Str("2020.3.0f1").U32(0).Byte(0).I32(types.Count);
        foreach (var type in types)
        {
            meta.I32(type.ClassId).Byte(0).U16(0xFFFF);
            if (type.HasScriptHash) meta.Zeros(16);
            meta.Zeros(16);
        }
        meta.I32(objects.Count).Pad4();
        var data = new Writer();
        foreach (var (pathId, typeIndex, payload) in objects)
        {
            data.Pad4();
            long offset = data.Length;
            data.Raw(payload);
            meta.Pad4().I64(pathId).U32((uint)offset).U32((uint)payload.Length).I32(typeIndex);
        }
        meta.I32(0).I32(externals.Length);
        foreach (string external in externals) meta.Str("").Zeros(16).I32(0).Str(external);
        meta.Str("");
        byte[] metadata = meta.ToArray();
        byte[] objectData = data.ToArray();
        long dataOffset = (20 + metadata.Length + 3) & ~3L;
        long fileSize = dataOffset + objectData.Length;

        return new Writer().U32((uint)metadata.Length).U32((uint)fileSize).U32(version).U32((uint)dataOffset).Byte(1).Zeros(3)
            .Raw(metadata).Pad4().Raw(objectData).ToArray();
    }

}
