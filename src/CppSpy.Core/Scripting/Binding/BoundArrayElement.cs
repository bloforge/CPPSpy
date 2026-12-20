namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundArrayElement(BoundExpression Array, BoundExpression Index) : BoundExpression(Array.Type.Element!);
