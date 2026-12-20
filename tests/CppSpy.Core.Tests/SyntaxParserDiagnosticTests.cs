using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxParserDiagnosticTests
{
    private static List<Diagnostic> Diagnose(string text) => SyntaxTree.Parse(text).Diagnostics.ToList();

    private static void AssertCode(string text, string code)
    {
        Assert.Contains(Diagnose(text), d => d.Code == code);
    }

    [Theory]
    [InlineData("class C { ` }", "SYN001", "unexpected character '`'")]
    [InlineData("class C { string s = \"abc; }", "SYN002", "unterminated string literal")]
    [InlineData("class C { char c = ''; }", "SYN003", "empty character literal")]
    [InlineData("class C { } /* open", "SYN004", "unterminated comment")]
    [InlineData("class C { string s = \"\\q\"; }", "SYN005", "unrecognized escape sequence")]
    [InlineData("class C { ulong x = 18446744073709551616; }", "SYN006", "integer literal is too large")]
    [InlineData("class C { int x = 1uu; }", "SYN007", "invalid numeric literal")]
    [InlineData("class C { string s = $\"abc {x\"; }", "SYN008", "unterminated interpolated string")]
    [InlineData("class C { string s = $\"a } b\"; }", "SYN009", "unescaped '}' in interpolated string")]
    [InlineData("class C { void M() { int x = 1 } }", "SYN010", "expected ';'")]
    [InlineData("class C { void (){} }", "SYN011", "expected identifier")]
    [InlineData("class C { void M() { int x = ; } }", "SYN012", "expected expression")]
    [InlineData("class C { 5 x; }", "SYN013", "expected type")]
    [InlineData("class C {} 5", "SYN014", "expected type declaration")]
    [InlineData("class C { void M() { 1 + 2; } }", "SYN017", "only assignment, call, increment, decrement and object creation can be used as a statement")]
    [InlineData("class C { void M() { else { } } }", "SYN018", "unexpected 'else' without 'if'")]
    [InlineData("class C { void M() { string s = $\"{x,y}\"; } }", "SYN020", "alignment must be a constant integer")]
    [InlineData("class C { void M() { try { } } }", "SYN021", "expected catch or finally")]
    public void ReportsDiagnosticForEachProblem(string text, string code, string message)
    {
        var diagnostic = Assert.Single(Diagnose(text).Where(d => d.Code == code));
        Assert.Equal(message, diagnostic.Message);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [Theory]
    [InlineData("class C { void M() { ")]
    [InlineData("class C { void M() { if (x ")]
    [InlineData("namespace N { class C { ")]
    public void UnclosedBlocksReportExpectedBrace(string text) => AssertCode(text, "SYN010");

    [Fact]
    public void MissingSemicolonIsReportedAtTheEndOfThePreviousToken()
    {
        const string text = "class C { void M() { int x = 1 } }";
        var diagnostic = Assert.Single(Diagnose(text).Where(d => d.Code == "SYN010"));
        Assert.Equal(text.IndexOf("1 }", StringComparison.Ordinal) + 1, diagnostic.Span.Start);
        Assert.Equal(0, diagnostic.Span.Length);
    }

    [Fact]
    public void MissingNameInMethodIsAnIdentifierError()
    {
        AssertCode("class C { int = 5; }", "SYN011");
    }

    [Fact]
    public void UnsupportedOperatorsEventAccessorsAndLockStatementsAreNamed()
    {
        Assert.Contains(Diagnose("class C { public static int operator +(C a, C b) => 0; }"), d => d.Message == "not supported: operators and finalizers");
        Assert.Contains(Diagnose("class C { event System.EventHandler E { add { } remove { } } }"), d => d.Message == "not supported: event accessors");
        Assert.Contains(Diagnose("class C { void M() { lock (this) { } } }"), d => d.Message == "not supported: lock statements");
        Assert.Contains(Diagnose("class C { void M() { checked(1); } }"), d => d.Code == "SYN016");
    }

    [Fact]
    public void ExpressionTokenErrorsDoNotSwallowTheNextStatement()
    {
        var tree = SyntaxTree.Parse("class C { void M() { int x = ; int y = 2; } }");
        var method = Assert.IsType<MethodDeclaration>(Assert.Single(((ClassDeclaration)tree.Root.Types[0]).Members));
        Assert.Equal(2, method.Body!.Statements.Count);
        Assert.Equal("y", Assert.Single(((LocalDeclaration)method.Body.Statements[1]).Variables).Name);
    }

    [Fact]
    public void BrokenMemberDoesNotHideLaterMembers()
    {
        var tree = SyntaxTree.Parse("class C { void A() { int x = 1 } void B() { } int Field; }");
        var members = ((ClassDeclaration)tree.Root.Types[0]).Members;
        Assert.Equal(new[] { "A", "B", "Field" }, members.Select(m => m switch
        {
            MethodDeclaration method => method.Name,
            FieldDeclaration field => field.Variables[0].Name,
            _ => "?",
        }));
        Assert.NotEmpty(tree.Diagnostics);
    }

    [Fact]
    public void BrokenStatementDoesNotHideLaterStatements()
    {
        var tree = SyntaxTree.Parse("class C { void M() { ) ; Run(); } }");
        var method = Assert.IsType<MethodDeclaration>(Assert.Single(((ClassDeclaration)tree.Root.Types[0]).Members));
        Assert.Contains(method.Body!.Statements, s => s is ExpressionStatement { Expression: InvocationExpression });
        Assert.NotEmpty(tree.Diagnostics);
    }

    [Fact]
    public void DiagnosticsAreSortedByPositionAndAtMostOnePerPosition()
    {
        var diagnostics = Diagnose("class C { void M() { int a = ; int b = ; int c = ; } }");
        Assert.Equal(diagnostics.OrderBy(d => d.Span.Start).Select(d => d.Span.Start), diagnostics.Select(d => d.Span.Start));
        Assert.Equal(diagnostics.Count, diagnostics.Select(d => d.Span.Start).Distinct().Count());
    }

    [Fact]
    public void EmptyInputIsAnEmptyUnitWithoutDiagnostics()
    {
        var tree = SyntaxTree.Parse("");
        Assert.Empty(tree.Diagnostics);
        Assert.Empty(tree.Root.Types);
        Assert.Equal(0, tree.Root.Span.Length);
    }

    [Theory]
    [InlineData("}")]
    [InlineData(")")]
    [InlineData("class")]
    [InlineData("class C : {")]
    [InlineData("class C<T { }")]
    [InlineData("enum E { 1 }")]
    [InlineData("interface I { int P { get set; } }")]
    [InlineData("delegate ;")]
    [InlineData("using ;")]
    [InlineData("namespace")]
    [InlineData("[")]
    [InlineData("$\"{")]
    [InlineData("'")]
    [InlineData("\"")]
    [InlineData("@\"")]
    [InlineData("/*")]
    public void MalformedInputNeverThrows(string text)
    {
        var tree = SyntaxTree.Parse(text);
        Assert.NotEmpty(tree.Diagnostics);
    }

    [Fact]
    public void EveryTruncationOfAValidScriptParsesWithoutThrowing()
    {
        const string script = "using System;\nnamespace N;\npublic class C<T> : B, I where T : class\n{\n    public static int X = 1, Y;\n    [Obsolete] public C(int a) : base(a) { }\n    public int P { get; private set; }\n    public int Q => X + 1;\n    public void M(ref int a, out int b, params object[] rest)\n    {\n        var list = new List<int> { 1, 2 };\n        for (int i = 0; i < list.Count; i++) { a += (int)list[i] * -2; }\n        foreach (var v in list) Console.WriteLine($\"v={v,4:N2} {{ok}} {(a > 0 ? \"p\" : \"q\")}\");\n        switch (a) { case 1: case 2: break; default: break; }\n        try { throw new Exception(\"x\"); } catch (Exception e) when (a > 0) { } finally { b = a; }\n        do a--; while (a > 0);\n        Func(x => x * 2, new int[2, 3], default(int), typeof(string), o is string s ? s : null);\n    }\n}\n";
        for (int length = 0; length <= script.Length; length++)
        {
            SyntaxTree tree = SyntaxTree.Parse(script[..length]);
            Assert.NotNull(tree.Root);
        }
    }

    [Fact]
    public void EveryCharacterDeletionOfAValidScriptParsesWithoutThrowing()
    {
        const string script = "class C { void M(int a) { var b = new[] { a, a + 1 }; if (a > b[0]) return; else Run(a?.ToString()); } }";
        for (int index = 0; index < script.Length; index++)
        {
            SyntaxTree tree = SyntaxTree.Parse(script.Remove(index, 1));
            Assert.NotNull(tree.Root);
        }
    }

    [Fact]
    public void LineColumnMapsOffsetsToOneBasedPositions()
    {
        var source = new SourceText("ab\ncd\r\nef");
        Assert.Equal((1, 1), source.LineColumn(0));
        Assert.Equal((1, 3), source.LineColumn(2));
        Assert.Equal((2, 1), source.LineColumn(3));
        Assert.Equal((3, 1), source.LineColumn(7));
        Assert.Equal(3, source.LineCount);
    }

    [Fact]
    public void LineColumnClampsOffsetsOutsideTheText()
    {
        var source = new SourceText("x");
        Assert.Equal((1, 2), source.LineColumn(99));
        Assert.Equal((1, 1), source.LineColumn(-4));
    }
}
