using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CppSpy.Core.Il2Cpp;

public sealed record CSharpSyntaxIssue(string FilePath, string Id, string Message, int Line, int Column);

public static class CSharpSourceValidator
{
    public static IReadOnlyList<CSharpSyntaxIssue> Validate(string source, string filePath = "")
    {
        var tree = CSharpSyntaxTree.ParseText(
            source,
            new CSharpParseOptions(LanguageVersion.Latest),
            filePath);

        return tree.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic =>
            {
                var position = diagnostic.Location.GetLineSpan().StartLinePosition;
                return new CSharpSyntaxIssue(
                    filePath,
                    diagnostic.Id,
                    diagnostic.GetMessage(),
                    position.Line + 1,
                    position.Character + 1);
            })
            .ToArray();
    }
}
