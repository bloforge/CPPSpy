using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundExpression? BindMath(MemberAccessExpression member, InvocationExpression invocation, out bool handled)
    {
        handled = false;
        if (member.TypeArguments.Count > 0 || MathClass(member.Target) is not { } owner || MathOpFor(owner, member.Name) is not { } op) return null;
        bool pair = op is MathOp.Min or MathOp.Max;
        if (invocation.Arguments.Count != (pair ? 2 : 1) || invocation.Arguments.Any(argument => argument.Name is not null || argument.RefKind != RefKind.None)) return null;
        if (BindArguments(invocation.Arguments) is not { } args)
        {
            handled = true;
            return null;
        }
        if (MathOperandType(owner, op, args) is not { } type) return null;
        var converted = new List<BoundExpression>();
        foreach (var arg in args)
        {
            if (NumericConvert(arg, type, invocation.Span) is not { } value) return null;
            converted.Add(value);
        }
        handled = true;
        var result = op is MathOp.RoundToInt or MathOp.FloorToInt or MathOp.CeilToInt ? CsTypes.Int : type;
        return new BoundMath(op, converted, result, owner == "Math" && op == MathOp.Abs && type.IsIntegral);
    }

    private string? MathClass(Expression target) => target switch
    {
        NameExpression { Name: "Math" or "MathF" or "Mathf", TypeArguments.Count: 0 } name when FindLocal(name.Name) is null => name.Name,
        MemberAccessExpression { Target: NameExpression { Name: "System" }, Name: "Math" or "MathF" } system => system.Name,
        MemberAccessExpression { Target: NameExpression { Name: "UnityEngine" }, Name: "Mathf" } => "Mathf",
        _ => null,
    };

    private static MathOp? MathOpFor(string owner, string name) => (owner, name) switch
    {
        (_, "Abs") => MathOp.Abs,
        (_, "Min") => MathOp.Min,
        (_, "Max") => MathOp.Max,
        (_, "Sqrt") => MathOp.Sqrt,
        (_, "Floor") => MathOp.Floor,
        (_, "Round") => MathOp.Round,
        ("Mathf", "Ceil") => MathOp.Ceiling,
        ("Math" or "MathF", "Ceiling") => MathOp.Ceiling,
        ("Math" or "MathF", "Truncate") => MathOp.Truncate,
        ("Mathf", "RoundToInt") => MathOp.RoundToInt,
        ("Mathf", "FloorToInt") => MathOp.FloorToInt,
        ("Mathf", "CeilToInt") => MathOp.CeilToInt,
        _ => null,
    };

    private static CsType? MathOperandType(string owner, MathOp op, IReadOnlyList<BoundExpression> args)
    {
        CsType? type;
        if (op is MathOp.Abs or MathOp.Min or MathOp.Max)
        {
            var promoted = Promote(args[0].Type, args[^1].Type);
            type = (owner, promoted?.Kind) switch
            {
                ("Math", CsTypeKind.Int or CsTypeKind.Long or CsTypeKind.Float or CsTypeKind.Double) => promoted,
                ("Mathf", CsTypeKind.Int or CsTypeKind.Float) => promoted,
                ("Mathf", CsTypeKind.UInt or CsTypeKind.Long or CsTypeKind.ULong) => CsTypes.Float,
                ("MathF", not CsTypeKind.Double) when promoted is not null => CsTypes.Float,
                _ => null,
            };
        }
        else type = owner == "Math" ? CsTypes.Double : CsTypes.Float;
        if (type is null) return null;
        foreach (var arg in args)
            if (arg.Type.Kind == CsTypeKind.Enum || Promote(arg.Type, type)?.Kind != type.Kind) return null;
        return type;
    }
}
