namespace CppSpy.Core.Assets;

public sealed record TypeTreeNode(int Version, int Level, int Flags, string Type, string Name, int ByteSize, int Index, int MetaFlag);

public sealed record TypeTree(IReadOnlyList<TypeTreeNode> Nodes);
