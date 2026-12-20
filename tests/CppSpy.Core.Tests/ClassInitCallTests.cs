using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ClassInitCallTests
{
    [Fact]
    public void UnusedResultOfATypeInfoHelperIsRemoved()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var context = ForEachFixture.Context(function);
        context.Env.Slots[0x6393730] = (Il2CppProgram.UsageKind.TypeInfo, 7);
        var block = ForEachFixture.Block(function, 0x1000);
        ForEachFixture.Add(block, new Assign(ForEachFixture.Local("unused"), ForEachFixture.Native(0x2000, new Const(0x6393730))));
        Assert.True(Il2CppLowering.RemoveUnusedClassInits(context));
        Assert.Empty(block.Stmts);
    }

    [Fact]
    public void StatementFormTypeInfoHelperIsRemoved()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var context = ForEachFixture.Context(function);
        context.Env.Slots[0x6393730] = (Il2CppProgram.UsageKind.TypeInfo, 7);
        var block = ForEachFixture.Block(function, 0x1000);
        ForEachFixture.Add(block, new ExprStmt(ForEachFixture.Native(0x2000, new Const(0x6393730))));
        Assert.True(Il2CppLowering.RemoveUnusedClassInits(context));
        Assert.Empty(block.Stmts);
    }

    [Fact]
    public void ResultThatIsReadLaterIsKept()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var context = ForEachFixture.Context(function);
        context.Env.Slots[0x6393730] = (Il2CppProgram.UsageKind.TypeInfo, 7);
        var block = ForEachFixture.Block(function, 0x1000);
        var klass = ForEachFixture.Local("klass");
        ForEachFixture.Add(block, new Assign(klass, ForEachFixture.Native(0x2000, new Const(0x6393730))));
        ForEachFixture.Add(block, new ExprStmt(ForEachFixture.Call(1, new VarRef(klass))));
        Assert.False(Il2CppLowering.RemoveUnusedClassInits(context));
        Assert.Equal(2, block.Stmts.Count);
    }

    [Fact]
    public void HelperOnANonTypeInfoSlotIsKept()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var context = ForEachFixture.Context(function);
        context.Env.Slots[0x6393730] = (Il2CppProgram.UsageKind.Type, 7);
        var block = ForEachFixture.Block(function, 0x1000);
        ForEachFixture.Add(block, new ExprStmt(ForEachFixture.Native(0x2000, new Const(0x6393730))));
        Assert.False(Il2CppLowering.RemoveUnusedClassInits(context));
        Assert.Single(block.Stmts);
    }
}
