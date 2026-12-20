namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundWhile(int Id, BoundExpression Condition, BoundStatement Body) : BoundStatement;
