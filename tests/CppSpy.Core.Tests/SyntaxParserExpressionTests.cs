using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxParserExpressionTests
{
    private static Expression Parse(string expression)
    {
        SyntaxTree tree = SyntaxTree.Parse("class C { void M() { var r = " + expression + "; } }");
        Assert.Empty(tree.Diagnostics);
        var method = Assert.IsType<MethodDeclaration>(Assert.Single(Assert.IsType<ClassDeclaration>(Assert.Single(tree.Root.Types)).Members));
        var local = Assert.IsType<LocalDeclaration>(Assert.Single(method.Body!.Statements));
        return local.Variables[0].Initializer!;
    }

    private static NameExpression Name(Expression expression, string name)
    {
        var found = Assert.IsType<NameExpression>(expression);
        Assert.Equal(name, found.Name);
        return found;
    }

    [Fact]
    public void MultiplicationBindsTighterThanAddition()
    {
        var sum = Assert.IsType<BinaryExpression>(Parse("a + b * c"));
        Assert.Equal("+", sum.Operator);
        Assert.Equal("*", Assert.IsType<BinaryExpression>(sum.Right).Operator);
    }

    [Fact]
    public void SubtractionIsLeftAssociative()
    {
        var outer = Assert.IsType<BinaryExpression>(Parse("a - b - c"));
        Assert.IsType<BinaryExpression>(outer.Left);
        Name(outer.Right, "c");
    }

    [Fact]
    public void LogicalAndBindsTighterThanOr()
    {
        var or = Assert.IsType<BinaryExpression>(Parse("a || b && c"));
        Assert.Equal("||", or.Operator);
        Assert.Equal("&&", Assert.IsType<BinaryExpression>(or.Right).Operator);
    }

    [Fact]
    public void CoalesceIsRightAssociative()
    {
        var outer = Assert.IsType<BinaryExpression>(Parse("a ?? b ?? c"));
        Name(outer.Left, "a");
        Assert.Equal("??", Assert.IsType<BinaryExpression>(outer.Right).Operator);
    }

    [Fact]
    public void BitwisePrecedenceIsAndThenXorThenOr()
    {
        var or = Assert.IsType<BinaryExpression>(Parse("a | b ^ c & d"));
        Assert.Equal("|", or.Operator);
        var xor = Assert.IsType<BinaryExpression>(or.Right);
        Assert.Equal("^", xor.Operator);
        Assert.Equal("&", Assert.IsType<BinaryExpression>(xor.Right).Operator);
    }

    [Fact]
    public void ComparisonBindsLooserThanShiftAndTighterThanEquality()
    {
        var equal = Assert.IsType<BinaryExpression>(Parse("a << 1 < b == c"));
        Assert.Equal("==", equal.Operator);
        var less = Assert.IsType<BinaryExpression>(equal.Left);
        Assert.Equal("<", less.Operator);
        Assert.Equal("<<", Assert.IsType<BinaryExpression>(less.Left).Operator);
    }

    [Fact]
    public void ShiftOperatorsParseAsShifts()
    {
        Assert.Equal(">>", Assert.IsType<BinaryExpression>(Parse("a >> 2")).Operator);
        Assert.Equal("<<", Assert.IsType<BinaryExpression>(Parse("a << 2")).Operator);
    }

    [Fact]
    public void ConditionalIsRightAssociative()
    {
        var outer = Assert.IsType<ConditionalExpression>(Parse("a ? b : c ? d : e"));
        Name(outer.WhenTrue, "b");
        Assert.IsType<ConditionalExpression>(outer.WhenFalse);
    }

    [Fact]
    public void AssignmentIsRightAssociativeAndCompoundOperatorsAreKept()
    {
        var outer = Assert.IsType<AssignmentExpression>(Parse("a = b = c"));
        Assert.IsType<AssignmentExpression>(outer.Value);
        Assert.Equal(">>=", Assert.IsType<AssignmentExpression>(Parse("a >>= 2")).Operator);
        Assert.Equal("??=", Assert.IsType<AssignmentExpression>(Parse("a ??= b")).Operator);
    }

    [Theory]
    [InlineData("a == b", "==")]
    [InlineData("a != b", "!=")]
    [InlineData("a <= b", "<=")]
    [InlineData("a >= b", ">=")]
    [InlineData("a && b", "&&")]
    public void ComparisonAndLogicalOperatorsAreSingleTokens(string text, string op) => Assert.Equal(op, Assert.IsType<BinaryExpression>(Parse(text)).Operator);

    [Fact]
    public void LessThanIsNotMistakenForGenericArguments()
    {
        var and = Assert.IsType<BinaryExpression>(Parse("a < b && c > d"));
        Assert.Equal("&&", and.Operator);
        Assert.Equal("<", Assert.IsType<BinaryExpression>(and.Left).Operator);
    }

    [Fact]
    public void GenericMethodCallKeepsTypeArguments()
    {
        var call = Assert.IsType<InvocationExpression>(Parse("Make<int, string>(x)"));
        var callee = Assert.IsType<NameExpression>(call.Callee);
        Assert.Equal(new[] { "int", "string" }, callee.TypeArguments.Select(t => Assert.IsType<PredefinedType>(t).Keyword));
    }

    [Fact]
    public void GenericTypeAsStaticMemberTarget()
    {
        var access = Assert.IsType<MemberAccessExpression>(Parse("List<int>.Empty"));
        Assert.Equal("Empty", access.Name);
        Assert.Equal("List", Assert.IsType<NameExpression>(access.Target).Name);
    }

    [Fact]
    public void MemberAccessChainsAndElementAccess()
    {
        var element = Assert.IsType<ElementAccessExpression>(Parse("a.b.c[1, 2]"));
        Assert.Equal(2, element.Arguments.Count);
        var member = Assert.IsType<MemberAccessExpression>(element.Target);
        Assert.Equal("c", member.Name);
    }

    [Fact]
    public void InvocationArgumentsCanBeNamedAndByReference()
    {
        var call = Assert.IsType<InvocationExpression>(Parse("F(ref a, out b, in c, count: 3)"));
        Assert.Equal(new[] { RefKind.Ref, RefKind.Out, RefKind.In, RefKind.None }, call.Arguments.Select(a => a.RefKind));
        Assert.Equal("count", call.Arguments[3].Name);
    }

    [Fact]
    public void PrefixPostfixAndUnaryOperators()
    {
        Assert.Equal("++", Assert.IsType<PrefixExpression>(Parse("++a")).Operator);
        Assert.Equal("--", Assert.IsType<PostfixExpression>(Parse("a--")).Operator);
        Assert.Equal("!", Assert.IsType<PrefixExpression>(Parse("!b")).Operator);
        Assert.Equal("~", Assert.IsType<PrefixExpression>(Parse("~c")).Operator);
        var negation = Assert.IsType<PrefixExpression>(Parse("-(-x)"));
        Assert.IsType<ParenthesizedExpression>(negation.Operand);
    }

    [Fact]
    public void ParenthesizedExpressionKeepsItsParentheses()
    {
        var binary = Assert.IsType<BinaryExpression>(Parse("(a + b) * c"));
        Assert.IsType<ParenthesizedExpression>(binary.Left);
    }

    [Theory]
    [InlineData("(int)x")]
    [InlineData("(float)-x")]
    [InlineData("(uint)~x")]
    public void PredefinedTypeCastsTakeAnyOperand(string text) => Assert.IsType<CastExpression>(Parse(text));

    [Theory]
    [InlineData("(Foo)x")]
    [InlineData("(Foo)(x)")]
    [InlineData("(Foo)new Bar()")]
    [InlineData("(Foo<int>)x")]
    [InlineData("(Foo[])x")]
    [InlineData("(Foo?)x")]
    [InlineData("(Foo)\"text\"")]
    public void NamedTypeCastsTakeOperandsThatCannotBeBinary(string text) => Assert.IsType<CastExpression>(Parse(text));

    [Theory]
    [InlineData("(a) + b")]
    [InlineData("(a) - b")]
    [InlineData("(a) * b")]
    public void ParenthesizedNamesBeforeOperatorsAreNotCasts(string text) => Assert.IsType<BinaryExpression>(Parse(text));

    [Fact]
    public void CastIsReadAsTypeOnly()
    {
        var cast = Assert.IsType<CastExpression>(Parse("(Dictionary<string, int[]>)table"));
        var named = Assert.IsType<NamedType>(cast.Type);
        Assert.Equal(2, named.TypeArguments.Count);
        Assert.IsType<ArrayType>(named.TypeArguments[1]);
    }

    [Fact]
    public void IsAndAsOperators()
    {
        var test = Assert.IsType<IsExpression>(Parse("x is Foo"));
        Assert.Equal("Foo", Assert.IsType<NamedType>(test.Type).Name);
        var negated = Assert.IsType<PrefixExpression>(Parse("x is not Foo"));
        Assert.Equal("!", negated.Operator);
        Assert.IsType<IsExpression>(negated.Operand);
        Assert.IsType<AsExpression>(Parse("x as string"));
    }

    [Fact]
    public void IsNullBecomesAComparisonWithNull()
    {
        var equal = Assert.IsType<BinaryExpression>(Parse("x is null"));
        Assert.Equal("==", equal.Operator);
        Assert.Equal(LiteralKind.Null, Assert.IsType<LiteralExpression>(equal.Right).Kind);
        var notEqual = Assert.IsType<BinaryExpression>(Parse("x is not null"));
        Assert.Equal("!=", notEqual.Operator);
    }

    [Fact]
    public void TypeofDefaultAndThisAndBase()
    {
        Assert.IsType<TypeOfExpression>(Parse("typeof(int[])"));
        Assert.Equal("int", Assert.IsType<PredefinedType>(Assert.IsType<DefaultExpression>(Parse("default(int)")).Type).Keyword);
        Assert.Null(Assert.IsType<DefaultExpression>(Parse("default")).Type);
        Assert.IsType<ThisExpression>(Assert.IsType<MemberAccessExpression>(Parse("this.x")).Target);
        Assert.IsType<BaseExpression>(Assert.IsType<MemberAccessExpression>(Parse("base.Run")).Target);
    }

    [Fact]
    public void PredefinedTypeKeywordsAsMemberTargets()
    {
        var access = Assert.IsType<MemberAccessExpression>(Parse("int.MaxValue"));
        Assert.Equal("int", Assert.IsType<NameExpression>(access.Target).Name);
        Assert.Equal("string", Assert.IsType<NameExpression>(Assert.IsType<MemberAccessExpression>(Parse("string.Empty")).Target).Name);
    }

    [Fact]
    public void ObjectCreationWithArgumentsAndObjectInitializer()
    {
        var creation = Assert.IsType<ObjectCreationExpression>(Parse("new Foo(1, b: 2) { A = 3, B = { 4 } }"));
        Assert.Equal(2, creation.Arguments.Count);
        Assert.NotNull(creation.Initializer);
        Assert.IsType<AssignmentExpression>(creation.Initializer!.Items[0]);
        var nested = Assert.IsType<InitializerExpression>(Assert.IsType<AssignmentExpression>(creation.Initializer.Items[1]).Value);
        Assert.Single(nested.Items);
    }

    [Fact]
    public void ObjectCreationWithoutParentheses()
    {
        var creation = Assert.IsType<ObjectCreationExpression>(Parse("new Foo { A = 1 }"));
        Assert.Empty(creation.Arguments);
        Assert.NotNull(creation.Initializer);
    }

    [Fact]
    public void CollectionInitializerUsesItemsDirectly()
    {
        var creation = Assert.IsType<ObjectCreationExpression>(Parse("new List<int> { 1, 2, 3 }"));
        Assert.Equal(3, creation.Initializer!.Items.Count);
        Assert.Equal("int", Assert.IsType<PredefinedType>(Assert.Single(Assert.IsType<NamedType>(creation.Type!).TypeArguments)).Keyword);
    }

    [Fact]
    public void TargetTypedNewCreatesAnObjectWithoutAType()
    {
        var creation = Assert.IsType<ObjectCreationExpression>(Parse("new(1)"));
        Assert.Null(creation.Type);
        Assert.Single(creation.Arguments);
    }

    [Fact]
    public void SizedArrayCreation()
    {
        var array = Assert.IsType<ArrayCreationExpression>(Parse("new int[3]"));
        Assert.Equal("int", Assert.IsType<PredefinedType>(array.ElementType).Keyword);
        Assert.Single(array.Lengths);
        Assert.Equal(1, array.Rank);
        Assert.Null(array.Initializer);
    }

    [Fact]
    public void MultiDimensionalArrayCreation()
    {
        var array = Assert.IsType<ArrayCreationExpression>(Parse("new int[2, 3]"));
        Assert.Equal(2, array.Lengths.Count);
        Assert.Equal(2, array.Rank);
    }

    [Fact]
    public void ArrayCreationWithInitializer()
    {
        var array = Assert.IsType<ArrayCreationExpression>(Parse("new int[] { 1, 2 }"));
        Assert.Empty(array.Lengths);
        Assert.Equal(2, array.Initializer!.Items.Count);
    }

    [Fact]
    public void ImplicitlyTypedArrayCreation()
    {
        var array = Assert.IsType<ArrayCreationExpression>(Parse("new[] { \"a\" }"));
        Assert.Null(array.ElementType);
        Assert.Single(array.Initializer!.Items);
    }

    [Fact]
    public void JaggedArrayCreationKeepsTheElementArrayType()
    {
        var array = Assert.IsType<ArrayCreationExpression>(Parse("new int[3][]"));
        Assert.Single(array.Lengths);
        var element = Assert.IsType<ArrayType>(array.ElementType);
        Assert.Equal("int", Assert.IsType<PredefinedType>(element.ElementType).Keyword);
    }

    [Fact]
    public void RectangularArrayInitializerHasRowInitializers()
    {
        var array = Assert.IsType<ArrayCreationExpression>(Parse("new int[,] { { 1, 2 }, { 3, 4 } }"));
        Assert.Equal(2, array.Rank);
        Assert.All(array.Initializer!.Items, item => Assert.IsType<InitializerExpression>(item));
    }

    [Fact]
    public void LambdasWithImplicitTypedAndBlockBodies()
    {
        var single = Assert.IsType<LambdaExpression>(Parse("x => x + 1"));
        Assert.Null(Assert.Single(single.Parameters).Type);
        Assert.IsType<BinaryExpression>(single.Body);
        var typed = Assert.IsType<LambdaExpression>(Parse("(a, int b) => a"));
        Assert.Equal(new[] { null, "int" }, typed.Parameters.Select(p => p.Type is PredefinedType t ? t.Keyword : null));
        var block = Assert.IsType<LambdaExpression>(Parse("() => { }"));
        Assert.Empty(block.Parameters);
        Assert.IsType<Block>(block.Body);
    }

    [Fact]
    public void DecimalLiteralIsADecimal()
    {
        var literal = Assert.IsType<LiteralExpression>(Parse("10m"));
        Assert.Equal(10m, literal.Value);
        Assert.Equal("m", literal.Suffix);
    }

    [Theory]
    [InlineData("'c'", LiteralKind.Character, 'c', "")]
    [InlineData("\"text\"", LiteralKind.String, "text", "")]
    [InlineData("true", LiteralKind.Boolean, true, "")]
    [InlineData("null", LiteralKind.Null, null, "")]
    [InlineData("0xFFu", LiteralKind.Integer, 255UL, "u")]
    [InlineData("1.5f", LiteralKind.Real, 1.5f, "f")]
    [InlineData("2.5", LiteralKind.Real, 2.5, "")]
    public void LiteralsKeepKindValueAndSuffix(string text, LiteralKind kind, object? value, string suffix)
    {
        var literal = Assert.IsType<LiteralExpression>(Parse(text));
        Assert.Equal(kind, literal.Kind);
        Assert.Equal(value, literal.Value);
        Assert.Equal(suffix, literal.Suffix);
    }

    [Fact]
    public void InterpolatedStringSplitsTextAndHoles()
    {
        var interpolated = Assert.IsType<InterpolatedStringExpression>(Parse("$\"a{b}c\""));
        Assert.Equal(3, interpolated.Parts.Count);
        Assert.Equal("a", Assert.IsType<LiteralExpression>(interpolated.Parts[0]).Value);
        Assert.Equal("b", Assert.IsType<NameExpression>(Assert.IsType<InterpolationHole>(interpolated.Parts[1]).Value).Name);
        Assert.Equal("c", Assert.IsType<LiteralExpression>(interpolated.Parts[2]).Value);
    }

    [Fact]
    public void InterpolationHoleKeepsFormatAndAlignment()
    {
        var interpolated = Assert.IsType<InterpolatedStringExpression>(Parse("$\"{x,-5:N2}|{y:X}\""));
        var first = Assert.IsType<InterpolationHole>(interpolated.Parts[0]);
        Assert.Equal(-5, first.Alignment);
        Assert.Equal("N2", first.Format);
        var second = Assert.IsType<InterpolationHole>(interpolated.Parts[2]);
        Assert.Null(second.Alignment);
        Assert.Equal("X", second.Format);
    }

    [Fact]
    public void DoubledBracesAreTextAndNestedQuotesStayInsideHoles()
    {
        var interpolated = Assert.IsType<InterpolatedStringExpression>(Parse("$\"{{x}} {(a ? \"p\" : \"}\")}\""));
        Assert.Equal("{x} ", Assert.IsType<LiteralExpression>(interpolated.Parts[0]).Value);
        Assert.IsType<ConditionalExpression>(Assert.IsType<ParenthesizedExpression>(Assert.IsType<InterpolationHole>(interpolated.Parts[1]).Value).Inner);
    }

    [Fact]
    public void VerbatimInterpolatedStringDoublesQuotesAndKeepsBackslashes()
    {
        var interpolated = Assert.IsType<InterpolatedStringExpression>(Parse("$@\"C:\\dir \"\"{n}\"\"\""));
        Assert.Equal("C:\\dir \"", Assert.IsType<LiteralExpression>(interpolated.Parts[0]).Value);
        Assert.Equal("\"", Assert.IsType<LiteralExpression>(interpolated.Parts[2]).Value);
    }

    [Fact]
    public void EscapesInsideInterpolatedTextAreDecoded()
    {
        var interpolated = Assert.IsType<InterpolatedStringExpression>(Parse("$\"\\t{x}\""));
        Assert.Equal("\t", Assert.IsType<LiteralExpression>(interpolated.Parts[0]).Value);
    }

    [Fact]
    public void NameofIsAnOrdinaryCall()
    {
        var call = Assert.IsType<InvocationExpression>(Parse("nameof(value)"));
        Assert.Equal("nameof", Assert.IsType<NameExpression>(call.Callee).Name);
    }

    [Fact]
    public void NullForgivingOperatorIsDroppedAfterAnOperand()
    {
        var access = Assert.IsType<MemberAccessExpression>(Parse("a!.b"));
        Assert.Equal("a", Assert.IsType<NameExpression>(access.Target).Name);
    }

    [Fact]
    public void ExpressionSpansCoverTheirSource()
    {
        const string source = "class C { void M() { var r = a + b; } }";
        SyntaxTree tree = SyntaxTree.Parse(source);
        var binary = Assert.IsType<BinaryExpression>(((LocalDeclaration)((MethodDeclaration)((ClassDeclaration)tree.Root.Types[0]).Members[0]).Body!.Statements[0]).Variables[0].Initializer!);
        Assert.Equal("a + b", source.Substring(binary.Span.Start, binary.Span.Length));
    }
}
