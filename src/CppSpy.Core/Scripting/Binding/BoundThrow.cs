namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundThrow(BoundExpression? Exception) : BoundStatement;
