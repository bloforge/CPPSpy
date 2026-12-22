using System.Diagnostics;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Patching;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Fixes;

public sealed class ScriptFixes
{
    private const int MaxFixes = 4, MaxRounds = 25;
    private const string SyntaxPrefix = "SYN";
    private static readonly TimeSpan AllBudget = TimeSpan.FromSeconds(10);

    private readonly ScriptSymbols _symbols;
    private readonly Func<string, IReadOnlyList<Diagnostic>> _check;

    public ScriptFixes(Il2CppProgram program, BinaryImage image)
        : this(new ScriptSymbols(program), text => ScriptCompiler.Compile(program, image, text) is { IsOk: true, Value: { } script } ? script.Diagnostics : Array.Empty<Diagnostic>())
    {
    }

    internal ScriptFixes(ScriptSymbols symbols, Func<string, IReadOnlyList<Diagnostic>> check)
    {
        _symbols = symbols;
        _check = check;
    }

    public static string Prepare(string text, string? recovered) => recovered is null ? text : ScriptChanges.Reduce(text, recovered);

    public IReadOnlyList<ScriptFix> Find(string text, Diagnostic error, CancellationToken cancel = default) => Find(text, error, Errors(text), cancel);

    public (string Text, int Fixed) FixAll(string text, string? recovered, CancellationToken cancel = default)
    {
        var watch = Stopwatch.StartNew();
        int done = 0;
        for (; done < MaxRounds && watch.Elapsed < AllBudget; done++)
        {
            string prepared = Prepare(text, recovered);
            var errors = Errors(prepared);
            if (errors.Select(error => Find(prepared, error, errors, cancel).FirstOrDefault()).FirstOrDefault(fix => fix is { IsSure: true }) is not { } next) break;
            text = next.ApplyTo(text);
        }
        return (text, done);
    }

    private List<Diagnostic> Errors(string text) => _check(text).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();

    private List<ScriptFix> Find(string text, Diagnostic error, IReadOnlyList<Diagnostic> before, CancellationToken cancel)
    {
        var found = new List<ScriptFix>();
        var revealing = new List<ScriptFix>();
        if (error.Span.End > text.Length || error.Span is { Start: 0, Length: 0 }) return found;
        foreach (var fix in Candidates(new FixContext(_symbols, text, error)))
        {
            cancel.ThrowIfCancellationRequested();
            if (found.Count == MaxFixes) break;
            if (found.Any(known => known.Title == fix.Title) || Left(text, error, before, fix) is not { } left) continue;
            if (left < before.Count || IsSyntax(error)) found.Add(fix);
            else if (fix.CanReveal) revealing.Add(fix);
        }
        if (found.Count == 0) found = revealing;
        if (found.Count(fix => fix.IsClose) == 1 && found[0].IsClose) found[0] = found[0] with { IsSure = true };
        return found;
    }

    private static IEnumerable<ScriptFix> Candidates(FixContext context)
    {
        if (context.Error.Code.StartsWith(SyntaxPrefix, StringComparison.Ordinal)) return SyntaxFixes.For(context);
        return context.Error.Code switch
        {
            "CS0103" or "CS0246" or "CS1061" or "CS0117" => NameFixes.For(context),
            "CS0029" or "CS0030" or "CS1503" or "CS0019" or "CS0173" => TypeFixes.For(context),
            _ => CodeFixes.For(context),
        };
    }

    private int? Left(string text, Diagnostic error, IReadOnlyList<Diagnostic> before, ScriptFix fix)
    {
        var after = Errors(fix.ApplyTo(text));
        int moved = fix.Text.Length - fix.Span.Length;
        if (after.Any(left => left.Code == error.Code && left.Message == error.Message && (left.Span.Start == error.Span.Start || left.Span.Start == error.Span.Start + moved))) return null;
        int syntax = after.Count(IsSyntax);
        if (!IsSyntax(error)) return syntax == 0 && after.Count <= before.Count ? after.Count : null;
        if (syntax >= before.Count(IsSyntax)) return null;
        if (error.Code == DiagnosticCodes.InvalidStatement && after.Any(left => left.Span.Start == error.Span.Start)) return null;
        return after.Any(left => left.Code == DiagnosticCodes.InvalidStatement && left.Span.End == fix.Span.Start) ? null : after.Count;
    }

    private static bool IsSyntax(Diagnostic diagnostic) => diagnostic.Code.StartsWith(SyntaxPrefix, StringComparison.Ordinal);
}
