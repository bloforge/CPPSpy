using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxParserDeclarationTests
{
    private static SyntaxTree ParseClean(string text)
    {
        SyntaxTree tree = SyntaxTree.Parse(text);
        Assert.Empty(tree.Diagnostics);
        return tree;
    }

    private static ClassDeclaration OnlyClass(string text) => Assert.IsType<ClassDeclaration>(Assert.Single(ParseClean(text).Root.Types));

    private static MemberDeclaration OnlyMember(string body) => Assert.Single(OnlyClass("class C { " + body + " }").Members);

    [Fact]
    public void ParsesPlainUsingsStaticUsingsAndAliases()
    {
        var root = ParseClean("using System; using static System.Math; using Text = System.Text; class C {}").Root;
        Assert.Equal(3, root.Usings.Count);
        Assert.Equal(("System", null, false), (root.Usings[0].Name, root.Usings[0].Alias, root.Usings[0].IsStatic));
        Assert.Equal(("System.Math", null, true), (root.Usings[1].Name, root.Usings[1].Alias, root.Usings[1].IsStatic));
        Assert.Equal(("System.Text", "Text", false), (root.Usings[2].Name, root.Usings[2].Alias, root.Usings[2].IsStatic));
    }

    [Fact]
    public void ParsesFileScopedNamespaceAroundTheRestOfTheFile()
    {
        var root = ParseClean("namespace A.B;\nclass C {}\nstruct S {}").Root;
        var ns = Assert.Single(root.Namespaces);
        Assert.Equal("A.B", ns.Name);
        Assert.Equal(2, ns.Types.Count);
        Assert.Empty(root.Types);
    }

    [Fact]
    public void ParsesBlockNamespaceWithNestedNamespace()
    {
        var root = ParseClean("namespace Outer { using System; namespace Inner { class C {} } class D {} }").Root;
        var outer = Assert.Single(root.Namespaces);
        Assert.Equal("Outer", outer.Name);
        Assert.Single(outer.Usings);
        Assert.Equal("Inner", Assert.Single(outer.Namespaces).Name);
        Assert.Equal("D", Assert.Single(outer.Types).Name);
    }

    [Fact]
    public void ParsesTopLevelTypesWithoutANamespace()
    {
        var root = ParseClean("class A {} enum B { X } delegate void C();").Root;
        Assert.Empty(root.Namespaces);
        Assert.Equal(3, root.Types.Count);
    }

    [Fact]
    public void ParsesClassWithModifiersBasesAndConstraints()
    {
        var cls = OnlyClass("public abstract partial class Box<in T, out U> : Base<T>, IDisposable where T : class, new() where U : struct { }");
        Assert.Equal(new[] { "public", "abstract", "partial" }, cls.Modifiers);
        Assert.Equal("Box", cls.Name);
        Assert.Equal(ClassKind.Class, cls.Kind);
        Assert.Equal(new[] { "T", "U" }, cls.TypeParameters.Select(p => p.Name));
        Assert.Equal(2, cls.BaseTypes.Count);
        Assert.Equal(new[] { ConstraintKind.Class, ConstraintKind.New, ConstraintKind.Struct }, cls.Constraints.Select(c => c.Kind));
        Assert.Equal(new[] { "T", "T", "U" }, cls.Constraints.Select(c => c.TypeParameter));
    }

    [Theory]
    [InlineData("struct S { }", ClassKind.Struct)]
    [InlineData("interface I { void M(); }", ClassKind.Interface)]
    [InlineData("class K { }", ClassKind.Class)]
    public void ParsesEachClassKind(string text, ClassKind kind) => Assert.Equal(kind, OnlyClass(text).Kind);

    [Fact]
    public void ParsesEnumWithUnderlyingTypeAndValues()
    {
        var e = Assert.IsType<EnumDeclaration>(Assert.Single(ParseClean("public enum Flags : byte { None = 0, A = 1 << 1, B, }").Root.Types));
        Assert.Equal("Flags", e.Name);
        Assert.Equal("byte", Assert.IsType<PredefinedType>(e.UnderlyingType).Keyword);
        Assert.Equal(new[] { "None", "A", "B" }, e.Members.Select(m => m.Name));
        Assert.Null(e.Members[2].Value);
        Assert.IsType<BinaryExpression>(e.Members[1].Value);
    }

    [Fact]
    public void ParsesEnumWithoutUnderlyingTypeOrTrailingComma()
    {
        var e = Assert.IsType<EnumDeclaration>(Assert.Single(ParseClean("enum E { X, Y }").Root.Types));
        Assert.Null(e.UnderlyingType);
        Assert.Equal(2, e.Members.Count);
    }

    [Fact]
    public void ParsesDelegateDeclaration()
    {
        var d = Assert.IsType<DelegateDeclaration>(Assert.Single(ParseClean("public delegate int Handler(string name, ref int count);").Root.Types));
        Assert.Equal("Handler", d.Name);
        Assert.Equal("int", Assert.IsType<PredefinedType>(d.ReturnType).Keyword);
        Assert.Equal(new[] { RefKind.None, RefKind.Ref }, d.Parameters.Select(p => p.RefKind));
    }

    [Fact]
    public void ParsesNestedTypesAsMembers()
    {
        var cls = OnlyClass("class Outer { class Inner { } enum Kind { A } }");
        Assert.Equal(new[] { "Inner", "Kind" }, cls.Members.Cast<TypeDeclaration>().Select(t => t.Name));
    }

    [Fact]
    public void ParsesFieldsWithDeclaratorsAndInitializers()
    {
        var field = Assert.IsType<FieldDeclaration>(OnlyMember("public static const int X = 1, Y;"));
        Assert.Equal(new[] { "public", "static", "const" }, field.Modifiers);
        Assert.Equal(new[] { "X", "Y" }, field.Variables.Select(v => v.Name));
        Assert.NotNull(field.Variables[0].Initializer);
        Assert.Null(field.Variables[1].Initializer);
    }

    [Fact]
    public void ParsesArrayFieldWithInitializerList()
    {
        var field = Assert.IsType<FieldDeclaration>(OnlyMember("int[] values = { 1, 2, 3 };"));
        Assert.IsType<InitializerExpression>(field.Variables[0].Initializer);
    }

    [Fact]
    public void ParsesMethodWithGenericsParametersAndBody()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("public static T Pick<T>(T a, out int b, ref string c, in double d, params int[] e) where T : class { return a; }"));
        Assert.Equal("Pick", method.Name);
        Assert.Equal(new[] { "public", "static" }, method.Modifiers);
        Assert.Equal("T", Assert.IsType<NamedType>(method.ReturnType).Name);
        Assert.Equal(new[] { "T" }, method.TypeParameters.Select(p => p.Name));
        Assert.Equal(new[] { RefKind.None, RefKind.Out, RefKind.Ref, RefKind.In, RefKind.None }, method.Parameters.Select(p => p.RefKind));
        Assert.Equal(new[] { false, false, false, false, true }, method.Parameters.Select(p => p.IsParams));
        Assert.IsType<ArrayType>(method.Parameters[4].Type);
        Assert.Single(method.Constraints);
        Assert.Single(method.Body!.Statements);
    }

    [Fact]
    public void ParsesAbstractAndInterfaceMethodsWithoutBodies()
    {
        var iface = OnlyClass("interface I { void Run(); int Count { get; } }");
        var method = Assert.IsType<MethodDeclaration>(Assert.Single(iface.Members.OfType<MethodDeclaration>(), m => m.Name == "Run"));
        Assert.Null(method.Body);
    }

    [Fact]
    public void ExpressionBodiedVoidMethodBecomesExpressionStatement()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("void Log() => Console.Write(1);"));
        Assert.IsType<ExpressionStatement>(Assert.Single(method.Body!.Statements));
    }

    [Fact]
    public void ExpressionBodiedMethodBecomesReturn()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("int Twice(int x) => x * 2;"));
        Assert.IsType<ReturnStatement>(Assert.Single(method.Body!.Statements));
    }

    [Fact]
    public void ParsesExplicitInterfaceMethodNameAsDottedName()
    {
        var method = Assert.IsType<MethodDeclaration>(OnlyMember("void IDisposable.Dispose() { }"));
        Assert.Equal("IDisposable.Dispose", method.Name);
    }

    [Fact]
    public void ParsesConstructorsWithInitializers()
    {
        var cls = OnlyClass("class C : B { static C() { } public C(int x) : base(x, name: \"n\") { } C() : this(1) { } }");
        var ctors = cls.Members.OfType<ConstructorDeclaration>().ToArray();
        Assert.Equal(3, ctors.Length);
        Assert.Empty(ctors[0].Parameters);
        Assert.Equal(new[] { "static" }, ctors[0].Modifiers);
        Assert.True(ctors[1].Initializer!.IsBase);
        Assert.Equal("name", ctors[1].Initializer!.Arguments[1].Name);
        Assert.False(ctors[2].Initializer!.IsBase);
    }

    [Fact]
    public void ParsesConstructorWithoutBodyAsSemicolon()
    {
        var ctor = Assert.IsType<ConstructorDeclaration>(OnlyMember("extern C();"));
        Assert.Null(ctor.Body);
    }

    [Fact]
    public void ParsesAutoPropertiesAndAccessorModifiers()
    {
        var property = Assert.IsType<PropertyDeclaration>(OnlyMember("public int Hp { get; private set; }"));
        Assert.Equal(new[] { "get", "set" }, property.Accessors.Select(a => a.Kind));
        Assert.Null(property.Accessors[0].Body);
        Assert.Equal(new[] { "private" }, property.Accessors[1].Modifiers);
    }

    [Fact]
    public void ParsesBlockAccessorsWithBodies()
    {
        var property = Assert.IsType<PropertyDeclaration>(OnlyMember("int X { get { return x; } set { x = value; } }"));
        Assert.All(property.Accessors, a => Assert.NotNull(a.Body));
    }

    [Fact]
    public void ExpressionBodiedPropertyHasAGetter()
    {
        var property = Assert.IsType<PropertyDeclaration>(OnlyMember("public int Q => 3;"));
        Assert.Equal("get", Assert.Single(property.Accessors).Kind);
        Assert.IsType<ReturnStatement>(Assert.Single(property.Accessors[0].Body!.Statements));
    }

    [Fact]
    public void AttributesAreSkipped()
    {
        var cls = OnlyClass("[Serializable, Obsolete(\"x\")] [Flag] public class C { [Hidden] public int A; }");
        Assert.Equal("C", cls.Name);
        Assert.Equal(new[] { "public" }, cls.Modifiers);
        Assert.Single(cls.Members);
    }

    [Fact]
    public void StraySemicolonsBetweenMembersAreAllowed()
    {
        var cls = OnlyClass("class C { int a;; void M() {} ; }");
        Assert.Equal(2, cls.Members.Count);
    }

    [Fact]
    public void ParsesNullableAndArrayFieldTypes()
    {
        var field = Assert.IsType<FieldDeclaration>(OnlyMember("int?[,] grid;"));
        var array = Assert.IsType<ArrayType>(field.Type);
        Assert.Equal(2, array.Rank);
        Assert.IsType<NullableType>(array.ElementType);
    }

    [Fact]
    public void SpansCoverTheDeclarationText()
    {
        const string text = "class C { int X; }";
        var cls = OnlyClass(text);
        Assert.Equal(text, text.Substring(cls.Span.Start, cls.Span.Length));
        Assert.Equal("int X;", text.Substring(cls.Members[0].Span.Start, cls.Members[0].Span.Length));
    }
}
