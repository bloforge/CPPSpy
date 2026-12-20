namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundNullCoalesce(BoundExpression Left, BoundExpression Right, CsType Type) : BoundExpression(Type);
