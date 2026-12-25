using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Completion;

public static class BracketPair
{
    private const string Opens = "([{", Closes = ")]}";

    public static (int Open, int Close)? At(string text, int caret)
    {
        var brackets = Brackets(text);
        int index = brackets.FindIndex(token => token.End == caret && Closes.Contains(token.Text[0]));
        if (index < 0) index = brackets.FindIndex(token => token.Start == caret);
        if (index < 0) index = brackets.FindIndex(token => token.End == caret);
        if (index < 0) return null;
        int match = Match(brackets, index);
        if (match < 0) return null;
        return index < match ? (brackets[index].Start, brackets[match].Start) : (brackets[match].Start, brackets[index].Start);
    }

    private static List<Token> Brackets(string text)
    {
        var brackets = new List<Token>();
        var lexer = new Lexer(text, 0, text.Length, new List<Diagnostic>());
        for (var token = lexer.Next(); token.Kind != TokenKind.EndOfFile; token = lexer.Next())
        {
            if (token.Kind == TokenKind.Punctuator && token.Text.Length == 1 && (Opens + Closes).Contains(token.Text[0])) brackets.Add(token);
        }
        return brackets;
    }

    private static int Match(List<Token> brackets, int index)
    {
        char bracket = brackets[index].Text[0];
        bool forward = Opens.Contains(bracket);
        char other = forward ? Closes[Opens.IndexOf(bracket)] : Opens[Closes.IndexOf(bracket)];
        int depth = 0;
        for (int i = index; i >= 0 && i < brackets.Count; i += forward ? 1 : -1)
        {
            char current = brackets[i].Text[0];
            if (current == bracket) depth++;
            else if (current == other && --depth == 0) return i;
        }
        return -1;
    }
}
