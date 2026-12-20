namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundSwitchSection(IReadOnlyList<BoundLiteral> Labels, bool IsDefault, IReadOnlyList<BoundStatement> Statements) : BoundNode;
