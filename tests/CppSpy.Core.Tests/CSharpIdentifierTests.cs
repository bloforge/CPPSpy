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
}
