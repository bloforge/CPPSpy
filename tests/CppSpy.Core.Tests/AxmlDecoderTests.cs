using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using CppSpy.Core.Manifest;

namespace CppSpy.Core.Tests;

public class AxmlDecoderTests
{
    private const uint NoIndex = 0xFFFFFFFF;
    private const string AndroidUri = "http://schemas.android.com/apk/res/android";

    private readonly record struct Attr(uint Ns, uint Name, uint Raw, byte Type, uint Data);

    [Fact]
    public void DecodesElementsAttributesAndNamespaces()
    {
        var bytes = Build(
            Pool(false, "android", AndroidUri, "manifest", "package", "com.example.game", "uses-permission", "name", "android.permission.INTERNET", "application", "debuggable", "versionCode"),
            NamespaceStart(0, 1),
            ElementStart(NoIndex, 2, new Attr(NoIndex, 3, 4, 0, 0)),
            ElementStart(NoIndex, 5, new Attr(1, 6, 7, 0, 0)),
            ElementEnd(NoIndex, 5),
            ElementStart(NoIndex, 8, new Attr(1, 9, NoIndex, 0x12, 1), new Attr(1, 10, NoIndex, 0x10, 42)),
            ElementEnd(NoIndex, 8),
            ElementEnd(NoIndex, 2));

        var result = AxmlDecoder.Decode(bytes);

        Assert.True(result.IsOk, result.Error);
        var doc = result.Value!;
        Assert.Equal(new[] { ("android", AndroidUri) }, doc.Namespaces.Select(n => (n.Prefix, n.Uri)));
        Assert.Equal("manifest", doc.Root.Name);
        Assert.Equal(new[] { ("", "package", "com.example.game") }, doc.Root.Attributes.Select(a => (a.Prefix, a.Name, a.Value)));
        Assert.Equal(2, doc.Root.Children.Count);
        var permission = doc.Root.Children[0];
        Assert.Equal("uses-permission", permission.Name);
        Assert.Equal(new[] { ("android", AndroidUri, "name", "android.permission.INTERNET") }, permission.Attributes.Select(a => (a.Prefix, a.Namespace, a.Name, a.Value)));
        var application = doc.Root.Children[1];
        Assert.Equal(new[] { ("debuggable", "true"), ("versionCode", "42") }, application.Attributes.Select(a => (a.Name, a.Value)));
    }

    [Fact]
    public void TypedValuesUseTheAndroidFormats()
    {
        var bytes = Build(
            Pool(false, "a", "b", "c", "d", "e", "f", "node"),
            ElementStart(NoIndex, 6,
                new Attr(NoIndex, 0, NoIndex, 0x01, 0x7F0E0001),
                new Attr(NoIndex, 1, NoIndex, 0x04, 0x3FC00000),
                new Attr(NoIndex, 2, NoIndex, 0x11, 0xFF00),
                new Attr(NoIndex, 3, NoIndex, 0x12, 0),
                new Attr(NoIndex, 4, NoIndex, 0x10, 0xFFFFFFFF),
                new Attr(NoIndex, 5, NoIndex, 0x02, 0x01010000)),
            ElementEnd(NoIndex, 6));

        var root = AxmlDecoder.Decode(bytes).Value!.Root;

        Assert.Equal(new[] { "@0x7f0e0001", "1.5", "0x0000ff00", "false", "-1", "?0x01010000" }, root.Attributes.Select(a => a.Value));
    }

    [Fact]
    public void ReadsUtf8StringPools()
    {
        var bytes = Build(
            Pool(true, "manifest", "package", "com.a"),
            ElementStart(NoIndex, 0, new Attr(NoIndex, 1, 2, 0, 0)),
            ElementEnd(NoIndex, 0));

        var root = AxmlDecoder.Decode(bytes).Value!.Root;

        Assert.Equal("manifest", root.Name);
        Assert.Equal("com.a", root.Attributes[0].Value);
    }

    [Fact]
    public void SkipsResourceMapChunks()
    {
        var bytes = Build(
            Pool(false, "manifest"),
            ResourceMap(0x01010003),
            ElementStart(NoIndex, 0),
            ElementEnd(NoIndex, 0));

        Assert.Equal("manifest", AxmlDecoder.Decode(bytes).Value!.Root.Name);
    }

    [Fact]
    public void RejectsInputThatIsNotBinaryXml()
    {
        var result = AxmlDecoder.Decode(new byte[] { 0x02, 0x00, 0x08, 0x00, 0x08, 0x00, 0x00, 0x00 });

        Assert.Equal("manifest is not binary xml", result.Error);
    }

    [Fact]
    public void RejectsTooShortInput()
    {
        Assert.Equal("manifest is too short", AxmlDecoder.Decode(new byte[] { 3, 0, 8 }).Error);
    }

    [Fact]
    public void RejectsFileSizeBeyondTheData()
    {
        var bytes = Build(Pool(false, "manifest"), ElementStart(NoIndex, 0), ElementEnd(NoIndex, 0));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)bytes.Length + 16);

        Assert.Equal("manifest is truncated", AxmlDecoder.Decode(bytes).Error);
    }

    [Fact]
    public void RejectsStringOffsetOutsideThePool()
    {
        var pool = Pool(false, "manifest");
        BinaryPrimitives.WriteUInt32LittleEndian(pool.AsSpan(28), 0x7FFF);
        var bytes = Build(pool, ElementStart(NoIndex, 0), ElementEnd(NoIndex, 0));

        Assert.Equal("string offset is out of range", AxmlDecoder.Decode(bytes).Error);
    }

    [Fact]
    public void RejectsStringIndexPastThePool()
    {
        var bytes = Build(Pool(false, "manifest"), ElementStart(NoIndex, 5), ElementEnd(NoIndex, 5));

        Assert.Equal("string index is out of range", AxmlDecoder.Decode(bytes).Error);
    }

    [Fact]
    public void RejectsAnUnclosedElement()
    {
        var bytes = Build(Pool(false, "manifest"), ElementStart(NoIndex, 0));

        Assert.Equal("manifest elements are not closed", AxmlDecoder.Decode(bytes).Error);
    }

    [Fact]
    public void RejectsAttributeListPastTheChunk()
    {
        var pool = Pool(false, "manifest");
        var element = ElementStart(NoIndex, 0, new Attr(NoIndex, 0, 0, 0, 0));
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(28), 2);
        var bytes = Build(pool, element, ElementEnd(NoIndex, 0));

        Assert.Equal("attribute list is out of range", AxmlDecoder.Decode(bytes).Error);
    }

    [Fact]
    public void FormatWritesXmlWithTheAndroidPrefix()
    {
        var bytes = Build(
            Pool(false, "android", AndroidUri, "manifest", "package", "com.example.game", "uses-permission", "name", "android.permission.INTERNET"),
            NamespaceStart(0, 1),
            ElementStart(NoIndex, 2, new Attr(NoIndex, 3, 4, 0, 0)),
            ElementStart(NoIndex, 5, new Attr(1, 6, 7, 0, 0)),
            ElementEnd(NoIndex, 5),
            ElementEnd(NoIndex, 2));

        var result = ManifestXml.Format(bytes);

        Assert.True(result.IsOk, result.Error);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", result.Value);
        var expected = XDocument.Parse(
            "<manifest xmlns:android=\"" + AndroidUri + "\" package=\"com.example.game\">" +
            "<uses-permission android:name=\"android.permission.INTERNET\" /></manifest>").Root!;
        Assert.True(XNode.DeepEquals(expected, XDocument.Parse(result.Value!).Root));
    }

    [Fact]
    public void FormatEscapesAttributeValues()
    {
        var bytes = Build(
            Pool(false, "manifest", "label", "a & \"b\" <c>"),
            ElementStart(NoIndex, 0, new Attr(NoIndex, 1, 2, 0, 0)),
            ElementEnd(NoIndex, 0));

        var xml = ManifestXml.Format(bytes).Value!;

        Assert.Equal("a & \"b\" <c>", XDocument.Parse(xml).Root!.Attribute("label")!.Value);
    }

    [Fact]
    public void FormatRefusesCharactersXmlCannotHold()
    {
        var bytes = Build(
            Pool(false, "manifest", "label", "bad\u0001"),
            ElementStart(NoIndex, 0, new Attr(NoIndex, 1, 2, 0, 0)),
            ElementEnd(NoIndex, 0));

        Assert.Equal("manifest has characters that XML cannot hold", ManifestXml.Format(bytes).Error);
    }

    private static byte[] Build(params byte[][] chunks)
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

    private static byte[] Chunk(ushort type, ushort headerSize, Action<BinaryWriter> body)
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

    private static byte[] Pool(bool utf8, params string[] strings)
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

    private static byte[] NamespaceStart(uint prefix, uint uri) =>
        Chunk(0x0100, 16, writer =>
        {
            writer.Write(0u);
            writer.Write(NoIndex);
            writer.Write(prefix);
            writer.Write(uri);
        });

    private static byte[] ElementStart(uint ns, uint name, params Attr[] attributes) =>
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

    private static byte[] ElementEnd(uint ns, uint name) =>
        Chunk(0x0103, 16, writer =>
        {
            writer.Write(0u);
            writer.Write(NoIndex);
            writer.Write(ns);
            writer.Write(name);
        });

    private static byte[] ResourceMap(uint id) =>
        Chunk(0x0180, 8, writer => writer.Write(id));
}
