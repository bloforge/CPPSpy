using System.Diagnostics;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class DecompileBudgetTests
{
    private static Expr Huge()
    {
        Expr expression = new Const(1);
        for (int i = 0; i < 60; i++) expression = new Bin(BinOp.Add, expression, expression, 64);
        return expression;
    }

    [Fact]
    public void StopsAPassThatWouldNeverFinish()
    {
        var watch = Stopwatch.StartNew();
        Assert.Throws<DecompileTimeoutException>(() => DecompileBudget.Run(TimeSpan.FromMilliseconds(100), default, () => ExprUtil.Map(Huge(), node => node)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void StopsAComparisonThatWouldNeverFinish()
    {
        var (left, right) = (Huge(), Huge());
        Assert.Throws<DecompileTimeoutException>(() => DecompileBudget.Run(TimeSpan.FromMilliseconds(100), default, () => left.Equals(right)));
        Assert.Throws<DecompileTimeoutException>(() => DecompileBudget.Run(TimeSpan.FromMilliseconds(100), default, left.GetHashCode));
    }

    [Fact]
    public void StillComparesExpressionsByValue()
    {
        Assert.Equal(new Bin(BinOp.Add, new Const(1), new Const(2)), new Bin(BinOp.Add, new Const(1), new Const(2)));
        Assert.NotEqual<Expr>(new Bin(BinOp.Add, new Const(1), new Const(2)), new Bin(BinOp.Add, new Const(1), new Const(3)));
        Assert.NotEqual<Expr>(new Const(1), new Un(UnOp.Neg, new Const(1)));
    }

    [Fact]
    public void StopsAtOnceWhenCancelled()
    {
        using var cancel = new CancellationTokenSource(100);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => DecompileBudget.Run(TimeSpan.FromMinutes(5), cancel.Token, () => { ExprUtil.Visit(Huge(), _ => { }); return 0; }));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void DoesNothingWithoutALimit()
    {
        for (int i = 0; i < 1000; i++) DecompileBudget.Check();
        DecompileBudget.CheckNow();
        Assert.False(DecompileBudget.Expired);
    }

    [Fact]
    public void RestoresTheOuterLimit()
    {
        DecompileBudget.Run(TimeSpan.FromMinutes(1), default, () =>
        {
            DecompileBudget.Run(TimeSpan.Zero, default, () => 0);
            DecompileBudget.CheckNow();
            return 0;
        });
        Assert.False(DecompileBudget.Expired);
    }
}
