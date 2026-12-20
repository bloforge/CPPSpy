using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class FinallyPadsTests
{
    private const long FinallyObject = -0x48, Capture = -0x40, EnumeratorSlot = -0x38;

    private sealed record Shape(LoweringContext Context, Var List, Var Enumerator, Var Item, Block Entry, Block Head, Block Body, Block Exit, Block Finally, Block Pad, Block Helper);

    private static Shape Build(bool managedCallInForeignPath = false, bool trampolineValueUsedLater = false, bool catchBody = false, bool finallyRepeatedInForeignPath = false, bool helperFallsIntoPad = false)
    {
        var function = new IrFunction { Addr = 0x1000 };
        var list = Local("list");
        var enumerator = Local("enumerator");
        var moved = Local("moved");
        var item = Local("item");
        var exception = Local("exception");
        var selector = Local("selector");
        var pointer = Local("pointer");
        var caught = Local("caught");
        var junk = Local("junk");

        var entry = Block(function, 0x1000);
        var head = Block(function, 0x1010);
        var test = Block(function, 0x1020);
        var body = Block(function, 0x1030);
        var exit = Block(function, 0x1040);
        var done = Block(function, 0x1050);
        var trampoline = Block(function, 0x1060, HandlerKind.Catch);
        var pad = Block(function, 0x1070, HandlerKind.Catch);
        var caughtBlock = Block(function, 0x1080);
        var finallyBlock = Block(function, 0x1090);
        var raise = Block(function, 0x10A0);
        var nested = Block(function, 0x10B0, HandlerKind.Cleanup);
        var foreign = Block(function, 0x10C0);
        var resume = Block(function, 0x10D0);
        var helper = Block(function, 0x10E0);

        Add(entry, new Assign(enumerator, Call(GetEnumerator, new VarRef(list))));
        Add(entry, new StoreStmt(new StackAddr(FinallyObject), new Const(0), 8));
        Add(entry, new StoreStmt(new StackAddr(Capture), new StackAddr(EnumeratorSlot), 8));
        Add(entry, new Jump(head));

        head.Unwind = pad;
        Add(head, new Assign(moved, Call(MoveNext, new AddrOf(new VarRef(enumerator)))));
        Add(head, new Jump(test));
        Add(test, new CondJump(new Cmp(Cc.Eq, new VarRef(moved), new Const(0)), exit, body));

        body.Unwind = trampoline;
        Add(body, new Assign(item, new FieldAccess(new VarRef(enumerator), CurrentField, 8)));
        Add(body, new ExprStmt(Call(Consume, new VarRef(item))));
        if (helperFallsIntoPad) Add(body, new CondJump(new Cmp(Cc.Eq, new VarRef(item), new Const(0)), helper, head));
        else Add(body, new Jump(head));

        helper.Unwind = trampoline;
        Add(helper, new ExprStmt(Native(0x9050)));
        Add(helper, new Jump(trampoline));

        Add(exit, new ExprStmt(Call(Dispose, new AddrOf(new VarRef(enumerator)))));
        if (trampolineValueUsedLater) Add(exit, new ExprStmt(Call(Consume, new VarRef(junk))));
        Add(exit, new Jump(done));
        Add(done, new Return());

        Add(trampoline, new Assign(junk, new Const(5)));
        Add(trampoline, new Jump(pad));

        Add(pad, new Assign(exception, Exception()));
        Add(pad, new Assign(selector, Selector()));
        Add(pad, new CondJump(new Cmp(Cc.Ne, new Trunc(new VarRef(selector), 32), new Const(1, 32)), foreign, caughtBlock));

        caughtBlock.Unwind = nested;
        Add(caughtBlock, new Assign(pointer, Native(0x9000, new VarRef(exception), new VarRef(selector), new VarRef(junk))));
        Add(caughtBlock, new Assign(caught, new Load(new VarRef(pointer), 8)));
        Add(caughtBlock, new StoreStmt(new StackAddr(FinallyObject), new VarRef(caught), 8));
        Add(caughtBlock, new ExprStmt(Native(0x9010, new VarRef(pointer))));
        Add(caughtBlock, new Jump(finallyBlock));

        if (catchBody) Add(finallyBlock, new ExprStmt(Call(Other, new VarRef(caught))));
        Add(finallyBlock, new ExprStmt(Call(Dispose, new Load(new StackAddr(Capture), 8))));
        Add(finallyBlock, new CondJump(new Cmp(Cc.Eq, new VarRef(caught), new Const(0)), done, raise));

        Add(raise, new ExprStmt(Native(0x9020, new VarRef(caught))));
        Add(raise, new Jump(nested));

        Add(nested, new Assign(exception, Exception()));
        Add(nested, new Jump(resume));
        Add(foreign, new Jump(resume));
        Add(resume, new ExprStmt(Native(0x9030, new StackAddr(FinallyObject))));
        if (managedCallInForeignPath) Add(resume, new ExprStmt(Call(Other)));
        if (finallyRepeatedInForeignPath) Add(resume, new ExprStmt(Call(Dispose, new Load(new StackAddr(Capture), 8))));
        Add(resume, new ExprStmt(Native(0x9040, new VarRef(exception))));
        Add(resume, new Unreachable { Reason = "call does not return" });

        CfgEdit.Relink(function);
        var context = Context(function);
        context.Locals.Add(new StackLocal { Offset = EnumeratorSlot, Size = 24, Type = new TypeRef { Code = Et.ValueType }, Cs = new CsType(CsKind.Struct, "Enumerator"), Var = enumerator });
        return new Shape(context, list, enumerator, item, entry, head, body, exit, finallyBlock, pad, helper);
    }

    [Fact]
    public void FinallyPadBecomesACleanupThatDisposesAndRethrows()
    {
        var shape = Build();

        Assert.True(FinallyPads.Run(shape.Context));

        var function = shape.Context.Fn;
        Assert.DoesNotContain(function.Blocks, block => block.Handler == HandlerKind.Catch);
        Assert.Equal(HandlerKind.Cleanup, shape.Finally.Handler);
        Assert.Same(shape.Finally, shape.Head.Unwind);
        Assert.Same(shape.Finally, shape.Body.Unwind);
        var dispose = Assert.IsType<ExprStmt>(shape.Finally.Stmts[0]);
        Assert.Equal(new AddrOf(new VarRef(shape.Enumerator)), ((CallExpr)dispose.Value).Args[0]);
        var rethrow = Assert.IsType<Jump>(shape.Finally.Term).Target;
        Assert.Contains(rethrow.Stmts, statement => statement is CallStmt { NoReturn: true });
        Assert.DoesNotContain(shape.Entry.Stmts, statement => statement is StoreStmt);
    }

    [Fact]
    public void FinallyPadNoLongerJoinsTheCodeAfterTheLoop()
    {
        var shape = Build();

        FinallyPads.Run(shape.Context);

        var done = Assert.IsType<Jump>(shape.Exit.Term).Target;
        Assert.Equal(new[] { shape.Exit }, done.Preds);
    }

    [Fact]
    public void TrampolineAssignmentsAreDroppedWithThePad()
    {
        var shape = Build();

        FinallyPads.Run(shape.Context);

        Assert.DoesNotContain(shape.Context.Fn.Blocks.SelectMany(block => block.Stmts), statement => statement is Assign { Value: Const { Value: 5 } });
    }

    [Fact]
    public void ForeignPathWithManagedCodeKeepsThePad()
    {
        var shape = Build(managedCallInForeignPath: true);

        Assert.False(FinallyPads.Run(shape.Context));
        Assert.Equal(HandlerKind.Catch, shape.Pad.Handler);
        Assert.Same(shape.Pad, shape.Head.Unwind);
    }

    [Fact]
    public void ForeignPathThatRepeatsTheFinallyIsStillAPad()
    {
        var shape = Build(finallyRepeatedInForeignPath: true);

        Assert.True(FinallyPads.Run(shape.Context));
        Assert.Equal(HandlerKind.Cleanup, shape.Finally.Handler);
    }

    [Fact]
    public void HelperThatFallsIntoThePadDoesNotReturn()
    {
        var shape = Build(helperFallsIntoPad: true);

        Assert.True(FinallyPads.Run(shape.Context));
        Assert.IsType<Unreachable>(shape.Helper.Term);
        Assert.Same(shape.Finally, shape.Helper.Unwind);
    }

    [Fact]
    public void PadIsKeptWhenNormalCodeReadsAValueSetInIt()
    {
        var shape = Build(trampolineValueUsedLater: true);

        Assert.False(FinallyPads.Run(shape.Context));
        Assert.Contains(shape.Context.Fn.Blocks, block => block.Handler == HandlerKind.Catch);
    }

    [Fact]
    public void HandlerThatUsesTheCaughtExceptionIsNotAFinally()
    {
        var shape = Build(catchBody: true);

        Assert.False(FinallyPads.Run(shape.Context));
    }

    [Fact]
    public void LoopUnderAFinallyPadBecomesForEach()
    {
        var shape = Build();
        FinallyPads.Run(shape.Context);

        var nodes = new Structurer(shape.Context.Fn).Run();
        ForEachRecovery.Run(nodes, shape.Context);

        var loop = Assert.Single(nodes.OfType<ForEachNode>());
        Assert.Equal(new VarRef(shape.List), loop.Collection);
        Assert.Same(shape.Item, loop.Item);
        Assert.Null(shape.Item.Def);
        var use = Assert.IsType<StmtNode>(Assert.Single(loop.Body));
        Assert.Equal(Call(Consume, new VarRef(shape.Item)), ((ExprStmt)use.Stmt).Value);
        Assert.DoesNotContain(nodes, node => node is TryNode or CommentNode);
        Assert.DoesNotContain(nodes, node => node is StmtNode { Stmt: ExprStmt { Value: CallExpr { Target: ManagedTarget { MethodIndex: Dispose } } } });
    }

    [Fact]
    public void FunctionWithoutPadsIsUnchanged()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var entry = Block(function, 0x1000);
        Add(entry, new Return());
        CfgEdit.Relink(function);

        Assert.False(FinallyPads.Run(Context(function)));
        Assert.Single(function.Blocks);
    }
}
