namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundVariableAccess(BoundVariable Variable) : BoundExpression(Variable.Type);
