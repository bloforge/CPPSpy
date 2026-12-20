namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundExpressionStatement(BoundExpression Expression) : BoundStatement;
