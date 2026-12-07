using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

internal static class TextAssetEncoder
{
    public static byte[] Encode(string name, ReadOnlySpan<byte> text, bool bigEndian)
    {
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        var payload = new List<byte>(nameBytes.Length + text.Length + 16);
        AddInt(payload, nameBytes.Length, bigEndian);
        payload.AddRange(nameBytes);
        Pad4(payload);
        AddInt(payload, text.Length, bigEndian);
        payload.AddRange(text.ToArray());
        Pad4(payload);
        return payload.ToArray();
    }

    private static void AddInt(List<byte> bytes, int value, bool bigEndian)
    {
        Span<byte> field = stackalloc byte[4];
        if (bigEndian) BinaryPrimitives.WriteInt32BigEndian(field, value);
        else BinaryPrimitives.WriteInt32LittleEndian(field, value);
        bytes.AddRange(field.ToArray());
    }

    private static void Pad4(List<byte> bytes)
    {
        while (bytes.Count % 4 != 0) bytes.Add(0);
    }
}
