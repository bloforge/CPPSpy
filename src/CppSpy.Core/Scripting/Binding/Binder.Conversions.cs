using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private int? ImplicitRank(BoundExpression expression, CsType to)
    {
        if (expression is BoundLiteral { Value: int value } && expression.Type.Kind == CsTypeKind.Int && value >= 0 && Numeric(to) is { } target && IsIntegralKind(target.Kind) && IsConstantFits(value, target.Kind))
            return 1;
        return ImplicitRank(expression.Type, to);
    }

    private int? ImplicitRank(CsType from, CsType to)
    {
        if (SameType(from, to)) return 0;
        if (from.Kind == CsTypeKind.Void || to.Kind == CsTypeKind.Void) return null;
        if (from.Kind == CsTypeKind.Null) return to.IsReference ? 1 : null;
        if (NumericWidens(from, to)) return 1;
        if (from.IsReference && to.IsReference) return ReferenceAssignable(from, to) ? 1 : null;
        if (!from.IsReference && to.IsReference && (to.Kind == CsTypeKind.Object || (to.Kind == CsTypeKind.Interface && Implements(from, to)))) return 2;
        return null;
    }

    private bool ReferenceAssignable(CsType from, CsType to)
    {
        if (to.Kind == CsTypeKind.Object) return true;
        if (from.Kind == CsTypeKind.Array && to.Kind == CsTypeKind.Array)
            return from.Element is { } fromElement && to.Element is { } toElement && fromElement.IsReference && toElement.IsReference && ReferenceAssignable(fromElement, toElement);
        return IsDerived(from, to);
    }

    private bool IsDerived(CsType from, CsType to)
    {
        if (from.TypeDef < 0 && ScriptClassOf(from) is { } scope)
        {
            if (scope.BaseType is not { } baseType) return false;
            return SameType(baseType, to) || IsDerived(baseType, to);
        }
        string target = ScriptSymbols.KeyOf(_symbols.RefOf(to));
        return _symbols.Hierarchy(_symbols.RefOf(from)).Any(owner => ScriptSymbols.KeyOf(owner) == target);
    }

    private bool Implements(CsType from, CsType to)
    {
        string target = ScriptSymbols.KeyOf(_symbols.RefOf(to));
        return _symbols.Hierarchy(_symbols.RefOf(from)).Any(owner => ScriptSymbols.KeyOf(owner) == target);
    }

    private static bool NumericWidens(CsType from, CsType to)
    {
        if (from.Kind == CsTypeKind.Enum || to.Kind == CsTypeKind.Enum) return false;
        return (from.Kind, to.Kind) switch
        {
            (CsTypeKind.SByte, CsTypeKind.Short or CsTypeKind.Int or CsTypeKind.Long or CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.Byte, CsTypeKind.Short or CsTypeKind.UShort or CsTypeKind.Int or CsTypeKind.UInt or CsTypeKind.Long or CsTypeKind.ULong or CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.Short, CsTypeKind.Int or CsTypeKind.Long or CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.UShort, CsTypeKind.Int or CsTypeKind.UInt or CsTypeKind.Long or CsTypeKind.ULong or CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.Int, CsTypeKind.Long or CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.UInt, CsTypeKind.Long or CsTypeKind.ULong or CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.Long or CsTypeKind.ULong, CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.Char, CsTypeKind.UShort or CsTypeKind.Int or CsTypeKind.UInt or CsTypeKind.Long or CsTypeKind.ULong or CsTypeKind.Float or CsTypeKind.Double) => true,
            (CsTypeKind.Float, CsTypeKind.Double) => true,
            _ => false,
        };
    }

    private static bool IsConstantFits(int value, CsTypeKind kind) => kind switch
    {
        CsTypeKind.SByte => value is >= sbyte.MinValue and <= sbyte.MaxValue,
        CsTypeKind.Byte => value is >= byte.MinValue and <= byte.MaxValue,
        CsTypeKind.Short => value is >= short.MinValue and <= short.MaxValue,
        CsTypeKind.UShort => value is >= ushort.MinValue and <= ushort.MaxValue,
        CsTypeKind.UInt or CsTypeKind.ULong => value >= 0,
        CsTypeKind.Int or CsTypeKind.Long => true,
        _ => false,
    };

    private BoundExpression? ConvertTo(BoundExpression expression, CsType to, TextSpan span)
    {
        if (SameType(expression.Type, to)) return expression;
        if (ImplicitRank(expression, to) is null)
        {
            var implicitOperators = UserConversionCandidates("op_Implicit", expression, to);
            if (implicitOperators.Count > 0) return UserConversionCall(implicitOperators, expression, span);
            Error("CS0029", span, $"cannot convert from {expression.Type.Name} to {to.Name}");
            return null;
        }
        return ImplicitApply(expression, to);
    }

    private List<MethodSymbol> UserConversionCandidates(string name, BoundExpression expression, CsType to)
    {
        var candidates = new List<MethodSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in new[] { expression.Type, to })
        {
            if (type.Kind is not (CsTypeKind.Class or CsTypeKind.Struct) || type.TypeDef < 0 || _symbols.ClassRefOf(type) is not { } reference) continue;
            foreach (var method in _symbols.MethodsNamed(reference, name))
            {
                if (!method.IsStatic || method.ParameterTypes.Count != 1 || !SameType(method.ReturnType, to)) continue;
                if (ImplicitRank(expression, method.ParameterTypes[0]) is null || !seen.Add(_symbols.SignatureKey(method))) continue;
                candidates.Add(method);
            }
        }
        return candidates;
    }

    private BoundExpression? UserConversionCall(IReadOnlyList<MethodSymbol> candidates, BoundExpression expression, TextSpan span)
    {
        var chosen = Resolve(candidates, new[] { expression }, span, candidates[0].Name, out var converted);
        return chosen is null ? null : new BoundCall(null, chosen, converted, CallKind.Static);
    }

    private static BoundExpression ImplicitApply(BoundExpression expression, CsType to)
    {
        if (expression.Type.Kind == CsTypeKind.Null) return new BoundLiteral(to, null);
        if (expression is BoundLiteral literal && literal.Value is not null && Numeric(literal.Type) is not null && Numeric(to) is { } numeric && numeric.Kind != CsTypeKind.Enum && to.Kind != CsTypeKind.Enum)
            return new BoundLiteral(to, ConvertValue(literal.Value, numeric.Kind));
        if (NumericWidens(expression.Type, to)) return new BoundConversion(expression, ConversionKind.Numeric, to);
        if (!expression.Type.IsReference && to.IsReference) return new BoundConversion(expression, ConversionKind.Box, to);
        return new BoundConversion(expression, ConversionKind.Upcast, to);
    }

    private BoundExpression? ExplicitConversion(BoundExpression operand, CsType to, TextSpan span)
    {
        if (ImplicitRank(operand, to) is not null) return ConvertTo(operand, to, span);
        if (Numeric(operand.Type) is not null && Numeric(to) is not null && !to.IsReference)
            return NumericConvert(operand, Numeric(to)!, span) is { } numeric && !SameType(numeric.Type, to) ? new BoundConversion(numeric, ConversionKind.Numeric, to) : NumericConvert(operand, Numeric(to)!, span);
        if (operand.Type.IsReference && to.IsReference)
        {
            if (IsDerived(to, operand.Type) || to.Kind == CsTypeKind.Interface) return new BoundConversion(operand, ConversionKind.Cast, to);
        }
        if (operand.Type.IsReference && !to.IsReference && IsValueTypeTarget(to))
            return new BoundConversion(operand, ConversionKind.Unbox, to);
        foreach (string name in new[] { "op_Explicit", "op_Implicit" })
            if (UserConversionCandidates(name, operand, to) is { Count: > 0 } operators) return UserConversionCall(operators, operand, span);
        Error("CS0030", span, $"cannot convert from {operand.Type.Name} to {to.Name}");
        return null;
    }

    private BoundExpression? ExplicitOrImplicit(BoundExpression operand, CsType to, TextSpan span) =>
        ImplicitRank(operand, to) is not null ? ConvertTo(operand, to, span) : ExplicitConversion(operand, to, span);

    private static bool IsValueTypeTarget(CsType type) => type.Kind is CsTypeKind.Struct or CsTypeKind.Enum || Numeric(type) is not null;

    private static CsType? Numeric(CsType type)
    {
        if (type.Kind == CsTypeKind.Enum) return type.Element;
        return type.Kind is >= CsTypeKind.Bool and <= CsTypeKind.UIntPtr and not (CsTypeKind.Bool or CsTypeKind.Object)
            ? type
            : null;
    }

    private static CsType? Promote(CsType a, CsType b)
    {
        if (Numeric(a) is not { } left || Numeric(b) is not { } right) return null;
        if (left.Kind is CsTypeKind.IntPtr or CsTypeKind.UIntPtr || right.Kind is CsTypeKind.IntPtr or CsTypeKind.UIntPtr) return null;
        if (left.Kind == CsTypeKind.Double || right.Kind == CsTypeKind.Double) return CsTypes.Double;
        if (left.Kind == CsTypeKind.Float || right.Kind == CsTypeKind.Float) return CsTypes.Float;
        if (!IsIntegralKind(left.Kind) || !IsIntegralKind(right.Kind)) return null;
        if (left.Kind == CsTypeKind.ULong || right.Kind == CsTypeKind.ULong) return CsTypes.ULong;
        if (left.Kind == CsTypeKind.Long || right.Kind == CsTypeKind.Long) return CsTypes.Long;
        if (left.Kind == CsTypeKind.UInt || right.Kind == CsTypeKind.UInt)
        {
            var other = left.Kind == CsTypeKind.UInt ? right : left;
            return other.Kind is CsTypeKind.SByte or CsTypeKind.Short or CsTypeKind.Int ? CsTypes.Long : CsTypes.UInt;
        }
        return CsTypes.Int;
    }

    private static bool IsIntegralKind(CsTypeKind kind) => kind is CsTypeKind.SByte or CsTypeKind.Byte or CsTypeKind.Short or CsTypeKind.UShort or CsTypeKind.Int or CsTypeKind.UInt or CsTypeKind.Long or CsTypeKind.ULong or CsTypeKind.Char;

    private CsType? CommonType(CsType a, CsType b)
    {
        if (SameType(a, b)) return a;
        if (a.Kind == CsTypeKind.Null && b.IsReference) return b;
        if (b.Kind == CsTypeKind.Null && a.IsReference) return a;
        if (ImplicitRank(a, b) is not null) return b;
        if (ImplicitRank(b, a) is not null) return a;
        return null;
    }

    private bool SameType(CsType a, CsType b)
    {
        if (a.Kind != b.Kind) return false;
        if (a.Kind == CsTypeKind.Array) return a.Element is not null && b.Element is not null && SameType(a.Element, b.Element);
        if (a.Kind is CsTypeKind.Class or CsTypeKind.Struct && a.TypeDef < 0) return a.Name == b.Name && b.TypeDef < 0;
        if (a.TypeDef < 0 && b.TypeDef < 0) return true;
        if (a.TypeDef < 0 || b.TypeDef < 0) return false;
        return ScriptSymbols.KeyOf(_symbols.RefOf(a)) == ScriptSymbols.KeyOf(_symbols.RefOf(b));
    }

    private static object ConvertValue(object value, CsTypeKind kind) => kind switch
    {
        CsTypeKind.Bool => Convert.ToBoolean(value),
        CsTypeKind.Char => Convert.ToChar(value),
        CsTypeKind.SByte => Convert.ToSByte(value),
        CsTypeKind.Byte => Convert.ToByte(value),
        CsTypeKind.Short => Convert.ToInt16(value),
        CsTypeKind.UShort => Convert.ToUInt16(value),
        CsTypeKind.Int => Convert.ToInt32(value),
        CsTypeKind.UInt => Convert.ToUInt32(value),
        CsTypeKind.Long => Convert.ToInt64(value),
        CsTypeKind.ULong => Convert.ToUInt64(value),
        CsTypeKind.Float => Convert.ToSingle(value),
        CsTypeKind.Double => Convert.ToDouble(value),
        _ => value,
    };
}
