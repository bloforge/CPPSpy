namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundThis(CsType Type) : BoundExpression(Type);
