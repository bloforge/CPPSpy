using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Completion;

public static class NameUses
{
    private const int MaxUses = 1000;

    public static IReadOnlyList<(int Start, int Length)> At(string text, int caret)
    {
        var names = new List<Token>();
        var lexer = new Lexer(text, 0, text.Length, new List<Diagnostic>());
        for (var token = lexer.Next(); token.Kind != TokenKind.EndOfFile; token = lexer.Next())
        {
            if (token.Kind == TokenKind.Identifier) names.Add(token);
        }
        if (names.FirstOrDefault(token => token.Start <= caret && caret <= token.End) is not { Text: not null } current) return Array.Empty<(int, int)>();
        var uses = names.Where(token => token.Text == current.Text).Take(MaxUses).Select(token => (token.Start, token.End - token.Start)).ToList();
        return uses.Count > 1 ? uses : Array.Empty<(int, int)>();
    }
}
