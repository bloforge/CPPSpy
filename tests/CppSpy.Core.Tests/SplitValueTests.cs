using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class SplitValueTests
{
    private static FieldSlot Slot(string name, byte code, int offset, int size) =>
        new() { FieldIndex = 0, Owner = 0, Name = name, Type = new TypeRef { Code = code }, Offset = offset, Size = size, IsFloat = code is Et.R4 or Et.R8 };

    private static TypeLayout Enumerator()
    {
        var layout = new TypeLayout { TypeDef = 5, IsValueType = true, Size = 24 };
        layout.Instance.Add(Slot("_list", Et.I8, 0, 8));
        layout.Instance.Add(Slot("_index", Et.I4, 8, 4));
        layout.Instance.Add(Slot("_version", Et.I4, 12, 4));
        layout.Instance.Add(Slot("_ready", Et.Boolean, 16, 1));
        return layout;
    }

    private static VarRef Register() => new(new Var(RegClass.Int, 8, 1) { Bits = 64 });

    [Fact]
    public void SplitsARegisterAcrossTwoIntFields()
    {
        var value = Register();
        var stores = Il2CppLowering.SplitValue(new StoreStmt(new StackAddr(-0x28), value, 8), Enumerator(), 8, -0x30, new Block(0));

        Assert.NotNull(stores);
        var split = stores!.Cast<StoreStmt>().ToList();
        Assert.Equal(new long[] { -0x28, -0x24 }, split.Select(s => ((StackAddr)s.Address).Offset));
        Assert.Equal(new Trunc(value, 32), split[0].Value);
        Assert.Equal(new Trunc(new Bin(BinOp.LShr, value, new Const(32), 64), 32), split[1].Value);
    }

    [Fact]
    public void LeavesABoolFieldFedFromARegister()
    {
        var stores = Il2CppLowering.SplitValue(new StoreStmt(new StackAddr(-0x20), Register(), 8), Enumerator(), 16, -0x30, new Block(0));

        Assert.Null(stores);
    }

    [Fact]
    public void LeavesAValueLoadedFromMemory()
    {
        var variable = new Var(RegClass.Int, 8, 1) { Bits = 64 };
        variable.Def = new Assign(variable, new Load(new Const(0x1000), 8));
        var stores = Il2CppLowering.SplitValue(new StoreStmt(new StackAddr(-0x28), new VarRef(variable), 8), Enumerator(), 8, -0x30, new Block(0));

        Assert.Null(stores);
    }
}
