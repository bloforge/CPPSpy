using System.ComponentModel;
using CppSpy.Core.Scripting.Fixes;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.App.Documents;

public sealed class ScriptProblem : INotifyPropertyChanged
{
    private IReadOnlyList<ScriptFix>? _fixes;

    public ScriptProblem(Diagnostic diagnostic, TextSpan? span, int line)
    {
        Diagnostic = diagnostic;
        Span = span;
        Place = span is null ? "" : $"line {line}";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Diagnostic Diagnostic { get; }

    public TextSpan? Span { get; }

    public string Place { get; }

    public string Message => Diagnostic.Message;

    public bool IsError => Diagnostic.Severity == DiagnosticSeverity.Error;

    public IReadOnlyList<ScriptFix> Fixes => _fixes ?? Array.Empty<ScriptFix>();

    public string FirstFix => Fixes.Count > 0 ? Fixes[0].Title : "";

    public bool HasFix => Fixes.Count > 0;

    public bool HasMore => Fixes.Count > 1;

    public string Hint => _fixes is null ? "looking for fixes..." : HasFix ? "" : "no quick fix for this one";

    public void SetFixes(IReadOnlyList<ScriptFix> fixes)
    {
        _fixes = fixes;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
