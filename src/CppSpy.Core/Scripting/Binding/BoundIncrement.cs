namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundIncrement(BoundExpression Target, bool IsIncrement, bool IsPrefix) : BoundExpression(Target.Type);
