using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class MonoBehaviourReaderTests
{
    private static readonly AssetType Int = AssetType.Primitive(AssetKind.I32, "int");
    private static readonly AssetType Short = AssetType.Primitive(AssetKind.I16, "short");
    private static readonly AssetType Bool = AssetType.Primitive(AssetKind.Bool, "bool");
    private static readonly AssetType Byte = AssetType.Primitive(AssetKind.U8, "byte");
    private static readonly AssetType Str = AssetType.Primitive(AssetKind.String, "string");

    private static AssetType Object(string name, params AssetField[] fields) => AssetType.Struct(name, fields);

    private static AssetValue Read(AssetType type, byte[] data, bool bigEndian = false)
    {
        var reader = new AssetLayoutReader(data, bigEndian);
        return reader.ReadObject("root", type);
    }

    private static AssetValue Child(AssetValue parent, string name) => parent.Children!.Single(child => child.Name == name);

    [Fact]
    public void AlignsAfterStringsAndShortsAndKeepsEveryValue()
    {
        var type = Object("T", new AssetField("a", Int), new AssetField("s", Str), new AssetField("b", Short), new AssetField("c", Int));
        var data = new byte[] { 0x04, 0x03, 0x02, 0x01, 0x02, 0x00, 0x00, 0x00, 0x61, 0x62, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00 };

        var root = Read(type, data);

        Assert.Empty(root.Notes!);
        Assert.Equal(0x01020304, Child(root, "a").Value);
        Assert.Equal("ab", Child(root, "s").Value);
        Assert.Equal((short)5, Child(root, "b").Value);
        Assert.Equal(7, Child(root, "c").Value);
    }

    [Fact]
    public void AlignsAfterABoolAndAByte()
    {
        var type = Object("T", new AssetField("x", Bool), new AssetField("y", Byte), new AssetField("z", Int));
        var data = new byte[] { 0x01, 0x00, 0x00, 0x00, 0x09, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x00, 0x00 };

        var root = Read(type, data);

        Assert.Equal(true, Child(root, "x").Value);
        Assert.Equal((byte)9, Child(root, "y").Value);
        Assert.Equal(10, Child(root, "z").Value);
    }

    [Fact]
    public void KeepsTheAlignmentOfFieldsInsideArrayElements()
    {
        var element = Object("E", new AssetField("on", Bool), new AssetField("n", Int));
        var type = Object("T", new AssetField("items", AssetType.ArrayOf(element)));
        var data = new byte[] { 2, 0, 0, 0, 1, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0, 6, 0, 0, 0 };

        var root = Read(type, data);

        Assert.Empty(root.Notes!);
        Assert.Equal(new object?[] { 5, 6 }, Child(root, "items").Children!.Select(item => Child(item, "n").Value));
    }

    [Fact]
    public void ReadsALoneColor32AsFourBytes()
    {
        var color = AssetType.Struct("UnityEngine.Color32", new AssetField("r", Byte), new AssetField("g", Byte), new AssetField("b", Byte), new AssetField("a", Byte));

        var root = Read(Object("T", new AssetField("color", color), new AssetField("n", Int)), new byte[] { 1, 2, 3, 4, 9, 0, 0, 0 });

        Assert.Empty(root.Notes!);
        Assert.Equal((byte)4, Child(Child(root, "color"), "a").Value);
        Assert.Equal(9, Child(root, "n").Value);
    }

    [Fact]
    public void ReadsBigEndianValues()
    {
        var root = Read(Object("T", new AssetField("a", Int)), new byte[] { 0x01, 0x02, 0x03, 0x04 }, bigEndian: true);

        Assert.Equal(0x01020304, Child(root, "a").Value);
    }

    [Fact]
    public void ReadsPPtrAsFileIdAndPathId()
    {
        var type = Object("T", new AssetField("ref", new AssetType(AssetKind.PPtr, "UnityEngine.Object", AssetType.NoFields)));
        var data = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x02, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

        var root = Read(type, data);
        var value = Child(root, "ref").Value as Dictionary<string, object?>;

        Assert.Equal(-1, value!["fileId"]);
        Assert.Equal(258L, value["pathId"]);
    }

    [Fact]
    public void StopsWithANoteWhenTheDataEndsInsideAValue()
    {
        var type = Object("T", new AssetField("a", Int), new AssetField("b", Int));

        var root = Read(type, new byte[] { 0x01, 0x00, 0x00, 0x00, 0x02, 0x00 });

        Assert.Single(root.Children!);
        Assert.Equal(1, Child(root, "a").Value);
        var note = Assert.Single(root.Notes!);
        Assert.Contains("offset 4", note);
        Assert.Contains("needs 4 bytes", note);
    }

    [Fact]
    public void RejectsAnArrayLongerThanTheBytesLeft()
    {
        var type = Object("T", new AssetField("items", AssetType.ArrayOf(Int)));
        var data = new byte[] { 0xE8, 0x03, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00 };

        var root = Read(type, data);

        Assert.Empty(root.Children!);
        Assert.Contains(root.Notes!, note => note.Contains("array length 1000", StringComparison.Ordinal));
    }

    [Fact]
    public void RejectsAStringLongerThanTheBytesLeft()
    {
        var type = Object("T", new AssetField("s", Str));
        var root = Read(type, new byte[] { 0x10, 0x00, 0x00, 0x00, 0x61 });

        Assert.Empty(root.Children!);
        Assert.Contains(root.Notes!, note => note.Contains("string length 16", StringComparison.Ordinal));
    }

    [Fact]
    public void StopsAtAFieldWithNoKnownLayoutAndKeepsEarlierFields()
    {
        var unknown = new AssetType(AssetKind.Unknown, "Foo.Bar", AssetType.NoFields);
        var type = Object("T", new AssetField("a", Int), new AssetField("u", unknown), new AssetField("c", Int));

        var root = Read(type, new byte[] { 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00 });

        Assert.Single(root.Children!);
        Assert.Contains(root.Notes!, note => note.Contains("Foo.Bar", StringComparison.Ordinal) && note.Contains("offset 4", StringComparison.Ordinal));
    }

    [Fact]
    public void StopsAtTheDepthLimit()
    {
        AssetType type = Int;
        for (int i = 0; i < AssetLayoutReader.MaxDepth + 3; i++) type = Object("N" + i, new AssetField("inner", type));

        var root = Read(type, new byte[64]);

        Assert.Contains(root.Notes!, note => note.Contains("depth limit", StringComparison.Ordinal));
    }

    [Fact]
    public void WritesIndentedJsonWithNotes()
    {
        var type = Object("T", new AssetField("a", Int), new AssetField("s", Str));
        var root = Read(type, new byte[] { 0x05, 0x00, 0x00, 0x00, 0x09, 0x00 });

        string json = MonoBehaviourReader.WriteJson(root);

        Assert.Contains("\"a\": 5", json);
        Assert.Contains("\"notes\"", json);
        Assert.Contains("\n", json);
    }

    [Fact]
    public void PacksSmallArrayElementsAndAlignsOnlyAfterTheArray()
    {
        var type = Object("T", new AssetField("items", AssetType.ArrayOf(Byte)), new AssetField("z", Int));
        var data = new byte[] { 0x03, 0x00, 0x00, 0x00, 0x01, 0x02, 0x03, 0x00, 0x0A, 0x00, 0x00, 0x00 };

        var root = Read(type, data);

        Assert.Empty(root.Notes!);
        var items = Child(root, "items").Children!;
        Assert.Equal(new byte[] { 1, 2, 3 }, items.Select(item => (byte)item.Value!).ToArray());
        Assert.Equal(10, Child(root, "z").Value);
    }

    [Fact]
    public void PacksColor32ElementsInAnArray()
    {
        var color32 = AssetType.Struct("UnityEngine.Color32", new AssetField("r", Byte), new AssetField("g", Byte), new AssetField("b", Byte), new AssetField("a", Byte));
        var type = Object("T", new AssetField("colors", AssetType.ArrayOf(color32)), new AssetField("z", Int));
        var data = new byte[] { 0x02, 0x00, 0x00, 0x00, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80, 0x07, 0x00, 0x00, 0x00 };

        var root = Read(type, data);

        var first = Child(root, "colors").Children![0];
        Assert.Equal((byte)0x40, Child(first, "a").Value);
        var second = Child(root, "colors").Children![1];
        Assert.Equal((byte)0x50, Child(second, "r").Value);
        Assert.Equal(7, Child(root, "z").Value);
    }

    [Fact]
    public void ReadsAnEnumWithItsUnderlyingShortSize()
    {
        var enumType = new AssetType(AssetKind.I16, "Mode", AssetType.NoFields);
        var type = Object("T", new AssetField("mode", enumType), new AssetField("c", Int));
        var data = new byte[] { 0xFE, 0xFF, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00 };

        var root = Read(type, data);

        Assert.Equal((short)-2, Child(root, "mode").Value);
        Assert.Equal(7, Child(root, "c").Value);
    }

    [Fact]
    public void NotesBytesLeftAfterTheLastFieldWhenMoreThanThree()
    {
        var root = Read(Object("T", new AssetField("a", Int)), new byte[10]);

        Assert.Contains(root.Notes!, note => note.Contains("6 bytes left after the last field", StringComparison.Ordinal));
    }

    [Fact]
    public void DoesNotNoteThreeOrFewerTrailingBytes()
    {
        var root = Read(Object("T", new AssetField("a", Int)), new byte[7]);

        Assert.Empty(root.Notes!);
    }
}
