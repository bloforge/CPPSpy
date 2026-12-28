using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class PlainSharedBodyTests
{
    private static IrFunction Function(params Stmt[] statements)
    {
        var function = new IrFunction { Addr = 0x1000 };
        var block = new Block(0x1000);
        block.Stmts.AddRange(statements);
        function.Blocks.Add(block);
        return function;
    }

    private static readonly Var This = new(RegClass.Int, 0);

    [Fact]
    public void FieldReadsAndCallsArePlain()
    {
        var value = new Var(RegClass.Int, 1);
        var function = Function(new Assign(value, new FieldAccess(new VarRef(This), 3, 8)), new CallStmt(new ManagedTarget(4)), new Return { Value = new VarRef(value) });
        Assert.True(MethodLifter.IsPlainSharedBody(function, _ => true));
    }

    [Fact]
    public void RawLoadsAreNotPlain()
    {
        var value = new Var(RegClass.Int, 1);
        Assert.False(MethodLifter.IsPlainSharedBody(Function(new Assign(value, new Load(new VarRef(This), 8)), new Return()), _ => true));
    }

    [Fact]
    public void ConstantReturnsAndStoresAreNotPlain()
    {
        Assert.False(MethodLifter.IsPlainSharedBody(Function(new Return { Value = new Const(0) }), _ => true));
        Assert.False(MethodLifter.IsPlainSharedBody(Function(new StoreStmt(new FieldAccess(new VarRef(This), 3, 8), new Const(0), 8) { IsLValue = true }, new Return()), _ => true));
    }

    [Fact]
    public void ElementReadsAndIndirectCallsAreNotPlain()
    {
        var value = new Var(RegClass.Int, 1);
        Assert.False(MethodLifter.IsPlainSharedBody(Function(new Assign(value, new ArrayElem(new VarRef(This), new Const(0), 8)), new Return()), _ => true));
        Assert.False(MethodLifter.IsPlainSharedBody(Function(new CallStmt(new IndirectTarget(new VarRef(This))), new Return()), _ => true));
    }

    [Fact]
    public void CallsToGenericInstancesNeedApproval()
    {
        var function = Function(new CallStmt(new ManagedTarget(4, 9)), new Return());
        Assert.False(MethodLifter.IsPlainSharedBody(function, _ => false));
        Assert.True(MethodLifter.IsPlainSharedBody(function, target => target.GenericIndex == 9));
    }
}
