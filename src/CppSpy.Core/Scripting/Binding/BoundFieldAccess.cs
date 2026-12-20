namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundFieldAccess(BoundExpression? Receiver, FieldSymbol Field) : BoundExpression(Field.Type);
