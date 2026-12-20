namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundDoWhile(int Id, BoundStatement Body, BoundExpression Condition) : BoundStatement;
