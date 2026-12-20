using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class LambdaCachesTests
{
    private const int Cache = 7, Singleton = 6;

    private static readonly IdiomLookup Lookup = new()
    {
        IsLambdaCache = field => field == Cache,
        IsLambdaSingleton = field => field == Singleton,
    };

    private static readonly Expr Created = new NewWithCtor(40, 41, new List<Expr> { new StaticFieldAccess(Singleton, 8), new MethodInfoOf(12) });

    private static Node Use(Expr handler) => new StmtNode(new ExprStmt(new CallExpr(new ManagedTarget(30), new List<Expr> { new Const(1), handler })));

    private static Expr IsNull(Var variable) => new Cmp(Cc.Eq, new VarRef(variable), new Const(0));

    private static List<Node> Missing(Var fresh, params Node[] rest)
    {
        var nodes = new List<Node>
        {
            new IfNode(new Cmp(Cc.Eq, new Load(new Bin(BinOp.Add, new ClassOf(3), new Const(228)), 4), new Const(0)), new List<Node>(), null),
            new StmtNode(new Assign(fresh, Created)),
            new StmtNode(new StoreStmt(new StaticFieldAccess(Cache, 8), new VarRef(fresh), 8) { IsLValue = true }),
        };
        nodes.AddRange(rest);
        return nodes;
    }

    private static List<Node> Run(List<Node> body)
    {
        EmptyChecks.Remove(body);
        LambdaCaches.Fold(body, Lookup);
        return body;
    }

    [Fact]
    public void CachedLambdaWithDuplicatedTailBecomesOneCall()
    {
        var cached = new Var(RegClass.Int, 21);
        var fresh = new Var(RegClass.Int, 0);
        var body = Run(new List<Node>
        {
            new StmtNode(new Assign(cached, new StaticFieldAccess(Cache, 8))),
            new IfNode(IsNull(cached), Missing(fresh, Use(new VarRef(fresh)), new ReturnNode(null)), null),
            Use(new VarRef(cached)),
            new ReturnNode(null),
        });
        Assert.Equal(2, body.Count);
        var call = Assert.IsType<CallExpr>(Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(body[0]).Stmt).Value);
        Assert.Equal(Created, call.Args[1]);
    }

    [Fact]
    public void CachedLambdaWithElseBranchBecomesOneCall()
    {
        var cached = new Var(RegClass.Int, 21);
        var fresh = new Var(RegClass.Int, 0);
        var body = Run(new List<Node>
        {
            new StmtNode(new Assign(cached, new StaticFieldAccess(Cache, 8))),
            new IfNode(IsNull(cached), Missing(fresh, Use(new VarRef(fresh))), new List<Node> { Use(new VarRef(cached)) }),
            new ReturnNode(null),
        });
        Assert.Equal(2, body.Count);
        Assert.Equal(Created, Assert.IsType<CallExpr>(Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(body[0]).Stmt).Value).Args[1]);
    }

    [Fact]
    public void MergedVariableBecomesOneAssignment()
    {
        var cached = new Var(RegClass.Int, 21);
        var fresh = new Var(RegClass.Int, 0);
        var body = Run(new List<Node>
        {
            new StmtNode(new Assign(cached, new StaticFieldAccess(Cache, 8))),
            new IfNode(IsNull(cached), Missing(fresh, new StmtNode(new Assign(cached, new VarRef(fresh)))), null),
            Use(new VarRef(cached)),
        });
        Assert.Equal(2, body.Count);
        Assert.Equal(Created, Assert.IsType<Assign>(Assert.IsType<StmtNode>(body[0]).Stmt).Value);
    }

    [Fact]
    public void DifferentTailsAreLeftAlone()
    {
        var cached = new Var(RegClass.Int, 21);
        var fresh = new Var(RegClass.Int, 0);
        var body = Run(new List<Node>
        {
            new StmtNode(new Assign(cached, new StaticFieldAccess(Cache, 8))),
            new IfNode(IsNull(cached), Missing(fresh, Use(new VarRef(fresh)), new ReturnNode(null)), null),
            Use(new VarRef(cached)),
            Use(new VarRef(cached)),
            new ReturnNode(null),
        });
        Assert.Equal(5, body.Count);
    }

    [Fact]
    public void OtherStaticFieldsAreLeftAlone()
    {
        var cached = new Var(RegClass.Int, 21);
        var fresh = new Var(RegClass.Int, 0);
        var body = Run(new List<Node>
        {
            new StmtNode(new Assign(cached, new StaticFieldAccess(99, 8))),
            new IfNode(IsNull(cached), Missing(fresh, Use(new VarRef(fresh)), new ReturnNode(null)), null),
            Use(new VarRef(cached)),
            new ReturnNode(null),
        });
        Assert.Equal(4, body.Count);
    }
}
