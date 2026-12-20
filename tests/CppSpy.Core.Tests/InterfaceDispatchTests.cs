using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class InterfaceDispatchTests
{
    private sealed record Shape(LoweringContext Context, Block Join);

    private static Shape Build(HandlerKind padKind, bool joinUnwindsToPad)
    {
        var function = new IrFunction { Addr = 0x1000 };
        var obj = Local("obj");
        var slowOut = Local("slow");
        var fastOut = Local("fast");
        var target = Local("target");
        var result = Local("result");

        var entry = Block(function, 0x1000);
        var slow = Block(function, 0x1010);
        var fast = Block(function, 0x1020);
        var join = Block(function, 0x1030);
        var pad = Block(function, 0x1040, padKind);

        Add(entry, new Assign(obj, new Const(0x7000)));
        Add(entry, new CondJump(new Cmp(Cc.Eq, new VarRef(obj), new Const(0)), slow, fast));

        var call = new CallStmt(new DirectTarget(0x3000)) { RegArgs = [new VarRef(obj), new ClassOf(5), new Const(3)], Outputs = [slowOut] };
        slowOut.Def = call;
        Add(slow, call);
        Add(slow, new Jump(join));
        slow.Unwind = pad;

        var fastLoad = new Assign(fastOut, new Load(new VarRef(obj), 8));
        fastOut.Def = fastLoad;
        Add(fast, fastLoad);
        Add(fast, new Jump(join));

        var phi = new PhiNode(target, Local("targetArch"));
        phi.Inputs[slow] = new VarRef(slowOut);
        phi.Inputs[fast] = new VarRef(fastOut);
        join.Phis.Add(phi);
        Add(join, new Assign(result, new Load(new VarRef(target), 8)));
        Add(join, new Return());

        Add(pad, new Return());
        if (joinUnwindsToPad) join.Unwind = pad;
        return new Shape(Context(function), join);
    }

    [Theory]
    [InlineData(HandlerKind.None)]
    [InlineData(HandlerKind.Catch)]
    [InlineData(HandlerKind.Cleanup)]
    public void SlowPathUnwindingToTheJoinsOwnHandlerBecomesInterfaceInvoke(HandlerKind padKind)
    {
        var shape = Build(padKind, joinUnwindsToPad: true);

        Assert.True(Il2CppLowering.ResolveInterfaceDispatch(shape.Context));
        var assign = Assert.IsType<Assign>(shape.Join.Stmts[0]);
        var invoke = Assert.IsType<InterfaceInvokeData>(assign.Value);
        Assert.Equal(5, invoke.InterfaceType);
        Assert.Equal(3, invoke.Slot);
        Assert.Empty(shape.Join.Phis);
    }

    [Theory]
    [InlineData(HandlerKind.None)]
    [InlineData(HandlerKind.Catch)]
    public void SlowPathUnwindingPastTheJoinIsKept(HandlerKind padKind)
    {
        var shape = Build(padKind, joinUnwindsToPad: false);

        Assert.False(Il2CppLowering.ResolveInterfaceDispatch(shape.Context));
        Assert.Single(shape.Join.Phis);
    }
}
