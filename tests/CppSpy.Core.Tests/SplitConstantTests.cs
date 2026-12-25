using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class SplitConstantTests
{
    private static readonly TypeRef Float = new() { Code = Et.R4 };
    private static readonly TypeRef ColorRef = new() { Code = Et.ValueType, TypeDef = 7 };

    private static FieldSlot Slot(string name, TypeRef type, int offset, int size) =>
        new() { FieldIndex = 0, Owner = 0, Name = name, Type = type, Offset = offset, Size = size, IsFloat = type.Code == Et.R4 };

    private static TypeLayout Color()
    {
        var layout = new TypeLayout { TypeDef = 7, IsValueType = true, Size = 16 };
        layout.Instance.Add(Slot("r", Float, 0, 4));
        layout.Instance.Add(Slot("g", Float, 4, 4));
        layout.Instance.Add(Slot("b", Float, 8, 4));
        layout.Instance.Add(Slot("a", Float, 12, 4));
        return layout;
    }

    private static TypeLayout Owner()
    {
        var layout = new TypeLayout { TypeDef = 3, Size = 0x30 };
        layout.Instance.Add(Slot("tint", ColorRef, 0x20, 16));
        return layout;
    }

    private static TypeLayout LayoutOf(TypeRef type) => type.TypeDef == 7 ? Color() : new TypeLayout();

    [Fact]
    public void NestedStructFieldsAreFlattenedWithOuterOffsets()
    {
        var flat = Il2CppLowering.LeafLayout(Owner(), LayoutOf);
        Assert.Equal(new[] { 0x20, 0x24, 0x28, 0x2C }, flat.Instance.Select(f => f.Offset));
        Assert.All(flat.Instance, f => Assert.Equal(Et.R4, f.Type.Code));
    }

    [Fact]
    public void WideConstantIntoNestedColorSplitsIntoFloats()
    {
        ulong bits = 0x3F000000_3F800000UL;
        var store = new StoreStmt(new Const(0x1000, 64), new Const((long)bits, 64), 8);
        var stores = Il2CppLowering.SplitConstant(store, bits, Il2CppLowering.LeafLayout(Owner(), LayoutOf), 0x20, f => new Const(f.Offset, 64), new Block(0));
        Assert.NotNull(stores);
        var values = stores!.Cast<StoreStmt>().Select(s => s.Value).ToList();
        Assert.Equal(new Expr[] { new FConst(1f, false), new FConst(0.5f, false) }, values);
    }
}
