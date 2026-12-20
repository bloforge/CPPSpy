using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxParserStatementTests
{
    private static List<Statement> Body(string statements)
    {
        SyntaxTree tree = SyntaxTree.Parse("class C { void M() { " + statements + " } }");
        Assert.Empty(tree.Diagnostics);
        var method = Assert.IsType<MethodDeclaration>(Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members));
        return method.Body!.Statements.ToList();
    }

    private static T Only<T>(string statements) where T : Statement => Assert.IsType<T>(Assert.Single(Body(statements)));

    [Fact]
    public void ParsesNestedBlocksAndEmptyStatements()
    {
        var block = Only<Block>("{ ; { } }");
        Assert.Equal(2, block.Statements.Count);
        Assert.IsType<EmptyStatement>(block.Statements[0]);
    }

    [Fact]
    public void ParsesLocalDeclarationsWithVarAndExplicitTypes()
    {
        var statements = Body("var a = 1; int b, c = 2; string d; const double e = 1.5; System.Int32 f = 0; int[] g = new int[2];");
        var locals = statements.Cast<LocalDeclaration>().ToArray();
        Assert.Null(locals[0].Type);
        Assert.Equal(new[] { "b", "c" }, locals[1].Variables.Select(v => v.Name));
        Assert.Null(locals[1].Variables[0].Initializer);
        Assert.False(locals[1].IsConst);
        Assert.True(locals[3].IsConst);
        Assert.IsType<NamedType>(locals[4].Type);
        Assert.IsType<ArrayType>(locals[5].Type);
    }

    [Fact]
    public void VarIsOnlyTheImplicitTypeWhenItIsPlainVar()
    {
        var local = Only<LocalDeclaration>("List<var> items = null;");
        Assert.IsType<NamedType>(local.Type);
    }

    [Fact]
    public void PredefinedTypeMemberAccessIsAnExpressionNotADeclaration()
    {
        var statement = Only<ExpressionStatement>("int.Parse(\"1\");");
        var invocation = Assert.IsType<InvocationExpression>(statement.Expression);
        var access = Assert.IsType<MemberAccessExpression>(invocation.Callee);
        Assert.Equal("int", Assert.IsType<NameExpression>(access.Target).Name);
    }

    [Fact]
    public void ParsesIfElseChains()
    {
        var statement = Only<IfStatement>("if (a) b(); else if (c) d(); else { e(); }");
        Assert.IsType<ExpressionStatement>(statement.ThenStatement);
        var nested = Assert.IsType<IfStatement>(statement.ElseStatement);
        Assert.IsType<Block>(nested.ElseStatement);
    }

    [Fact]
    public void ParsesWhileAndDoWhile()
    {
        var loop = Only<WhileStatement>("while (x < 3) x++;");
        Assert.IsType<ExpressionStatement>(loop.Body);
        Assert.IsType<BinaryExpression>(loop.Condition);
        var doLoop = Only<DoWhileStatement>("do x--; while (x > 0);");
        Assert.IsType<PostfixExpression>(Assert.IsType<ExpressionStatement>(doLoop.Body).Expression);
        Assert.IsType<BinaryExpression>(doLoop.Condition);
    }

    [Fact]
    public void ParsesForWithDeclarationAndIterators()
    {
        var loop = Only<ForStatement>("for (int i = 0, j = 9; i < j; i++, j--) { }");
        Assert.IsType<LocalDeclaration>(Assert.Single(loop.Initializers));
        Assert.NotNull(loop.Condition);
        Assert.Equal(2, loop.Iterators.Count);
        Assert.IsType<Block>(loop.Body);
    }

    [Fact]
    public void ParsesForWithExpressionInitializersAndEmptyParts()
    {
        var loop = Only<ForStatement>("for (i = 0, k = 1; ; ) break;");
        Assert.Equal(2, loop.Initializers.Count);
        Assert.All(loop.Initializers, s => Assert.IsType<ExpressionStatement>(s));
        Assert.Null(loop.Condition);
        Assert.Empty(loop.Iterators);
    }

    [Fact]
    public void ParsesForEachWithTypedAndVarVariables()
    {
        var typed = Only<ForEachStatement>("foreach (string s in names) Use(s);");
        Assert.Equal("string", Assert.IsType<PredefinedType>(typed.Type).Keyword);
        Assert.Equal("s", typed.Name);
        var implicitLoop = Only<ForEachStatement>("foreach (var item in items) { }");
        Assert.Null(implicitLoop.Type);
        Assert.IsType<NameExpression>(implicitLoop.Collection);
    }

    [Fact]
    public void ParsesSwitchWithStackedLabelsDefaultAndFallThrough()
    {
        var sw = Only<SwitchStatement>("switch (mode) { case 1: case 2: Run(); break; case \"x\": Go(); return; default: Stop(); break; }");
        Assert.Equal(3, sw.Sections.Count);
        Assert.Equal(2, sw.Sections[0].Labels.Count);
        Assert.Equal(2, sw.Sections[0].Statements.Count);
        var stringCase = Assert.IsType<CaseLabel>(sw.Sections[1].Labels[0]);
        Assert.Equal("x", Assert.IsType<LiteralExpression>(stringCase.Value).Value);
        Assert.IsType<DefaultLabel>(sw.Sections[2].Labels[0]);
    }

    [Fact]
    public void SwitchAllowsDefaultCallInsideASection()
    {
        var sw = Only<SwitchStatement>("switch (a) { case 0: default(int).ToString(); break; }");
        Assert.Equal(2, sw.Sections[0].Statements.Count);
    }

    [Fact]
    public void ParsesBreakContinueReturnAndThrow()
    {
        var statements = Body("while (true) { break; continue; } return; return 1; throw; throw new Exception();");
        Assert.IsType<WhileStatement>(statements[0]);
        Assert.Null(Assert.IsType<ReturnStatement>(statements[1]).Value);
        Assert.NotNull(Assert.IsType<ReturnStatement>(statements[2]).Value);
        Assert.Null(Assert.IsType<ThrowStatement>(statements[3]).Value);
        Assert.NotNull(Assert.IsType<ThrowStatement>(statements[4]).Value);
    }

    [Fact]
    public void ParsesTryWithCatchClausesAndFinally()
    {
        var tryStatement = Only<TryStatement>("try { A(); } catch (ArgumentException e) { } catch (Exception) { } finally { B(); }");
        Assert.Equal(2, tryStatement.Catches.Count);
        Assert.Equal("e", tryStatement.Catches[0].Name);
        Assert.Null(tryStatement.Catches[1].Name);
        Assert.NotNull(tryStatement.FinallyBlock);
    }

    [Fact]
    public void ParsesCatchAllAndFinallyOnlyTries()
    {
        var catchAll = Only<TryStatement>("try { } catch { }");
        Assert.Null(catchAll.Catches[0].Type);
        var finallyOnly = Only<TryStatement>("try { } finally { }");
        Assert.Empty(finallyOnly.Catches);
    }

    [Fact]
    public void ParsesGotoAndLabels()
    {
        var statements = Body("retry: x++; goto retry;");
        var labeled = Assert.IsType<LabeledStatement>(statements[0]);
        Assert.Equal("retry", labeled.Label);
        Assert.IsType<ExpressionStatement>(labeled.Statement);
        Assert.Equal("retry", Assert.IsType<GotoStatement>(statements[1]).Label);
    }

    [Theory]
    [InlineData("a = 1;")]
    [InlineData("a += 1;")]
    [InlineData("a++;")]
    [InlineData("--a;")]
    [InlineData("F(a);")]
    [InlineData("new Foo();")]
    public void AllowedStatementExpressionsParseWithoutDiagnostics(string statement) => Assert.Single(Body(statement));

    [Fact]
    public void ParsesStatementsInsideLambdaBlocks()
    {
        var statement = Only<ExpressionStatement>("Run(() => { return 1; });");
        var invocation = Assert.IsType<InvocationExpression>(statement.Expression);
        var lambda = Assert.IsType<LambdaExpression>(Assert.Single(invocation.Arguments).Value);
        Assert.IsType<Block>(lambda.Body);
    }
}
