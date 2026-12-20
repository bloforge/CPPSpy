namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundLocalDeclaration(BoundVariable Variable, BoundExpression? Initializer) : BoundStatement;
