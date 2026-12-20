namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundSwitch(int Id, BoundExpression Value, IReadOnlyList<BoundSwitchSection> Sections) : BoundStatement;
