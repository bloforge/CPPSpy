using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Tests;

internal static class AxmlTestBuilder
{
    internal const uint NoIndex = 0xFFFFFFFF;
    internal const string AndroidUri = "http://schemas.android.com/apk/res/android";

    internal readonly record struct Attr(uint Ns, uint Name, uint Raw, byte Type, uint Data);

    internal static byte[] Build(params byte[][] chunks)
    {
        int total = 8 + chunks.Sum(c => c.Length);
        var bytes = new byte[total];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0), 0x0003);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)total);
        int at = 8;
        foreach (var chunk in chunks)
        {
            chunk.CopyTo(bytes, at);
            at += chunk.Length;
        }
        return bytes;
    }

    internal static byte[] Chunk(ushort type, ushort headerSize, Action<BinaryWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(type);
            writer.Write(headerSize);
            writer.Write(0u);
            body(writer);
        }
        var bytes = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)bytes.Length);
        return bytes;
    }

    internal static byte[] Pool(bool utf8, params string[] strings)
    {
        using var text = new MemoryStream();
        var offsets = new List<uint>();
        foreach (var value in strings)
        {
            offsets.Add((uint)text.Length);
            using var writer = new BinaryWriter(text, Encoding.UTF8, leaveOpen: true);
            if (utf8)
            {
                var encoded = Encoding.UTF8.GetBytes(value);
                writer.Write((byte)value.Length);
                writer.Write((byte)encoded.Length);
                writer.Write(encoded);
                writer.Write((byte)0);
            }
            else
            {
                writer.Write((ushort)value.Length);
                writer.Write(Encoding.Unicode.GetBytes(value));
                writer.Write((ushort)0);
            }
        }
        while (text.Length % 4 != 0) text.WriteByte(0);
        byte[] body = text.ToArray();
        uint stringsStart = (uint)(28 + 4 * strings.Length);
        return Chunk(0x0001, 28, writer =>
        {
            writer.Write((uint)strings.Length);
            writer.Write(0u);
            writer.Write(utf8 ? 0x100u : 0u);
            writer.Write(stringsStart);
            writer.Write(0u);
            foreach (var offset in offsets) writer.Write(offset);
            writer.Write(body);
        });
    }

    internal static byte[] NamespaceStart(uint prefix, uint uri) =>
        Chunk(0x0100, 16, writer =>
        {
            writer.Write(0u);
            writer.Write(NoIndex);
            writer.Write(prefix);
            writer.Write(uri);
        });

    internal static byte[] ElementStart(uint ns, uint name, params Attr[] attributes) =>
        Chunk(0x0102, 16, writer =>
        {
            writer.Write(0u);
            writer.Write(NoIndex);
            writer.Write(ns);
            writer.Write(name);
            writer.Write((ushort)20);
            writer.Write((ushort)20);
            writer.Write((ushort)attributes.Length);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            foreach (var attribute in attributes)
            {
                writer.Write(attribute.Ns);
                writer.Write(attribute.Name);
                writer.Write(attribute.Raw);
                writer.Write((ushort)8);
                writer.Write((byte)0);
                writer.Write(attribute.Type);
                writer.Write(attribute.Data);
            }
        });

    internal static byte[] ElementEnd(uint ns, uint name) =>
        Chunk(0x0103, 16, writer =>
        {
            writer.Write(0u);
            writer.Write(NoIndex);
            writer.Write(ns);
            writer.Write(name);
        });

    internal static byte[] ResourceMap(uint id) =>
        Chunk(0x0180, 8, writer => writer.Write(id));
}
