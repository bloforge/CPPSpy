namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundObjectCreation(CsType Type, MethodSymbol? Constructor, IReadOnlyList<BoundExpression> Arguments) : BoundExpression(Type);
