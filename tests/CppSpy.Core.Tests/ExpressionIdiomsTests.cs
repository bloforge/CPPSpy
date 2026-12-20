using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ExpressionIdiomsTests
{
    [Fact]
    public void CachedTreeIsNotChanged()
    {
        var flag = new Var(RegClass.Int, 0);
        var check = new IfNode(new VarRef(flag), new List<Node> { new ReturnNode(null) }, null);
        var assign = new StmtNode(new Assign(flag, new CallExpr(new ManagedTarget(1), new List<Expr>())));
        var body = new List<Node> { new WhileNode(null, new List<Node> { assign, check }) };
        var result = ExpressionIdioms.Run(body, new IdiomLookup());
        var loop = Assert.IsType<WhileNode>(Assert.Single(result));
        Assert.IsType<IfNode>(Assert.Single(loop.Body));
        var original = Assert.IsType<WhileNode>(Assert.Single(body));
        Assert.Equal(2, original.Body.Count);
        Assert.Equal(new VarRef(flag), check.Cond);
    }
}
