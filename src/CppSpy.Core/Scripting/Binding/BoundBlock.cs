namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundBlock(IReadOnlyList<BoundStatement> Statements) : BoundStatement;
