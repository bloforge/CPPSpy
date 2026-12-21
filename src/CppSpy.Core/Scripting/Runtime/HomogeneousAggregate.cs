using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Runtime;

internal static class HomogeneousAggregate
{
    public static (int Count, int Size) Shape(IReadOnlyList<byte> leaves)
    {
        if (leaves.Count is < 1 or > 4) return (0, 0);
        byte first = leaves[0];
        if (first is not (Et.R4 or Et.R8)) return (0, 0);
        foreach (byte leaf in leaves)
            if (leaf != first) return (0, 0);
        return (leaves.Count, first == Et.R4 ? 4 : 8);
    }
}
