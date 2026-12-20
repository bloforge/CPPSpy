using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class NullCoalesceTests
{
    private static readonly Expr Fallback = new FieldAccess(new VarRef(new Var(RegClass.Int, 1)), 9, 8);

    [Fact]
    public void NotNullTestReturningTheTestedValueIsCoalesce()
    {
        var reference = new Var(RegClass.Int, 0);
        var condition = new Cmp(Cc.Ne, new VarRef(reference), new NullConst());
        var select = new Select(condition, new VarRef(reference), Fallback);
        Assert.True(NullCoalesce.TryMatch(select, out var value, out var fallback));
        Assert.Equal(new VarRef(reference), value);
        Assert.Equal(Fallback, fallback);
    }

    [Fact]
    public void NullTestReturningTheTestedValueOnTheFalseSideIsCoalesce()
    {
        var reference = new Var(RegClass.Int, 0);
        var condition = new Cmp(Cc.Eq, new VarRef(reference), new Const(0));
        var select = new Select(condition, Fallback, new VarRef(reference));
        Assert.True(NullCoalesce.TryMatch(select, out var value, out var fallback));
        Assert.Equal(new VarRef(reference), value);
        Assert.Equal(Fallback, fallback);
    }

    [Fact]
    public void NegatedEqualityTestIsCoalesce()
    {
        var reference = new Var(RegClass.Int, 0);
        var condition = new BoolNot(new Cmp(Cc.Eq, new VarRef(reference), new NullConst()));
        var select = new Select(condition, new VarRef(reference), Fallback);
        Assert.True(NullCoalesce.TryMatch(select, out var value, out _));
        Assert.Equal(new VarRef(reference), value);
    }

    [Fact]
    public void BranchThatDoesNotReturnTheTestedValueIsNotCoalesce()
    {
        var reference = new Var(RegClass.Int, 0);
        var condition = new Cmp(Cc.Ne, new VarRef(reference), new NullConst());
        var select = new Select(condition, Fallback, new VarRef(reference));
        Assert.False(NullCoalesce.TryMatch(select, out _, out _));
    }

    [Fact]
    public void TestAgainstANonZeroConstantIsNotCoalesce()
    {
        var reference = new Var(RegClass.Int, 0);
        var condition = new Cmp(Cc.Ne, new VarRef(reference), new Const(5));
        var select = new Select(condition, new VarRef(reference), Fallback);
        Assert.False(NullCoalesce.TryMatch(select, out _, out _));
    }

    [Fact]
    public void TestedCallResultIsNotCoalesceBecauseItWouldRunTwice()
    {
        var call = new CallExpr(new ManagedTarget(1), new List<Expr>());
        var condition = new Cmp(Cc.Ne, call, new NullConst());
        var select = new Select(condition, call, Fallback);
        Assert.False(NullCoalesce.TryMatch(select, out _, out _));
    }

    [Fact]
    public void TestOfTwoVariablesIsNotCoalesce()
    {
        var first = new Var(RegClass.Int, 0);
        var second = new Var(RegClass.Int, 1);
        var condition = new Cmp(Cc.Ne, new VarRef(first), new VarRef(second));
        var select = new Select(condition, new VarRef(first), new VarRef(second));
        Assert.False(NullCoalesce.TryMatch(select, out _, out _));
    }
}
