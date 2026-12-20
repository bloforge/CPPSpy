namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundTry(BoundBlock Body, IReadOnlyList<BoundCatch> Catches, BoundBlock? Finally) : BoundStatement;
