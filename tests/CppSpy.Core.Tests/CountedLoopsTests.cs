using CppSpy.Core.Arch;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class CountedLoopsTests
{
    private const ulong Base = 0x100000;

    private static readonly CsType Element = new(CsKind.Ref, "GameObject", 64, false);

    private readonly Var _array = new(RegClass.Int, 21, 1);
    private readonly Var _counter = new(RegClass.Int, 25, 2);
    private readonly Var _next = new(RegClass.Int, 25, 3);
    private readonly Var _item = new(RegClass.Int, 20, 3);

    private static Node Stmt(Stmt statement) => new StmtNode(statement);

    private static Expr Call(string name, params Expr[] args) => new CallExpr(new NativeTarget(name), args.ToList());

    private static Node Use(params Expr[] args) => Stmt(new ExprStmt(Call("Use", args)));

    private Expr Length => new ArrayLength(new VarRef(_array));

    private Expr ElementAt(Expr index) => new ArrayElem(new VarRef(_array), index, 8);

    private Node Break(Expr index) => new IfNode(new Cmp(Cc.Ge, index, Length, 32), [new BreakNode()], null);

    private List<Node> CopyTail() =>
    [
        Stmt(new Assign(_next, new Ext(false, 32, new Bin(BinOp.Add, new Trunc(new VarRef(_counter), 32), new Const(1, 32), 32)))),
        Break(new Trunc(new VarRef(_next), 32)),
        Stmt(new Assign(_counter, new VarRef(_next))),
    ];

    private IfNode Guarded(long bound, List<Node> body) =>
        new(new Cmp(Cc.Ge, Length, new Const(bound, 32), 32), [Stmt(new Assign(_counter, new Const(0))), new WhileNode(null, body)], null);

    private static List<Node> Fold(Node node)
    {
        var body = new List<Node> { node };
        CountedLoops.Fold(body, expression => expression is ArrayElem ? Element : CsType.Unknown);
        return body;
    }

    [Fact]
    public void ElementLoopBecomesForEach()
    {
        var body = new List<Node> { Stmt(new Assign(_item, ElementAt(new VarRef(_counter)))), Use(new VarRef(_item)) };
        body.AddRange(CopyTail());
        var loop = Assert.IsType<ForEachNode>(Assert.Single(Fold(Guarded(1, body))));
        Assert.Same(_item, loop.Item);
        Assert.Equal(new VarRef(_array), loop.Collection);
        Assert.Single(loop.Body);
    }

    [Fact]
    public void ArrayLoadedJustBeforeForEachMovesIntoIt()
    {
        var body = new List<Node> { Stmt(new Assign(_item, ElementAt(new VarRef(_counter)))), Use(new VarRef(_item)) };
        body.AddRange(CopyTail());
        var field = Call("get_items");
        var nodes = new List<Node> { Stmt(new Assign(_array, field)), Guarded(1, body) };
        CountedLoops.Fold(nodes, _ => Element);
        Assert.Equal(field, Assert.IsType<ForEachNode>(Assert.Single(nodes)).Collection);
    }

    [Fact]
    public void InlineElementReadBecomesForEachVariable()
    {
        var body = new List<Node> { Use(Call("get_gameObject", ElementAt(new VarRef(_counter)))) };
        body.AddRange(CopyTail());
        var loop = Assert.IsType<ForEachNode>(Assert.Single(Fold(Guarded(1, body))));
        Assert.Equal(Element, loop.Item.Type);
        var call = Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(Assert.Single(loop.Body)).Stmt);
        Assert.Equal(Call("Use", Call("get_gameObject", new VarRef(loop.Item))), call.Value);
    }

    [Fact]
    public void ElementReadAfterACallKeepsTheIndex()
    {
        var body = new List<Node> { Use(Call("Before"), ElementAt(new VarRef(_counter))) };
        body.AddRange(CopyTail());
        var loop = Assert.IsType<ForNode>(Assert.Single(Fold(Guarded(1, body))));
        var index = Assert.IsType<Assign>(Assert.IsType<StmtNode>(Assert.Single(loop.Init)).Stmt).Dst;
        Assert.Equal(CountedLoops.IndexName, index.Name);
        var call = Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(Assert.Single(loop.Body)).Stmt);
        Assert.Equal(Call("Use", Call("Before"), ElementAt(new VarRef(index))), call.Value);
    }

    [Fact]
    public void IndexUsedOutsideElementsBecomesForLoop()
    {
        var body = new List<Node> { Use(ElementAt(new VarRef(_counter)), new VarRef(_counter)) };
        body.AddRange(CopyTail());
        var loop = Assert.IsType<ForNode>(Assert.Single(Fold(Guarded(1, body))));
        var init = Assert.IsType<Assign>(Assert.IsType<StmtNode>(Assert.Single(loop.Init)).Stmt);
        Assert.Equal(new Const(0, 32), init.Value);
        Assert.Equal(new Cmp(Cc.Lt, new VarRef(init.Dst), Length, 32), loop.Cond);
        var step = Assert.IsType<Assign>(Assert.IsType<StmtNode>(Assert.Single(loop.Step)).Stmt);
        Assert.Equal(new Bin(BinOp.Add, new VarRef(init.Dst), new Const(1, 32), 32), step.Value);
    }

    [Fact]
    public void ShiftedCounterBecomesForLoopFromOne()
    {
        var body = new List<Node>
        {
            Use(ElementAt(new Bin(BinOp.Add, new VarRef(_counter), new Const(1)))),
            Break(new Bin(BinOp.Add, new VarRef(_counter), new Const(2, 32), 32)),
            Stmt(new Assign(_counter, new Bin(BinOp.Add, new VarRef(_counter), new Const(1)))),
        };
        var loop = Assert.IsType<ForNode>(Assert.Single(Fold(Guarded(2, body))));
        var index = Assert.IsType<Assign>(Assert.IsType<StmtNode>(Assert.Single(loop.Init)).Stmt);
        Assert.Equal(new Const(1, 32), index.Value);
        var call = Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(Assert.Single(loop.Body)).Stmt);
        Assert.Equal(Call("Use", ElementAt(new VarRef(index.Dst))), call.Value);
    }

    [Fact]
    public void NullCheckJoinedToTheGuardStaysAsIf()
    {
        var body = new List<Node> { Use(new VarRef(_counter)) };
        body.AddRange(CopyTail());
        var guard = Guarded(1, body);
        var present = new Cmp(Cc.Ne, new VarRef(_array), new Const(0));
        guard.Cond = new BoolAnd(present, guard.Cond);
        var kept = Assert.IsType<IfNode>(Assert.Single(Fold(guard)));
        Assert.Equal(present, kept.Cond);
        Assert.IsType<ForNode>(Assert.Single(kept.Then));
    }

    [Fact]
    public void GuardWithMoreCodeKeepsItsIf()
    {
        var body = new List<Node> { Use(new VarRef(_counter)) };
        body.AddRange(CopyTail());
        var guard = Guarded(1, body);
        guard.Then.Add(Use());
        guard.Else = [Use()];
        var kept = Assert.IsType<IfNode>(Assert.Single(Fold(guard)));
        Assert.IsType<ForNode>(kept.Then[0]);
        Assert.Equal(2, kept.Then.Count);
    }

    [Fact]
    public void GuardThatDoesNotMatchTheStartIsLeftAlone()
    {
        var body = new List<Node> { Use(ElementAt(new VarRef(_counter))) };
        body.AddRange(CopyTail());
        Assert.IsType<IfNode>(Assert.Single(Fold(Guarded(2, body))));
    }

    [Fact]
    public void ContinueKeepsTheWhileLoop()
    {
        var body = new List<Node> { new IfNode(new VarRef(_item), [new ContinueNode()], null), Use(ElementAt(new VarRef(_counter))) };
        body.AddRange(CopyTail());
        Assert.IsType<IfNode>(Assert.Single(Fold(Guarded(1, body))));
    }

    [Fact]
    public void CounterReadAfterTheLoopIsLeftAlone()
    {
        var body = new List<Node> { Use(ElementAt(new VarRef(_counter))) };
        body.AddRange(CopyTail());
        var nodes = new List<Node> { Guarded(1, body), Use(new VarRef(_counter)) };
        CountedLoops.Fold(nodes, _ => Element);
        Assert.IsType<IfNode>(nodes[0]);
    }

    [Fact]
    public void ConstantIndexLoopIsLeftAsWritten()
    {
        var repeat = new DoWhileNode([Use(ElementAt(new Const(1)))], new Cmp(Cc.Gt, Length, new Const(1, 32), 32));
        var guard = new IfNode(new Cmp(Cc.Ge, Length, new Const(2, 32), 32), [repeat], null);
        Assert.Same(repeat, Assert.IsType<IfNode>(Assert.Single(Fold(guard))).Then[0]);
    }

    private static IrFunction Lift(string assembly)
    {
        var code = Arm64Body.Assemble(assembly, Base);
        Assert.True(code.IsOk, code.Error);
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)code.Value!.Length, (ulong)code.Value.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = code.Value,
        };
        var lowered = DecompilerPipeline.Lower(image, Base, (ulong)code.Value.Length);
        Assert.True(lowered.IsOk, lowered.Error);
        return lowered.Value!;
    }

    private static bool HasInductionVariable(IrFunction function) =>
        function.Blocks.SelectMany(block => block.Phis).Any(phi => phi.Inputs.Values.Any(input =>
            input is Bin { Op: BinOp.Add, A: VarRef { Var: var self }, B: Const } && self == phi.Dst
            || input is VarRef { Var.Def: Assign { Value: Bin { Op: BinOp.Add, A: VarRef { Var: var stepped }, B: Const } } } && stepped == phi.Dst));

    [Fact]
    public void LoopThatRereadsOneElementHasNoCounterToRecover()
    {
        var function = Lift("loop:\nldr x0, [x19, #0x28]\nstr x0, [x20]\nldr w8, [x19, #0x18]\ncmp w8, #1\nb.gt loop\nret");
        Assert.False(HasInductionVariable(function));
    }

    [Fact]
    public void LoopThatStepsAnIndexKeepsItsCounter()
    {
        var function = Lift("mov x23, xzr\nloop:\nadd x9, x19, x23, lsl #3\nldr x0, [x9, #0x20]\nstr x0, [x20]\nadd x23, x23, #1\nldr w8, [x19, #0x18]\ncmp x23, w8, sxtw\nb.lt loop\nret");
        Assert.True(HasInductionVariable(function));
    }
}
