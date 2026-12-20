namespace CppSpy.Core.Scripting.Syntax;

public sealed record InterpolationHole(TextSpan Span, Expression Value, int? Alignment, string? Format) : Expression(Span);
