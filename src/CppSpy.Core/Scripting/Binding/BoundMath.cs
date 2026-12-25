namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundMath(MathOp Op, IReadOnlyList<BoundExpression> Arguments, CsType Type, bool Checked = false) : BoundExpression(Type);
