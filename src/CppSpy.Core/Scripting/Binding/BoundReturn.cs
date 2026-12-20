namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundReturn(BoundExpression? Value) : BoundStatement;
