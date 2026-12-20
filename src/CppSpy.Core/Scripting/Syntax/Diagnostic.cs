namespace CppSpy.Core.Scripting.Syntax;

public sealed record Diagnostic(DiagnosticSeverity Severity, string Code, string Message, TextSpan Span);
