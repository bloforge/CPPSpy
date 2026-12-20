namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundCatch(CsType? ExceptionType, BoundVariable? Variable, BoundBlock Body) : BoundNode;
