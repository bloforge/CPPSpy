using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ShortCircuitsTests
{
    private static readonly Dictionary<string, Expr> Tests = new(StringComparer.Ordinal);

    private static Expr Test(string name) => Tests.TryGetValue(name, out var test) ? test : Tests[name] = new CallExpr(new NativeTarget(name), []);

    private static Node Use(string name) => new StmtNode(new ExprStmt(Test(name)));

    private static IfNode Jump(string name, Block label) => new(Test(name), [new GotoNode(label)], null);

    [Fact]
    public void JumpsIntoThenBecomeOr()
    {
        var label = new Block(0x10);
        var show = Use("Show");
        var target = new IfNode(Test("C"), [new LabelNode(label), show], [Use("Hide")]);
        var body = new List<Node> { Jump("A", label), Jump("B", label), target };

        ShortCircuits.Fold(body);

        var single = Assert.IsType<IfNode>(Assert.Single(body));
        Assert.Equal(new BoolOr(new BoolOr(Test("A"), Test("B")), Test("C")), single.Cond);
        Assert.Same(show, Assert.Single(single.Then));
        Assert.Single(single.Else!);
    }

    [Fact]
    public void JumpsIntoElseBecomeAnd()
    {
        var label = new Block(0x10);
        var target = new IfNode(Test("C"), [Use("Show")], [new LabelNode(label), Use("Hide")]);
        var body = new List<Node> { Jump("A", label), target };

        ShortCircuits.Fold(body);

        var single = Assert.IsType<IfNode>(Assert.Single(body));
        Assert.Equal(new BoolAnd(new BoolNot(Test("A")), Test("C")), single.Cond);
        Assert.Single(single.Else!);
    }

    [Fact]
    public void FoldsInsideLoops()
    {
        var label = new Block(0x10);
        var loop = new WhileNode(null, [Jump("A", label), new IfNode(Test("B"), [new LabelNode(label), Use("Show")], null)]);
        var body = new List<Node> { loop };

        ShortCircuits.Fold(body);

        var single = Assert.IsType<IfNode>(Assert.Single(loop.Body));
        Assert.IsType<BoolOr>(single.Cond);
    }

    [Fact]
    public void KeepsLabelWithOtherJumps()
    {
        var label = new Block(0x10);
        var target = new IfNode(Test("B"), [new LabelNode(label), Use("Show")], null);
        var body = new List<Node> { new IfNode(Test("X"), [new GotoNode(label)], [Use("Other")]), Jump("A", label), target, new GotoNode(label) };

        ShortCircuits.Fold(body);

        Assert.Equal(4, body.Count);
        Assert.IsType<LabelNode>(target.Then[0]);
    }

    [Fact]
    public void KeepsJumpsSeparatedByStatements()
    {
        var label = new Block(0x10);
        var target = new IfNode(Test("B"), [new LabelNode(label), Use("Show")], null);
        var body = new List<Node> { Jump("A", label), Use("Step"), target };

        ShortCircuits.Fold(body);

        Assert.Equal(3, body.Count);
        Assert.IsType<LabelNode>(target.Then[0]);
    }
}
