using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class CatchPadsTests
{
    private const string Assignable = "il2cpp_class_is_assignable_from";

    private sealed record Shape(LoweringContext Context, Block Entry, Block Pad, Block Accept, Block Reject, Var Caught);

    private static Shape Build(bool rejectChecksAgain = false, bool trampolineValueUsed = false)
    {
        var function = new IrFunction { Addr = 0x1000 };
        var pointer = Local("pointer");
        var result = Local("result");
        var caught = Local("caught");
        var junk = Local("junk");

        var entry = Block(function, 0x1000);
        var done = Block(function, 0x1010);
        var trampoline = Block(function, 0x1020, HandlerKind.Catch);
        var pad = Block(function, 0x1030, HandlerKind.Catch);
        var test = Block(function, 0x1040);
        var accept = Block(function, 0x1050);
        var reject = Block(function, 0x1060);
        var other = Block(function, 0x1070);

        entry.Unwind = trampoline;
        Add(entry, new ExprStmt(Call(Other)));
        Add(entry, new Jump(done));
        Add(done, new Return());

        Add(trampoline, new Assign(junk, new Const(7)));
        Add(trampoline, new Jump(pad));

        Add(pad, new Assign(pointer, Native(0x9000, Exception())));
        Add(pad, new Jump(test));
        Add(test, new Assign(result, new CallExpr(new NativeTarget(Assignable), [new ClassOf(0), new Load(new Load(new VarRef(pointer), 8), 8)])));
        Add(test, new CondJump(new Cmp(Cc.Eq, new Bin(BinOp.And, new VarRef(result), new Const(1)), new Const(0)), reject, accept));

        Add(accept, new Assign(caught, new Load(new VarRef(pointer), 8)));
        Add(accept, new ExprStmt(Native(0x9010, new VarRef(result))));
        Add(accept, new ExprStmt(Call(Consume, new VarRef(caught))));
        if (trampolineValueUsed) Add(accept, new ExprStmt(Call(Consume, new VarRef(junk))));
        Add(accept, new Jump(done));

        Add(reject, new ExprStmt(Native(0x9020, new VarRef(pointer))));
        if (rejectChecksAgain) Add(reject, new Jump(other));
        else Add(reject, new Unreachable());
        Add(other, new ExprStmt(Call(Consume, new VarRef(pointer))));
        Add(other, new Jump(done));

        CfgEdit.PruneUnreachable(function);
        return new Shape(Context(function), entry, pad, accept, reject, caught);
    }

    [Fact]
    public void TypedPadBecomesCatchOfThatType()
    {
        var shape = Build();

        Assert.True(CatchPads.Run(shape.Context));

        Assert.Equal(0, shape.Pad.CatchType);
        Assert.Same(shape.Pad, shape.Entry.Unwind);
        var assign = Assert.IsType<Assign>(shape.Pad.Stmts[0]);
        Assert.Same(shape.Caught, assign.Dst);
        Assert.Equal(Lifter.ExceptionName, Assert.IsType<Intrinsic>(assign.Value).Name);
        Assert.Same(shape.Accept, Assert.IsType<Jump>(shape.Pad.Stmts[1]).Target);
        Assert.Equal(2, shape.Accept.Stmts.Count);
        Assert.DoesNotContain(shape.Reject, shape.Context.Fn.Blocks);
    }

    [Fact]
    public void PadThatChecksAnotherTypeAfterTheFirstIsLeftAlone()
    {
        var shape = Build(rejectChecksAgain: true);

        Assert.False(CatchPads.Run(shape.Context));

        Assert.Equal(-1, shape.Pad.CatchType);
        Assert.Contains(shape.Reject, shape.Context.Fn.Blocks);
    }

    [Fact]
    public void TrampolineValueUsedInTheHandlerKeepsThePad()
    {
        var shape = Build(trampolineValueUsed: true);

        Assert.False(CatchPads.Run(shape.Context));

        Assert.Equal(-1, shape.Pad.CatchType);
    }

    [Fact]
    public void PadWithoutTheTypeCheckIsLeftAlone()
    {
        var shape = Build();
        var test = shape.Pad.Stmts[^1] is Jump jump ? jump.Target : shape.Pad;
        ((Assign)test.Stmts[0]).Value = Native(0x9030, new VarRef(((Assign)shape.Pad.Stmts[0]).Dst));

        Assert.False(CatchPads.Run(shape.Context));
    }
}
