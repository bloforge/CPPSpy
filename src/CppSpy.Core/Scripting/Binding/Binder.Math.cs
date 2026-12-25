using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundExpression? BindMath(MemberAccessExpression member, InvocationExpression invocation, out bool handled)
    {
        handled = false;
        if (member.TypeArguments.Count > 0 || MathClass(member.Target) is not { } owner || MathOpFor(owner, member.Name) is not { } op) return null;
        bool unit = member.Name == "Clamp01";
        int count = op switch { MathOp.Min or MathOp.Max => 2, MathOp.Clamp when !unit => 3, MathOp.Lerp => 3, _ => 1 };
        if (invocation.Arguments.Count != count || invocation.Arguments.Any(argument => argument.Name is not null || argument.RefKind != RefKind.None)) return null;
        if (BindArguments(invocation.Arguments) is not { } args)
        {
            handled = true;
            return null;
        }
        if (unit) args.AddRange([new BoundLiteral(CsTypes.Float, 0f), new BoundLiteral(CsTypes.Float, 1f)]);
        if ((unit ? CsTypes.Float : MathOperandType(owner, op, args)) is not { } type || !args.All(arg => FitsMathOperand(arg.Type, type))) return null;
        var converted = new List<BoundExpression>();
        foreach (var arg in args)
        {
            if (NumericConvert(arg, type, invocation.Span) is not { } value) return null;
            converted.Add(value);
        }
        handled = true;
        if (member.Name == "Lerp") converted[2] = new BoundMath(MathOp.Clamp, [converted[2], new BoundLiteral(type, 0f), new BoundLiteral(type, 1f)], type);
        if (owner == "Mathf") op = op switch { MathOp.Min => MathOp.SelectMin, MathOp.Max => MathOp.SelectMax, _ => op };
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
        ("Mathf", "Clamp" or "Clamp01") => MathOp.Clamp,
        ("Mathf", "Lerp" or "LerpUnclamped") => MathOp.Lerp,
        _ => null,
    };

    private static CsType? MathOperandType(string owner, MathOp op, IReadOnlyList<BoundExpression> args)
    {
        if (op is not (MathOp.Abs or MathOp.Min or MathOp.Max or MathOp.Clamp)) return owner == "Math" ? CsTypes.Double : CsTypes.Float;
        var promoted = args.Aggregate((CsType?)args[0].Type, (sum, arg) => sum is null ? null : Promote(sum, arg.Type));
        return (owner, promoted?.Kind) switch
        {
            ("Math", CsTypeKind.Int or CsTypeKind.Long or CsTypeKind.Float or CsTypeKind.Double) => promoted,
            ("Mathf", CsTypeKind.Int or CsTypeKind.Float) => promoted,
            ("Mathf", CsTypeKind.UInt or CsTypeKind.Long or CsTypeKind.ULong) => CsTypes.Float,
            ("MathF", not CsTypeKind.Double) when promoted is not null => CsTypes.Float,
            _ => null,
        };
    }

    private static bool FitsMathOperand(CsType arg, CsType type) => arg.Kind != CsTypeKind.Enum && Promote(arg, type)?.Kind == type.Kind;
}
