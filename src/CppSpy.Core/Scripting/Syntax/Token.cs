namespace CppSpy.Core.Scripting.Syntax;

internal readonly record struct Token(TokenKind Kind, string Text, int Start, int End, object? Value = null, string Suffix = "");
