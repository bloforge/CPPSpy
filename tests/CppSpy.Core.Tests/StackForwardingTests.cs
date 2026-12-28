using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class StackForwardingTests
{
    private static Load Slot(bool isFloat = false) => new(new StackAddr(-0x10), 4, IsFloat: isFloat);

    private static StoreStmt Store(Expr value) => new(new StackAddr(-0x10), value, 4);

    private static Expr Consumed(Block block) => ((CallExpr)((ExprStmt)block.Stmts[0]).Value).Args[0];

    private static bool HasLoad(Expr expression)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is Load) found = true; });
        return found;
    }

    [Fact]
    public void ForwardsAStoreIntoTheNextBlock()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var first = Block(function, 0x1000);
        var second = Block(function, 0x1010);
        var context = Context(function);
        Add(first, Store(new Const(5, 32)));
        Add(first, new Jump(second));
        Add(second, new ExprStmt(Call(Consume, Slot())));
        Add(second, new Return());

        Il2CppLowering.ForwardStackStores(context);

        Assert.False(HasLoad(Consumed(second)));
        Assert.Equal(new Const(5), Simplify.Fold(Consumed(second)));
        Assert.DoesNotContain(first.Stmts, s => s is StoreStmt);
    }

    [Fact]
    public void KeepsALoadAfterAJoinOfDifferentStores()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var entry = Block(function, 0x1000);
        var left = Block(function, 0x1010);
        var right = Block(function, 0x1020);
        var join = Block(function, 0x1030);
        var context = Context(function);
        Add(entry, new CondJump(new VarRef(Local("flag")), left, right));
        Add(left, Store(new Const(1, 32)));
        Add(left, new Jump(join));
        Add(right, Store(new Const(2, 32)));
        Add(right, new Jump(join));
        Add(join, new ExprStmt(Call(Consume, Slot())));
        Add(join, new Return());

        Il2CppLowering.ForwardStackStores(context);

        Assert.True(HasLoad(Consumed(join)));
    }

    [Fact]
    public void ReadsAnIntegerConstantAsAFloat()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var block = Block(function, 0x1000);
        var context = Context(function);
        Add(block, Store(new Const(0x3D4CCCCD, 32)));
        Add(block, new ExprStmt(Call(Consume, Slot(isFloat: true))));
        Add(block, new Return());

        Il2CppLowering.ForwardStackStores(context);

        var consumed = Assert.IsType<FConst>(((CallExpr)((ExprStmt)block.Stmts[^2]).Value).Args[0]);
        Assert.Equal(0.05f, (float)consumed.Value);
    }

    [Fact]
    public void ReinterpretsConstantsForTheOtherRegisterKind()
    {
        Assert.Equal(new FConst(0, false), Il2CppLowering.ReinterpretConstant(new Const(0, 32), 4, true, false));
        Assert.Equal(new FConst(1, true), Il2CppLowering.ReinterpretConstant(new Const(0x3FF0000000000000), 8, true, false));
        Assert.Equal(new Const(0x3F800000), Simplify.Fold(Il2CppLowering.ReinterpretConstant(new FConst(1, false), 4, false, false)!));
        Assert.Null(Il2CppLowering.ReinterpretConstant(new VarRef(Local("value")), 4, true, false));
    }
}
