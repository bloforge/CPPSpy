using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxParserAttributeTests
{
    private static MemberDeclaration OnlyMember(string text)
    {
        SyntaxTree tree = SyntaxTree.Parse("class C { " + text + " }");
        Assert.Empty(tree.Diagnostics);
        return Assert.Single(((ClassDeclaration)tree.Root.Types[0]).Members);
    }

    [Fact]
    public void MethodKeepsItsAttributeNamesWithoutArguments()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("[Replace] [Obsolete(\"old\", true)] public void M() { }"));
        Assert.Equal(new[] { "Replace", "Obsolete" }, method.Attributes);
    }

    [Fact]
    public void SeveralAttributesInOneListAndQualifiedNames()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("[Prefix, CppSpy.Hooks.Postfix(3)] void M() { }"));
        Assert.Equal(new[] { "Prefix", "CppSpy.Hooks.Postfix" }, method.Attributes);
    }

    [Fact]
    public void AttributeTargetPrefixIsNotAName()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("[return: Named] int M() => 1;"));
        Assert.Equal(new[] { "Named" }, method.Attributes);
    }

    [Fact]
    public void MembersWithoutAttributesHaveAnEmptyList()
    {
        Assert.Empty(OnlyMember("void M() { }").Attributes);
        Assert.Empty(OnlyMember("int F;").Attributes);
    }

    [Fact]
    public void FieldsAndPropertiesKeepAttributes()
    {
        Assert.Equal(new[] { "SerializeField" }, OnlyMember("[SerializeField] int f;").Attributes);
        Assert.Equal(new[] { "Tooltip" }, OnlyMember("[Tooltip(\"x\")] public int P { get; set; }").Attributes);
    }

    [Fact]
    public void AccessorsKeepTheirOwnAttributes()
    {
        var property = Assert.IsType<PropertyDeclaration>(OnlyMember("public int P { [Hook] get { return 1; } set { } }"));
        Assert.Equal(new[] { "Hook" }, property.Accessors[0].Attributes);
        Assert.Empty(property.Accessors[1].Attributes);
    }

    [Fact]
    public void TypesKeepAttributesAtTopLevelAndInsideClasses()
    {
        var root = SyntaxTree.Parse("[Serializable] class A { [Nested] class B { } }");
        Assert.Empty(root.Diagnostics);
        var outer = Assert.IsType<ClassDeclaration>(Assert.Single(root.Root.Types));
        Assert.Equal(new[] { "Serializable" }, outer.Attributes);
        Assert.Equal(new[] { "Nested" }, Assert.IsType<ClassDeclaration>(Assert.Single(outer.Members)).Attributes);
    }

    [Fact]
    public void ParameterAttributesAreStillDropped()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("void M([Dropped] int a) { }"));
        Assert.Equal("a", Assert.Single(method.Parameters).Name);
    }

    [Fact]
    public void IndexerWithGetAndSetAccessors()
    {
        var indexer = Assert.IsType<IndexerDeclaration>(OnlyMember("public int this[int key] { get; set; }"));
        Assert.Equal("int", Assert.IsType<PredefinedType>(indexer.Type).Keyword);
        Assert.Equal("key", Assert.Single(indexer.Parameters).Name);
        Assert.Equal(new[] { "get", "set" }, indexer.Accessors.Select(a => a.Kind));
    }

    [Fact]
    public void ExpressionBodiedIndexerHasAGetter()
    {
        var indexer = Assert.IsType<IndexerDeclaration>(OnlyMember("int this[int a, int b] => a + b;"));
        Assert.Equal(2, indexer.Parameters.Count);
        Assert.Equal("get", Assert.Single(indexer.Accessors).Kind);
    }

    [Fact]
    public void EventFieldKeepsTypeAndName()
    {
        var evt = Assert.IsType<EventDeclaration>(OnlyMember("public event Action<string> Changed;"));
        Assert.Equal("Changed", evt.Name);
        Assert.Equal(new[] { "public" }, evt.Modifiers);
        Assert.IsType<NamedType>(evt.Type);
    }

    [Fact]
    public void ThrowExpressionIsAnOperand()
    {
        var tree = SyntaxTree.Parse("class C { void M() { var r = a ?? throw new E(); x = throw e; } }");
        Assert.Empty(tree.Diagnostics);
        var method = Assert.IsType<MethodDeclaration>(((ClassDeclaration)tree.Root.Types[0]).Members[0]);
        var coalesce = Assert.IsType<BinaryExpression>(((LocalDeclaration)method.Body!.Statements[0]).Variables[0].Initializer);
        Assert.IsType<ThrowExpression>(coalesce.Right);
        var assignment = Assert.IsType<AssignmentExpression>(((ExpressionStatement)method.Body.Statements[1]).Expression);
        Assert.IsType<ThrowExpression>(assignment.Value);
    }

    [Fact]
    public void ThrowExpressionAsCallArgument()
    {
        var tree = SyntaxTree.Parse("class C { void M() { F(throw new X(\"m\"), default, default); } }");
        Assert.Empty(tree.Diagnostics);
    }
}
