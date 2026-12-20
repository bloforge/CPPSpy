using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class BlockCopyTests
{
    private readonly Var _source = Local("source"), _target = Local("target"), _other = Local("other");

    private LoweringContext Frame()
    {
        var context = Context(new IrFunction { Addr = 0x1000 });
        context.Locals.Add(Slot(-0x78, _source));
        context.Locals.Add(Slot(-0x60, _target));
        return context;
    }

    private static StackLocal Slot(long offset, Var variable) =>
        new() { Offset = offset, Size = 24, Type = new TypeRef { Code = Et.ValueType }, Cs = new CsType(CsKind.Struct, "Enumerator"), Var = variable };

    private static StoreStmt FieldStore(Var owner) => new(new FieldAccess(new VarRef(owner), CurrentField, 8), new Const(1), 8) { IsLValue = true };

    private static Load Copy => new(new StackAddr(-0x78), 16, false, true);

    [Fact]
    public void StoreToAnotherLocalDoesNotBlockTheCopy() =>
        Assert.True(Il2CppLowering.StoresToOtherLocal(Frame(), FieldStore(_target), Copy));

    [Fact]
    public void StoreToTheCopiedLocalBlocksTheCopy() =>
        Assert.False(Il2CppLowering.StoresToOtherLocal(Frame(), FieldStore(_source), Copy));

    [Fact]
    public void StoreThroughAnObjectBlocksTheCopy() =>
        Assert.False(Il2CppLowering.StoresToOtherLocal(Frame(), FieldStore(_other), Copy));

    [Fact]
    public void StoreWithACallBlocksTheCopy()
    {
        var store = new StoreStmt(new FieldAccess(new VarRef(_target), CurrentField, 8), Call(Consume), 8) { IsLValue = true };

        Assert.False(Il2CppLowering.StoresToOtherLocal(Frame(), store, Copy));
    }
}
