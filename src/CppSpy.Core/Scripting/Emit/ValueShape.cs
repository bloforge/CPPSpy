using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

internal readonly record struct ValueShape(int Size, int Count, int ElementSize)
{
    public bool IsHomogeneous => Count > 0;

    public bool IsIndirect => !IsHomogeneous && Size > 16;

    public int Units => (Size + 7) / 8;

    public static ValueShape From(ScriptValueLayout layout) =>
        new(layout.Size, layout.HomogeneousCount, layout.HomogeneousSize);
}
