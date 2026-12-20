namespace CppSpy.Core.Scripting.Syntax;

public sealed class SyntaxTree
{
    public SyntaxTree(SourceText text, CompilationUnit root, IReadOnlyList<Diagnostic> diagnostics)
    {
        Text = text;
        Root = root;
        Diagnostics = diagnostics;
    }

    public SourceText Text { get; }

    public CompilationUnit Root { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public static SyntaxTree Parse(string text)
    {
        var source = new SourceText(text);
        var root = new CompilationUnit(new TextSpan(0, text.Length), [], [], []);
        return new SyntaxTree(source, root, []);
    }
}
