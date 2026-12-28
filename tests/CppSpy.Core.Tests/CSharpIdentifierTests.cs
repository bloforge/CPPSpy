using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CSharpIdentifierTests
{
    private static readonly string[] Keywords =
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal",
        "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float",
        "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new",
        "null", "object", "operator", "out", "override", "params", "private", "protected", "public", "readonly", "ref", "return",
        "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try",
        "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    public static IEnumerable<object[]> ReservedKeywords() => Keywords.Select(keyword => new object[] { keyword });

    [Theory]
    [MemberData(nameof(ReservedKeywords))]
    public void ReservedKeywordGetsAtPrefix(string keyword)
    {
        Assert.Equal("@" + keyword, CSharpIdentifier.Escape(keyword));
    }

    [Theory]
    [InlineData("var")]
    [InlineData("value")]
    [InlineData("get")]
    [InlineData("set")]
    [InlineData("async")]
    [InlineData("await")]
    [InlineData("nameof")]
    [InlineData("when")]
    [InlineData("yield")]
    [InlineData("Default")]
    [InlineData("Event")]
    [InlineData("events")]
    [InlineData("default1")]
    [InlineData("_default")]
    [InlineData("event_")]
    [InlineData("Item")]
    public void NameThatIsNotReservedIsUnchanged(string name)
    {
        Assert.Equal(name, CSharpIdentifier.Escape(name));
    }

    [Theory]
    [MemberData(nameof(ReservedKeywords))]
    public void EscapedKeywordParsesAsFieldNameAndRawKeywordDoesNot(string keyword)
    {
        Assert.NotEmpty(CSharpSourceValidator.Validate($"class C {{ public int {keyword}; }}"));
        Assert.Empty(CSharpSourceValidator.Validate($"class C {{ public int {CSharpIdentifier.Escape(keyword)}; }}"));
    }

    [Theory]
    [InlineData("<Health>k__BackingField", "_Health_k__BackingField")]
    [InlineData("<>c", "__c")]
    [InlineData("<Module>", "_Module_")]
    [InlineData("<Start>d__3", "_Start_d__3")]
    [InlineData("System.Collections", "System_Collections")]
    [InlineData("Item-2", "Item_2")]
    [InlineData("1abc", "_1abc")]
    [InlineData("event", "@event")]
    [InlineData("class", "@class")]
    [InlineData("ok_name", "ok_name")]
    [InlineData("", "_")]
    public void LegalMapsInvalidNamesToIdentifiers(string name, string expected)
    {
        Assert.Equal(expected, CSharpIdentifier.Legal(name));
    }

    [Theory]
    [InlineData("<Health>k__BackingField")]
    [InlineData("<>c")]
    [InlineData("<Module>")]
    [InlineData("<Start>d__3")]
    [InlineData("1abc")]
    [InlineData("Item-2")]
    [InlineData("event")]
    public void LegalNameParsesAsDeclaration(string name)
    {
        Assert.Empty(CSharpSourceValidator.Validate($"class C {{ public int {CSharpIdentifier.Legal(name)}; public void M() {{ _ = {CSharpIdentifier.Legal(name)}; }} }}"));
    }

    [Fact]
    public void RawCompilerGeneratedNameDoesNotParse()
    {
        Assert.NotEmpty(CSharpSourceValidator.Validate("class C { public int <Health>k__BackingField; }"));
    }

    [Theory]
    [InlineData("<Health>k__BackingField", false, "<Health>k__BackingField")]
    [InlineData("<Health>k__BackingField", true, "_Health_k__BackingField")]
    [InlineData("System.IDisposable.Dispose", true, "System.IDisposable.Dispose")]
    [InlineData("System.Collections.Generic.IEnumerable<T>.GetEnumerator", true, "System.Collections.Generic.IEnumerable<T>.GetEnumerator")]
    [InlineData("event", false, "@event")]
    public void KeepsRealNamesUnlessTheOutputMustParse(string name, bool mustParse, string expected) => Assert.Equal(expected, CSharpIdentifier.Written(name, mustParse));

    [Theory]
    [InlineData("Game.class.Inner", false, "Game.@class.Inner")]
    [InlineData("Game.int", true, "Game.@int")]
    [InlineData("A-B.class", true, "A_B.@class")]
    [InlineData("System.Collections.Generic", true, "System.Collections.Generic")]
    [InlineData("Game.Ui", false, "Game.Ui")]
    public void EscapesEachNamespaceSegment(string name, bool mustParse, string expected) => Assert.Equal(expected, CSharpIdentifier.Qualified(name, mustParse));

    [Fact]
    public void EscapedNamespaceParsesInUsingAndPrefix()
    {
        string name = CSharpIdentifier.Qualified("Game.class", true);
        Assert.Empty(CSharpSourceValidator.Validate($"using {name}; namespace N {{ class C {{ public {name}.Item Field; }} }}"));
    }

    [Theory]
    [InlineData("<CurrentVersion>j__TPar", "_CurrentVersion_j__TPar")]
    [InlineData("<Start>d__2", "_Start_d__2")]
    public void GeneratedTypeAndParameterNamesParseInTypeof(string name, string expected)
    {
        string written = CSharpIdentifier.Written(name, mustParse: true);
        Assert.Equal(expected, written);
        Assert.Empty(CSharpSourceValidator.Validate($"class C<{written}> {{ [A(typeof({written}))] {written} M() => default; }}"));
    }
}
