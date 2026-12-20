namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundIf(BoundExpression Condition, BoundStatement Then, BoundStatement? Else) : BoundStatement;
