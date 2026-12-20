using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class SwitchChainsTests
{
    private static readonly Var Subject = new(RegClass.Int, 1);
    private static readonly Var Target = new(RegClass.Int, 0);

    [Fact]
    public void IntegerChainBecomesSwitchWithBreaks()
    {
        var body = new List<Node> { ChainOf(Link(Test(1), Body(1)), Link(Test(2), Body(2)), Link(Test(3), Body(3))) };
        SwitchChains.Fold(body, IsNever);
        var switchNode = Assert.IsType<SwitchNode>(Assert.Single(body));
        Assert.Equal(new VarRef(Subject), switchNode.Value);
        Assert.Equal(3, switchNode.Cases.Count);
        Assert.Equal(new long[] { 2 }, switchNode.Cases[1].Values);
        Assert.IsType<BreakNode>(switchNode.Cases[1].Body[^1]);
        Assert.Null(switchNode.Default);
    }

    [Fact]
    public void ElseAfterChainBecomesDefault()
    {
        var tail = new IfNode(Test(3), Body(3), Body(7));
        var body = new List<Node> { new IfNode(Test(1), Body(1), [new IfNode(Test(2), Body(2), [tail])]) };
        SwitchChains.Fold(body, IsNever);
        var switchNode = Assert.IsType<SwitchNode>(Assert.Single(body));
        Assert.Equal(new long[] { 3 }, switchNode.Cases[2].Values);
        Assert.Equal(2, switchNode.Default!.Count);
        Assert.IsType<StmtNode>(switchNode.Default[0]);
        Assert.IsType<BreakNode>(switchNode.Default[1]);
    }

    [Fact]
    public void EmptyElseGivesNoDefault()
    {
        var tail = new IfNode(Test(3), Body(3), []);
        var body = new List<Node> { new IfNode(Test(1), Body(1), [new IfNode(Test(2), Body(2), [tail])]) };
        SwitchChains.Fold(body, IsNever);
        Assert.Null(Assert.IsType<SwitchNode>(Assert.Single(body)).Default);
    }

    [Fact]
    public void StringChainBecomesSwitchWithTextLabels()
    {
        var body = new List<Node> { ChainOf(Link(StringTest("alpha"), Body(1)), Link(StringTest("beta"), Body(2)), Link(StringTest("gamma"), Body(3))) };
        SwitchChains.Fold(body, _ => true);
        var switchNode = Assert.IsType<SwitchNode>(Assert.Single(body));
        Assert.Equal(new[] { "alpha" }, switchNode.Cases[0].Texts);
        Assert.Equal(new[] { "gamma" }, switchNode.Cases[2].Texts);
        Assert.Empty(switchNode.Cases[0].Values);
    }

    [Fact]
    public void StringComparisonNotRecognisedAsEqualityIsLeftAlone()
    {
        var body = new List<Node> { ChainOf(Link(StringTest("alpha"), Body(1)), Link(StringTest("beta"), Body(2)), Link(StringTest("gamma"), Body(3))) };
        SwitchChains.Fold(body, _ => false);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void ChainWithTwoCasesIsLeftAlone()
    {
        var body = new List<Node> { ChainOf(Link(Test(1), Body(1)), Link(Test(2), Body(2))) };
        SwitchChains.Fold(body, IsNever);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void DuplicateValueIsLeftAlone()
    {
        var body = new List<Node> { ChainOf(Link(Test(1), Body(1)), Link(Test(2), Body(2)), Link(Test(1), Body(3))) };
        SwitchChains.Fold(body, IsNever);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void BreakInsideCaseIsLeftAlone()
    {
        var body = new List<Node> { ChainOf(Link(Test(1), Body(1)), Link(Test(2), [new BreakNode()]), Link(Test(3), Body(3))) };
        SwitchChains.Fold(body, IsNever);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void ChainOnDifferentVariablesIsLeftAlone()
    {
        var other = new Var(RegClass.Int, 5);
        var body = new List<Node>
        {
            ChainOf(Link(Test(1), Body(1)), Link(new Cmp(Cc.Eq, new VarRef(other), new Const(2)), Body(2)), Link(Test(3), Body(3))),
        };
        SwitchChains.Fold(body, IsNever);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void CaseEndingInReturnGetsNoBreak()
    {
        var body = new List<Node> { ChainOf(Link(Test(1), [new ReturnNode(null)]), Link(Test(2), Body(2)), Link(Test(3), Body(3))) };
        SwitchChains.Fold(body, IsNever);
        var switchNode = Assert.IsType<SwitchNode>(Assert.Single(body));
        Assert.IsType<ReturnNode>(Assert.Single(switchNode.Cases[0].Body));
    }

    private static bool IsNever(CallExpr call) => false;

    private static Cmp Test(long number) => new(Cc.Eq, new VarRef(Subject), new Const(number));

    private static Cmp StringTest(string text) => new(Cc.Ne, new Bin(BinOp.And, new CallExpr(new ManagedTarget(0), [new VarRef(Subject), new StringLit(text)]), new Const(1)), new Const(0));

    private static List<Node> Body(long value) => [new StmtNode(new Assign(Target, new Const(value)))];

    private static (Expr Cond, List<Node> Then) Link(Expr cond, List<Node> then) => (cond, then);

    private static IfNode ChainOf(params (Expr Cond, List<Node> Then)[] links)
    {
        IfNode? next = null;
        for (int i = links.Length - 1; i >= 0; i--) next = new IfNode(links[i].Cond, links[i].Then, next is null ? null : [next]);
        return next!;
    }
}
