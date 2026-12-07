using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TreeValueReaderTests
{
    private const int Align = 0x4000;

    [Fact]
    public void BoolsStayPackedUntilTheFlaggedNode()
    {
        var tree = new TypeTree([
            Node(0, "Base", "Root"),
            Node(1, "bool", "a"),
            Node(1, "bool", "b"),
            Node(1, "bool", "c", Align),
            Node(1, "int", "m_I"),
        ]);
        byte[] bytes = [0x01, 0x00, 0x01, 0x00, 0x07, 0x00, 0x00, 0x00];

        var root = Read(tree, bytes);

        Assert.Equal(true, Child(root, "a").Value);
        Assert.Equal(false, Child(root, "b").Value);
        Assert.Equal(true, Child(root, "c").Value);
        Assert.Equal(7, Child(root, "m_I").Value);
        Assert.Empty(root.Notes!);
    }

    [Fact]
    public void BoolsWithoutTheFlagAreNotPadded()
    {
        var tree = new TypeTree([
            Node(0, "Base", "Root"),
            Node(1, "bool", "a"),
            Node(1, "bool", "b"),
            Node(1, "bool", "c"),
            Node(1, "int", "m_I"),
        ]);
        byte[] bytes = [0x01, 0x00, 0x01, 0x00, 0x07, 0x00, 0x00];

        var root = Read(tree, bytes);

        Assert.Equal(0x0700, Child(root, "m_I").Value);
        Assert.Empty(root.Notes!);
    }

    [Fact]
    public void VectorOfBytesWithoutTheArrayFlagIsPacked()
    {
        var tree = VectorTree(arrayFlag: 0, withAfter: false);
        byte[] bytes = [0x03, 0x00, 0x00, 0x00, 0xAA, 0xBB, 0xCC];

        var root = Read(tree, bytes);

        Assert.Equal(new object?[] { (byte)0xAA, (byte)0xBB, (byte)0xCC }, Child(root, "m_Bytes").Children!.Select(child => child.Value).ToArray());
        Assert.Empty(root.Notes!);
    }

    [Fact]
    public void VectorOfBytesWithTheArrayFlagIsPaddedAfterTheData()
    {
        var tree = VectorTree(arrayFlag: Align);
        byte[] bytes = [0x03, 0x00, 0x00, 0x00, 0xAA, 0xBB, 0xCC, 0x00, 0x05, 0x00, 0x00, 0x00];

        var root = Read(tree, bytes);

        Assert.Equal(new object?[] { (byte)0xAA, (byte)0xBB, (byte)0xCC }, Child(root, "m_Bytes").Children!.Select(child => child.Value).ToArray());
        Assert.Equal(5, Child(root, "m_After").Value);
        Assert.Empty(root.Notes!);
    }

    [Fact]
    public void ReadsNestedStructsInOrder()
    {
        var tree = new TypeTree([
            Node(0, "Base", "Root"),
            Node(1, "int", "a"),
            Node(1, "Inner", "m_Inner"),
            Node(2, "SInt16", "x"),
            Node(2, "SInt16", "y"),
            Node(1, "int", "b"),
        ]);
        byte[] bytes = [0x01, 0x00, 0x00, 0x00, 0xFE, 0xFF, 0x03, 0x00, 0x09, 0x00, 0x00, 0x00];

        var root = Read(tree, bytes);

        var inner = Child(root, "m_Inner");
        Assert.Equal(1, Child(root, "a").Value);
        Assert.Equal((short)-2, Child(inner, "x").Value);
        Assert.Equal((short)3, Child(inner, "y").Value);
        Assert.Equal(9, Child(root, "b").Value);
        Assert.Empty(root.Notes!);
    }

    [Fact]
    public void ReadsAMapAsKeyAndValuePairs()
    {
        var tree = new TypeTree([
            Node(0, "Base", "Root"),
            Node(1, "map", "m_Map"),
            Node(2, "Array", "Array"),
            Node(3, "int", "size"),
            Node(3, "pair", "data"),
            Node(4, "int", "first"),
            Node(4, "int", "second"),
        ]);
        byte[] bytes = [
            0x02, 0x00, 0x00, 0x00,
            0x01, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x00, 0x00,
            0x02, 0x00, 0x00, 0x00, 0x14, 0x00, 0x00, 0x00,
        ];

        var pairs = Child(Read(tree, bytes), "m_Map").Children!;

        Assert.Equal(2, pairs.Count);
        Assert.Equal(1, Child(pairs[0], "first").Value);
        Assert.Equal(10, Child(pairs[0], "second").Value);
        Assert.Equal(2, Child(pairs[1], "first").Value);
        Assert.Equal(20, Child(pairs[1], "second").Value);
    }

    [Fact]
    public void TypelessDataShowsItsLengthAndSkipsTheBytes()
    {
        var tree = new TypeTree([
            Node(0, "Base", "Root"),
            Node(1, "TypelessData", "m_Data", Align),
            Node(2, "Array", "Array"),
            Node(3, "UInt8", "data"),
            Node(1, "int", "m_After"),
        ]);
        byte[] bytes = [0x03, 0x00, 0x00, 0x00, 0xAA, 0xBB, 0xCC, 0x00, 0x05, 0x00, 0x00, 0x00];

        var root = Read(tree, bytes);

        Assert.Equal(3, Child(Child(root, "m_Data"), "length").Value);
        Assert.Equal(5, Child(root, "m_After").Value);
        Assert.Empty(root.Notes!);
    }

    [Fact]
    public void StopsWithANoteAtAReferencedObject()
    {
        var tree = new TypeTree([
            Node(0, "Base", "Root"),
            Node(1, "int", "a"),
            Node(1, "ReferencedObject", "m_Refs"),
            Node(1, "int", "after"),
        ]);
        byte[] bytes = [0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00];

        var root = Read(tree, bytes);

        Assert.Equal(1, Child(root, "a").Value);
        Assert.DoesNotContain(root.Children!, child => child.Name == "after");
        Assert.Contains(root.Notes!, note => note.Contains("ReferencedObject is not decoded"));
    }

    [Fact]
    public void StopsWithANoteBelowTheDepthLimit()
    {
        var nodes = new List<TypeTreeNode> { Node(0, "Base", "n0") };
        for (int level = 1; level <= 70; level++) nodes.Add(Node(level, "Base", $"n{level}"));
        nodes.Add(Node(71, "int", "leaf"));
        byte[] bytes = [0x01, 0x00, 0x00, 0x00];

        var root = Read(new TypeTree(nodes), bytes);

        Assert.Contains(root.Notes!, note => note.Contains("depth limit 64"));
    }

    [Fact]
    public void NotesBytesThatNoFieldUses()
    {
        var tree = new TypeTree([Node(0, "Base", "Root"), Node(1, "int", "a")]);
        byte[] bytes = [0x01, 0x00, 0x00, 0x00, 0xFF];

        var root = Read(tree, bytes);

        Assert.Equal(1, Child(root, "a").Value);
        Assert.Contains(root.Notes!, note => note.Contains("1 bytes left"));
    }

    [Fact]
    public void RefusesAnEmptyTree()
    {
        Assert.False(TreeValueReader.Read(new TypeTree([]), [], false).IsOk);
    }

    private static TypeTree VectorTree(int arrayFlag, bool withAfter = true)
    {
        var nodes = new List<TypeTreeNode>
        {
            Node(0, "Base", "Root"),
            Node(1, "vector", "m_Bytes"),
            Node(2, "Array", "Array", arrayFlag),
            Node(3, "int", "size"),
            Node(3, "UInt8", "data"),
        };
        if (withAfter) nodes.Add(Node(1, "int", "m_After"));
        return new TypeTree(nodes);
    }

    private static AssetValue Read(TypeTree tree, byte[] bytes)
    {
        var result = TreeValueReader.Read(tree, bytes, false);
        Assert.True(result.IsOk, result.Error);
        return result.Value!;
    }

    private static AssetValue Child(AssetValue parent, string name) =>
        Assert.Single(parent.Children!, child => child.Name == name);

    private static TypeTreeNode Node(int level, string type, string name, int meta = 0) =>
        new(1, level, 0, type, name, 0, 0, meta);
}
