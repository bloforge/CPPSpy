using System.Buffers.Binary;
using System.Xml.Linq;
using CppSpy.Core.Manifest;
using static CppSpy.Core.Tests.AxmlTestBuilder;

namespace CppSpy.Core.Tests;

public class AxmlDecoderTests
{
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
    public void DynamicAndNullReferencesUseTheAndroidFormats()
    {
        var bytes = Build(
            Pool(false, "a", "b", "c", "node"),
            ElementStart(NoIndex, 3,
                new Attr(NoIndex, 0, NoIndex, 0x01, 0),
                new Attr(NoIndex, 1, NoIndex, 0x07, 0x7F020003),
                new Attr(NoIndex, 2, NoIndex, 0x08, 0x7F030004)),
            ElementEnd(NoIndex, 3));

        var root = AxmlDecoder.Decode(bytes).Value!.Root;

        Assert.Equal(new[] { "@null", "@0x7f020003", "?0x7f030004" }, root.Attributes.Select(a => a.Value));
    }

    [Fact]
    public void NodesWithALargerHeaderAreReadAfterTheHeader()
    {
        var element = Chunk(0x0102, 24, writer =>
        {
            writer.Write(0u);
            writer.Write(NoIndex);
            writer.Write(0xDEADBEEFDEADBEEF);
            writer.Write(NoIndex);
            writer.Write(0u);
            writer.Write((ushort)20);
            writer.Write((ushort)20);
            writer.Write((ushort)1);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write(NoIndex);
            writer.Write(1u);
            writer.Write(2u);
            writer.Write((ushort)8);
            writer.Write((byte)0);
            writer.Write((byte)0x03);
            writer.Write(2u);
        });
        var bytes = Build(Pool(false, "manifest", "package", "com.example.game"), element, ElementEnd(NoIndex, 0));

        var result = AxmlDecoder.Decode(bytes);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal("manifest", result.Value!.Root.Name);
        Assert.Equal(new[] { ("package", "com.example.game") }, result.Value.Root.Attributes.Select(a => (a.Name, a.Value)));
    }

    [Fact]
    public void ColorValuesUseHashNotation()
    {
        var bytes = Build(
            Pool(false, "a", "b", "node"),
            ElementStart(NoIndex, 2,
                new Attr(NoIndex, 0, NoIndex, 0x1C, 0x80FF0000),
                new Attr(NoIndex, 1, NoIndex, 0x1D, 0xFF00FF00)),
            ElementEnd(NoIndex, 2));

        var root = AxmlDecoder.Decode(bytes).Value!.Root;

        Assert.Equal(new[] { "#80ff0000", "#00ff00" }, root.Attributes.Select(a => a.Value));
    }

    [Fact]
    public void DimensionAndFractionValuesShowTheirUnits()
    {
        var bytes = Build(
            Pool(false, "a", "b", "c", "node"),
            ElementStart(NoIndex, 3,
                new Attr(NoIndex, 0, NoIndex, 0x05, 0x1001),
                new Attr(NoIndex, 1, NoIndex, 0x05, 0x0C02),
                new Attr(NoIndex, 2, NoIndex, 0x06, 0x40000030)),
            ElementEnd(NoIndex, 3));

        var root = AxmlDecoder.Decode(bytes).Value!.Root;

        Assert.Equal(new[] { "16dp", "12sp", "50%" }, root.Attributes.Select(a => a.Value));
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
    public void StrippedAttributeNamesComeFromTheResourceMap()
    {
        var bytes = Build(
            Pool(false, "", "", "android", AndroidUri, "manifest"),
            Chunk(0x0180, 8, writer =>
            {
                writer.Write(0x0101021Bu);
                writer.Write(0x7F010001u);
            }),
            NamespaceStart(2, 3),
            ElementStart(NoIndex, 4, new Attr(3, 0, NoIndex, 0x10, 7), new Attr(3, 1, NoIndex, 0x10, 1)),
            ElementEnd(NoIndex, 4));

        var root = AxmlDecoder.Decode(bytes).Value!.Root;

        Assert.Equal(new[] { ("android", "versionCode", "7"), ("android", "attr_7f010001", "1") }, root.Attributes.Select(a => (a.Prefix, a.Name, a.Value)));
    }

    [Fact]
    public void StrippedApplicationFlagsAreNamed()
    {
        var bytes = Build(
            Pool(false, "", "", "android", AndroidUri, "application"),
            Chunk(0x0180, 8, writer =>
            {
                writer.Write(0x010104EAu);
                writer.Write(0x01010280u);
            }),
            NamespaceStart(2, 3),
            ElementStart(NoIndex, 4, new Attr(3, 0, NoIndex, 0x12, 1), new Attr(3, 1, NoIndex, 0x12, 0)),
            ElementEnd(NoIndex, 4));

        var root = AxmlDecoder.Decode(bytes).Value!.Root;

        Assert.Equal(new[] { "extractNativeLibs", "allowBackup" }, root.Attributes.Select(a => a.Name));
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
    public void FormatDeclaresARepeatedNamespaceOnce()
    {
        var bytes = Build(
            Pool(false, "android", AndroidUri, "manifest"),
            NamespaceStart(0, 1),
            NamespaceStart(0, 1),
            ElementStart(NoIndex, 2),
            ElementEnd(NoIndex, 2));

        var result = ManifestXml.Format(bytes);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(AndroidUri, XDocument.Parse(result.Value!).Root!.Attribute(XNamespace.Xmlns + "android")!.Value);
    }

    [Fact]
    public void FormatRefusesARepeatedAttribute()
    {
        var bytes = Build(
            Pool(false, "manifest", "package", "a", "b"),
            ElementStart(NoIndex, 0, new Attr(NoIndex, 1, 2, 0, 0), new Attr(NoIndex, 1, 3, 0, 0)),
            ElementEnd(NoIndex, 0));

        Assert.Equal("manifest repeats an attribute, so it cannot be shown as xml", ManifestXml.Format(bytes).Error);
    }

    [Fact]
    public void FormatKeepsTheElementPrefix()
    {
        const string distUri = "http://schemas.android.com/apk/distribution";
        var bytes = Build(
            Pool(false, "dist", distUri, "manifest", "module"),
            NamespaceStart(0, 1),
            ElementStart(NoIndex, 2),
            ElementStart(1, 3),
            ElementEnd(1, 3),
            ElementEnd(NoIndex, 2));

        var result = ManifestXml.Format(bytes);

        Assert.True(result.IsOk, result.Error);
        Assert.Contains("<dist:module />", result.Value);
        Assert.NotNull(XDocument.Parse(result.Value!).Root!.Element(XName.Get("module", distUri)));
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
}
