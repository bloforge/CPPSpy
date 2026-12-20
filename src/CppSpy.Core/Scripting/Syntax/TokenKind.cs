namespace CppSpy.Core.Scripting.Syntax;

internal enum TokenKind
{
    EndOfFile,
    Identifier,
    Keyword,
    Punctuator,
    Integer,
    Real,
    Character,
    String,
    InterpolatedString,
    Unknown,
}
