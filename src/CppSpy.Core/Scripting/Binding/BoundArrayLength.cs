namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundArrayLength(BoundExpression Array) : BoundExpression(CsTypes.Int);
