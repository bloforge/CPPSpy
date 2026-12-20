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
        var diagnostics = new List<Diagnostic>();
        CompilationUnit root = Parser.ParseUnit(text, diagnostics);
        return new SyntaxTree(new SourceText(text), root, diagnostics.OrderBy(d => d.Span.Start).ToArray());
    }
}
