using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FieldChainTests
{
    private static FieldSlot Slot(int index, byte code, int offset, int size) =>
        new() { FieldIndex = index, Owner = 0, Name = "f" + index, Type = new TypeRef { Code = code }, Offset = offset, Size = size, IsFloat = code == Et.R4 };

    [Fact]
    public void StructArrayElementFieldWrapsTheElement()
    {
        var array = new VarRef(new Var(RegClass.Int, 0, 1));
        var element = new ArrayElem(array, new Const(2), 16);
        var path = new List<FieldSlot> { Slot(5, Et.ValueType, 4, 12), Slot(9, Et.R4, 4, 4) };

        var access = Il2CppLowering.FieldChain(element, path, 4);

        var leaf = Assert.IsType<FieldAccess>(access);
        Assert.Equal((9, 4), (leaf.FieldIndex, leaf.Bytes));
        var middle = Assert.IsType<FieldAccess>(leaf.Object);
        Assert.Equal((5, 12), (middle.FieldIndex, middle.Bytes));
        Assert.Same(element, middle.Object);
    }

    [Fact]
    public void EmptyPathKeepsTheRoot()
    {
        var root = new Const(1);
        Assert.Same(root, Il2CppLowering.FieldChain(root, new List<FieldSlot>(), 4));
    }
}
