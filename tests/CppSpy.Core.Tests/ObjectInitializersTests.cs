using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ObjectInitializersTests
{
    private const int Setter = 70;

    private static readonly IdiomLookup Lookup = new()
    {
        IsReference = _ => true,
        IsSetter = call => call.Target is ManagedTarget { MethodIndex: Setter },
    };

    private static Expr New(int type) => new NewWithCtor(type, type + 100, new List<Expr>());

    private static Node Set(Var variable, Expr value) => new StmtNode(new Assign(variable, value));

    private static Node Store(Var owner, int field, Expr value) => new StmtNode(new StoreStmt(new FieldAccess(new VarRef(owner), field, 8), value, 8) { IsLValue = true });

    private static Node Use(Expr value) => new StmtNode(new ExprStmt(new CallExpr(new ManagedTarget(30), new List<Expr> { value, new Const(0) })));

    private static ObjectInit Single(List<Node> body)
    {
        var call = Assert.IsType<CallExpr>(Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(Assert.Single(body)).Stmt).Value);
        return Assert.IsType<ObjectInit>(call.Args[0]);
    }

    [Fact]
    public void FieldStoresBecomeAnInitializer()
    {
        var request = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(request, New(5)), Store(request, 1, new StringLit("a")), Store(request, 2, new Const(3)), Use(new VarRef(request)) };
        ObjectInitializers.Fold(body, Lookup);
        var init = Single(body);
        Assert.Equal(New(5), init.Created);
        Assert.Equal(new[] { new InitMember(1, -1, new StringLit("a")), new InitMember(2, -1, new Const(3)) }, init.Members);
    }

    [Fact]
    public void NestedInitializersFold()
    {
        var outer = new Var(RegClass.Int, 0);
        var inner = new Var(RegClass.Int, 1);
        var body = new List<Node>
        {
            Set(outer, New(5)),
            Store(outer, 1, new StringLit("a")),
            Set(inner, New(6)),
            Store(inner, 3, new Const(0)),
            Store(outer, 2, new VarRef(inner)),
            Use(new VarRef(outer)),
        };
        ObjectInitializers.Fold(body, Lookup);
        var init = Single(body);
        Assert.Equal(2, init.Members.Count);
        var nested = Assert.IsType<ObjectInit>(init.Members[1].Value);
        Assert.Equal(New(6), nested.Created);
    }

    [Fact]
    public void SetterCallsBecomeMembers()
    {
        var request = new Var(RegClass.Int, 0);
        var setter = new StmtNode(new ExprStmt(new CallExpr(new ManagedTarget(Setter), new List<Expr> { new VarRef(request), new Const(4) })));
        var body = new List<Node> { Set(request, New(5)), setter, Use(new VarRef(request)) };
        ObjectInitializers.Fold(body, Lookup);
        Assert.Equal(new InitMember(-1, Setter, new Const(4)), Assert.Single(Single(body).Members));
    }

    [Fact]
    public void ObjectUsedAgainIsLeftAlone()
    {
        var request = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(request, New(5)), Store(request, 1, new StringLit("a")), Use(new VarRef(request)), Use(new VarRef(request)) };
        ObjectInitializers.Fold(body, Lookup);
        Assert.Equal(4, body.Count);
    }

    [Fact]
    public void StatementBetweenStoresAndUseBlocksTheFold()
    {
        var request = new Var(RegClass.Int, 0);
        var other = new StmtNode(new ExprStmt(new CallExpr(new ManagedTarget(31), new List<Expr>())));
        var body = new List<Node> { Set(request, New(5)), Store(request, 1, new StringLit("a")), other, Use(new VarRef(request)) };
        ObjectInitializers.Fold(body, Lookup);
        Assert.Equal(4, body.Count);
    }

    [Fact]
    public void ValueThatReadsTheObjectIsNotAMember()
    {
        var request = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(request, New(5)), Store(request, 1, new FieldAccess(new VarRef(request), 2, 8)), Use(new VarRef(request)) };
        ObjectInitializers.Fold(body, Lookup);
        Assert.Equal(3, body.Count);
    }
}
