using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxParserSupportTests
{
    private static SyntaxTree ParseClean(string source)
    {
        SyntaxTree tree = SyntaxTree.Parse(source);
        Assert.Empty(tree.Diagnostics);
        return tree;
    }

    private static List<Statement> Body(string statements)
    {
        var tree = ParseClean("class C { void M() { " + statements + " } }");
        var method = Assert.IsType<MethodDeclaration>(Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members));
        return method.Body!.Statements.ToList();
    }

    [Fact]
    public void GlobalAliasIsDroppedFromQualifiedTypesAndNames()
    {
        var statements = Body("throw new global::System.NotSupportedException(\"x\"); object o = global::System.String.Empty;");
        var thrown = Assert.IsType<ThrowStatement>(statements[0]);
        var creation = Assert.IsType<ObjectCreationExpression>(thrown.Value);
        var type = Assert.IsType<NamedType>(creation.Type);
        Assert.Equal("NotSupportedException", type.Name);
        Assert.IsType<MemberAccessExpression>(Assert.IsType<LocalDeclaration>(statements[1]).Variables[0].Initializer);
    }

    [Fact]
    public void ThrowExpressionsParseInValuePositions()
    {
        var statements = Body("float num = throw new global::System.NotSupportedException(\"x\"); int y = a == 0 ? b : throw new System.Exception();");
        var first = Assert.IsType<LocalDeclaration>(statements[0]);
        Assert.IsType<ThrowExpression>(first.Variables[0].Initializer);
        Assert.IsType<ConditionalExpression>(Assert.IsType<LocalDeclaration>(statements[1]).Variables[0].Initializer);
    }

    [Fact]
    public void LockStatementParsesTargetAndBody()
    {
        var lockStatement = Assert.IsType<LockStatement>(Body("lock (this) { }")[0]);
        Assert.IsType<ThisExpression>(lockStatement.Target);
        Assert.IsType<Block>(lockStatement.Body);
    }

    [Fact]
    public void UsingStatementParsesDeclarationOrExpression()
    {
        var declared = Assert.IsType<UsingStatement>(Body("using (var stream = Open()) { }")[0]);
        Assert.NotNull(declared.Declaration);
        Assert.Null(declared.Resource);
        var existing = Assert.IsType<UsingStatement>(Body("using (stream) Close();")[0]);
        Assert.Null(existing.Declaration);
        Assert.IsType<NameExpression>(existing.Resource);
        Assert.IsType<ExpressionStatement>(existing.Body);
    }

    [Fact]
    public void OutVarAndOutTypedDeclarationsParseAsArguments()
    {
        var statements = Body("int.TryParse(s, out var x); M(out int y, out string z);");
        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(statements[0]).Expression);
        var declaration = Assert.IsType<DeclarationExpression>(call.Arguments[1].Value);
        Assert.Equal("x", declaration.Name);
        Assert.Null(declaration.Type);
        var typed = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(statements[1]).Expression);
        Assert.Equal("int", Assert.IsType<PredefinedType>(Assert.IsType<DeclarationExpression>(typed.Arguments[0].Value).Type).Keyword);
    }

    [Fact]
    public void OutOfPlainNameStaysAnExpression()
    {
        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(Body("M(out value);")[0]).Expression);
        Assert.IsType<NameExpression>(call.Arguments[0].Value);
    }

    [Fact]
    public void IsTypeWithPatternVariableKeepsTheDesignation()
    {
        var statements = Body("bool b = o is string s;");
        var isTest = Assert.IsType<IsExpression>(Assert.IsType<LocalDeclaration>(statements[0]).Variables[0].Initializer);
        Assert.Equal("s", isTest.Designation);
        var plain = Assert.IsType<IsExpression>(Assert.IsType<LocalDeclaration>(Body("bool c = o is string;")[0]).Variables[0].Initializer);
        Assert.Null(plain.Designation);
    }

    [Fact]
    public void EventAccessorBlocksParse()
    {
        var tree = ParseClean("class C { event System.EventHandler E { add { } remove { } } }");
        var member = Assert.IsType<EventDeclaration>(Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members));
        Assert.Equal(new[] { "add", "remove" }, member.Accessors.Select(a => a.Kind));
    }

    [Fact]
    public void FieldLikeEventHasNoAccessors()
    {
        var tree = ParseClean("class C { event System.EventHandler E; }");
        var member = Assert.IsType<EventDeclaration>(Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members));
        Assert.Empty(member.Accessors);
    }

    [Fact]
    public void ParameterAttributesAreKept()
    {
        var tree = ParseClean("class C { void M([Obsolete(\"old\")] [CompilerGenerated] int a, int b) { } }");
        var method = Assert.IsType<MethodDeclaration>(Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members));
        Assert.Equal(new[] { "Obsolete", "CompilerGenerated" }, method.Parameters[0].Attributes);
        Assert.Empty(method.Parameters[1].Attributes);
    }

    [Fact]
    public void NullableObjectCreationParses()
    {
        var statements = Body("nullable = new Vector3?(a); int[] values = new int[n];");
        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(statements[0]).Expression);
        var creation = Assert.IsType<ObjectCreationExpression>(assignment.Value);
        Assert.IsType<NullableType>(creation.Type);
    }

    [Fact]
    public void JaggedArrayCreationWithOuterLengthParses()
    {
        var statements = Body("int[][] array = new int[n][];");
        var declaration = Assert.IsType<LocalDeclaration>(statements[0]);
        var creation = Assert.IsType<ArrayCreationExpression>(declaration.Variables[0].Initializer);
        Assert.IsType<ArrayType>(creation.ElementType);
    }

    [Fact]
    public void PointerTypedLocalsParse()
    {
        var statements = Body("int* ptr = Ptr; void* buffer = nativeArray.m_Buffer;");
        var local = Assert.IsType<LocalDeclaration>(statements[0]);
        Assert.IsType<PointerType>(local.Type);
        Assert.IsType<PointerType>(Assert.IsType<LocalDeclaration>(statements[1]).Type);
    }

    [Fact]
    public void ExplicitInterfaceMemberWithGenericArgumentsKeepsItsName()
    {
        var tree = ParseClean("class C { object System.Collections.Generic.IEnumerator<System.Object>.Current { get; } }");
        var property = Assert.IsType<PropertyDeclaration>(Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members));
        Assert.Equal("System.Collections.Generic.IEnumerator<System.Object>.Current", property.Name);
    }

    [Fact]
    public void NullableArrayCreationParses()
    {
        var statements = Body("values = new InputFeatureUsage<bool>?[2];");
        var creation = Assert.IsType<ArrayCreationExpression>(Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(statements[0]).Expression).Value);
        Assert.IsType<NullableType>(creation.ElementType);
    }

    [Fact]
    public void StaticConstructorNamedAfterItsClassParses()
    {
        var tree = ParseClean("class __c { static __c() { } }");
        Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members);
    }
}
