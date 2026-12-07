namespace CppSpy.Core.Assets;

public sealed record HierarchyNode(long PathId, string Name, IReadOnlyList<HierarchyNode> Children);
