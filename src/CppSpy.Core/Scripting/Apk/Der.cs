using System.Globalization;

namespace CppSpy.Core.Scripting.Apk;

internal static class Der
{
    public static byte[] Tlv(byte tag, params byte[][] parts)
    {
        byte[] content = SigningBytes.Join(parts);
        return SigningBytes.Join([tag], Length(content.Length), content);
    }

    public static byte[] Sequence(params byte[][] parts) => Tlv(0x30, parts);

    public static byte[] Set(params byte[][] parts) => Tlv(0x31, parts);

    public static byte[] OctetString(byte[] bytes) => Tlv(0x04, bytes);

    public static byte[] Null() => [0x05, 0x00];

    public static byte[] Integer(int value) => Tlv(0x02, [(byte)value]);

    public static byte[] Integer(ReadOnlySpan<byte> bigEndian)
    {
        int start = 0;
        while (start < bigEndian.Length - 1 && bigEndian[start] == 0 && bigEndian[start + 1] < 0x80) start++;
        var value = bigEndian[start..].ToArray();
        if (value.Length == 0) value = [0];
        return value[0] >= 0x80 ? Tlv(0x02, [0], value) : Tlv(0x02, value);
    }

    public static byte[] Oid(string dotted)
    {
        var arcs = dotted.Split('.').Select(arc => ulong.Parse(arc, CultureInfo.InvariantCulture)).ToArray();
        var body = new List<byte> { (byte)(arcs[0] * 40 + arcs[1]) };
        foreach (ulong arc in arcs.Skip(2))
        {
            var groups = new List<byte> { (byte)(arc & 0x7F) };
            for (ulong rest = arc >> 7; rest > 0; rest >>= 7) groups.Insert(0, (byte)((rest & 0x7F) | 0x80));
            body.AddRange(groups);
        }
        return Tlv(0x06, body.ToArray());
    }

    private static byte[] Length(int length)
    {
        if (length < 0x80) return [(byte)length];
        var bytes = new List<byte>();
        for (int rest = length; rest > 0; rest >>= 8) bytes.Insert(0, (byte)rest);
        bytes.Insert(0, (byte)(0x80 | bytes.Count));
        return bytes.ToArray();
    }
}
