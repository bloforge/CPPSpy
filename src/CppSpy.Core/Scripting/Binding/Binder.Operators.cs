using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundExpression? BindBinary(BinaryExpression binary)
    {
        if (binary.Operator == "??") return BindNullCoalesce(binary);
        if (BinaryOperator(binary.Operator) is not { } op)
        {
            Unsupported(binary.Span, $"the operator {binary.Operator} is not supported in scripts yet");
            return null;
        }
        if (BindValue(binary.Left) is not { } left) return null;
        if (BindValue(binary.Right) is not { } right) return null;
        return BinaryOf(op, left, right, binary.Span);
    }

    private BoundExpression? BinaryOf(BinaryOp op, BoundExpression left, BoundExpression right, TextSpan span)
    {
        if (UserOperatorName(op) is { } userName && left.Type.Kind != CsTypeKind.String && right.Type.Kind != CsTypeKind.String && UserOperatorCandidates(userName, left.Type, right.Type) is { Count: > 0 } candidates)
        {
            var user = Resolve(candidates, new[] { left, right }, span, userName, out var userArguments);
            return user is null ? null : new BoundCall(null, user, userArguments, CallKind.Static);
        }
        switch (op)
        {
            case BinaryOp.AndAlso or BinaryOp.OrElse:
                return ConvertTo(left, CsTypes.Bool, span) is { } leftBool && ConvertTo(right, CsTypes.Bool, span) is { } rightBool
                    ? new BoundBinary(op, leftBool, rightBool, CsTypes.Bool)
                    : null;
            case BinaryOp.Add when left.Type.Kind == CsTypeKind.String || right.Type.Kind == CsTypeKind.String:
                return ConcatenateParts(left, right, span);
            case BinaryOp.Equal or BinaryOp.NotEqual when left.Type.Kind == CsTypeKind.String && right.Type.Kind == CsTypeKind.String:
                return StringEquals(left, right, op == BinaryOp.NotEqual, span);
            case BinaryOp.Equal or BinaryOp.NotEqual when left.Type.IsReference && right.Type.IsReference:
                if (ImplicitRank(left, right.Type) is null && ImplicitRank(right, left.Type) is null) return Mismatch(op, left, right, span);
                return new BoundBinary(op == BinaryOp.Equal ? BinaryOp.ReferenceEqual : BinaryOp.ReferenceNotEqual, left, right, CsTypes.Bool);
            case BinaryOp.Equal or BinaryOp.NotEqual when left.Type.Kind == CsTypeKind.Bool && right.Type.Kind == CsTypeKind.Bool:
                return new BoundBinary(op, left, right, CsTypes.Bool);
            case BinaryOp.And or BinaryOp.Or or BinaryOp.Xor when left.Type.Kind == CsTypeKind.Bool && right.Type.Kind == CsTypeKind.Bool:
                return new BoundBinary(op, left, right, CsTypes.Bool);
            case BinaryOp.ShiftLeft or BinaryOp.ShiftRight:
                return ShiftOf(op, left, right, span);
        }
        var promoted = AdjustedPromotion(ref left, ref right);
        if (promoted is null) return Mismatch(op, left, right, span);
        if (!IsIntegralKind(promoted.Kind) && op is BinaryOp.And or BinaryOp.Or or BinaryOp.Xor)
            return Mismatch(op, left, right, span);
        var l = NumericConvert(left, promoted, span);
        var r = NumericConvert(right, promoted, span);
        if (l is null || r is null) return null;
        bool comparison = op is BinaryOp.Equal or BinaryOp.NotEqual or BinaryOp.Less or BinaryOp.LessOrEqual or BinaryOp.Greater or BinaryOp.GreaterOrEqual;
        return new BoundBinary(op, l, r, comparison ? CsTypes.Bool : promoted);
    }

    private BoundExpression? ShiftOf(BinaryOp op, BoundExpression left, BoundExpression right, TextSpan span)
    {
        var leftNumeric = Numeric(left.Type);
        if (leftNumeric is null || !IsIntegralKind(leftNumeric.Kind)) return Mismatch(op, left, right, span);
        var promoted = leftNumeric.Kind is CsTypeKind.Long or CsTypeKind.ULong ? leftNumeric : leftNumeric.Kind == CsTypeKind.UInt ? CsTypes.UInt : CsTypes.Int;
        var l = NumericConvert(left, promoted, span);
        if (l is null || ConvertTo(right, CsTypes.Int, span) is not { } r) return null;
        return new BoundBinary(op, l, r, promoted);
    }

    private List<MethodSymbol> UserOperatorCandidates(string name, CsType left, CsType right)
    {
        var result = new List<MethodSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in new[] { left, right })
        {
            if (type.Kind is not (CsTypeKind.Class or CsTypeKind.Struct) || type.TypeDef < 0 || _symbols.ClassRefOf(type) is not { } reference) continue;
            foreach (var method in _symbols.MethodsNamed(reference, name))
            {
                if (method.IsStatic && method.ParameterTypes.Count == 2 && seen.Add(_symbols.SignatureKey(method))) result.Add(method);
            }
        }
        return result;
    }

    private static string? UserOperatorName(BinaryOp op) => op switch
    {
        BinaryOp.Add => "op_Addition",
        BinaryOp.Subtract => "op_Subtraction",
        BinaryOp.Multiply => "op_Multiply",
        BinaryOp.Divide => "op_Division",
        BinaryOp.Remainder => "op_Modulus",
        BinaryOp.And => "op_BitwiseAnd",
        BinaryOp.Or => "op_BitwiseOr",
        BinaryOp.Xor => "op_ExclusiveOr",
        BinaryOp.ShiftLeft => "op_LeftShift",
        BinaryOp.ShiftRight => "op_RightShift",
        BinaryOp.Equal => "op_Equality",
        BinaryOp.NotEqual => "op_Inequality",
        BinaryOp.Less => "op_LessThan",
        BinaryOp.LessOrEqual => "op_LessThanOrEqual",
        BinaryOp.Greater => "op_GreaterThan",
        BinaryOp.GreaterOrEqual => "op_GreaterThanOrEqual",
        _ => null,
    };

    private CsType? AdjustedPromotion(ref BoundExpression left, ref BoundExpression right)
    {
        if (IntLiteralAs(left, right.Type) is { } narrowedLeft) left = narrowedLeft;
        else if (IntLiteralAs(right, left.Type) is { } narrowedRight) right = narrowedRight;
        return Promote(left.Type, right.Type);
    }

    private BoundLiteral? IntLiteralAs(BoundExpression expression, CsType other)
    {
        if (expression is not BoundLiteral { Value: int value } || value < 0 || expression.Type.Kind != CsTypeKind.Int) return null;
        if (Numeric(other) is not { } target || !IsIntegralKind(target.Kind) || target.Kind == CsTypeKind.Int) return null;
        return IsConstantFits(value, target.Kind) ? new BoundLiteral(target, ConvertValue(value, target.Kind)) : null;
    }

    private BoundExpression? NumericConvert(BoundExpression expression, CsType target, TextSpan span)
    {
        if (SameType(expression.Type, target)) return expression;
        if (Numeric(expression.Type) is null) return Mismatch(BinaryOp.Add, expression, expression, span);
        if (expression is BoundLiteral literal && literal.Value is not null) return new BoundLiteral(target, ConvertValue(literal.Value, target.Kind));
        return new BoundConversion(expression, ConversionKind.Numeric, target);
    }

    private BoundExpression? Mismatch(BinaryOp op, BoundExpression left, BoundExpression right, TextSpan span)
    {
        Error("CS0019", span, $"operator {OperatorText(op)} cannot be applied to operands of type {left.Type.Name} and {right.Type.Name}");
        return null;
    }

    private BoundExpression? ConcatenateParts(BoundExpression left, BoundExpression right, TextSpan span)
    {
        if (_symbols.StringType is not { } stringType) return null;
        var parts = new List<BoundExpression>();
        if (!AddStringParts(parts, left, stringType, span) || !AddStringParts(parts, right, stringType, span)) return null;
        return ConcatNode(parts, stringType, span);
    }

    private bool AddStringParts(List<BoundExpression> parts, BoundExpression value, CsType stringType, TextSpan span)
    {
        if (value is BoundStringConcat concat)
        {
            parts.AddRange(concat.Parts);
            return true;
        }
        if (ToStringPart(value, stringType, span) is not { } part) return false;
        parts.Add(part);
        return true;
    }

    private BoundExpression? StringEquals(BoundExpression left, BoundExpression right, bool negate, TextSpan span)
    {
        if (_symbols.ClassRefOf(left.Type) is not { } reference) return null;
        var candidates = _symbols.MethodsNamed(reference, "Equals").Where(m => m.IsStatic && m.ParameterTypes.Count == 2 && m.ParameterTypes.All(p => p.Kind == CsTypeKind.String)).ToList();
        var method = Resolve(candidates, new[] { left, right }, span, "Equals", out var converted);
        if (method is null) return null;
        BoundExpression call = new BoundCall(null, method, converted, CallKind.Static);
        return negate ? new BoundUnary(UnaryOp.Not, call, CsTypes.Bool) : call;
    }

    private BoundExpression? BindNullCoalesce(BinaryExpression binary)
    {
        if (BindValue(binary.Left) is not { } left) return null;
        if (!left.Type.IsReference)
        {
            Error("CS0019", binary.Span, $"operator ?? cannot be applied to a value of type {left.Type.Name}");
            return null;
        }
        if (BindValue(binary.Right, left.Type) is not { } right) return null;
        if (ConvertTo(right, left.Type, binary.Right.Span) is not { } converted) return null;
        return new BoundNullCoalesce(left, converted, left.Type);
    }

    private BoundExpression? NegateOrFold(BoundExpression operand, TextSpan span)
    {
        if (operand is BoundLiteral { Value: not null } literal && Numeric(literal.Type) is { } numeric && numeric.Kind is CsTypeKind.Int or CsTypeKind.Long or CsTypeKind.Float or CsTypeKind.Double)
        {
            return new BoundLiteral(literal.Type, Negate(literal.Value));
        }
        return UnaryNumeric(UnaryOp.Negate, operand, span);
    }

    private static object Negate(object value) => value switch
    {
        int i => -i,
        long l => -l,
        float f => -f,
        double d => -d,
        _ => value,
    };

    private BoundExpression? UnaryNumeric(UnaryOp op, BoundExpression operand, TextSpan span)
    {
        if (Numeric(operand.Type) is not { } numeric)
        {
            Error("CS0023", span, $"operator {UnaryText(op)} cannot be applied to a value of type {operand.Type.Name}");
            return null;
        }
        var promoted = numeric.Kind is CsTypeKind.SByte or CsTypeKind.Byte or CsTypeKind.Short or CsTypeKind.UShort or CsTypeKind.Char ? CsTypes.Int : numeric;
        if (op == UnaryOp.BitwiseNot && !IsIntegralKind(promoted.Kind))
        {
            Error("CS0023", span, $"operator ~ cannot be applied to a value of type {operand.Type.Name}");
            return null;
        }
        if (op == UnaryOp.Negate && promoted.Kind is CsTypeKind.UInt or CsTypeKind.ULong)
        {
            Error("CS0023", span, $"operator - cannot be applied to a value of type {operand.Type.Name}");
            return null;
        }
        var converted = NumericConvert(operand, promoted, span);
        return converted is null ? null : new BoundUnary(op, converted, promoted);
    }

    private static string OperatorText(BinaryOp op) => op switch
    {
        BinaryOp.Add => "+",
        BinaryOp.Subtract => "-",
        BinaryOp.Multiply => "*",
        BinaryOp.Divide => "/",
        BinaryOp.Remainder => "%",
        BinaryOp.And => "&",
        BinaryOp.Or => "|",
        BinaryOp.Xor => "^",
        BinaryOp.ShiftLeft => "<<",
        BinaryOp.ShiftRight => ">>",
        BinaryOp.Equal => "==",
        BinaryOp.NotEqual => "!=",
        BinaryOp.Less => "<",
        BinaryOp.LessOrEqual => "<=",
        BinaryOp.Greater => ">",
        BinaryOp.GreaterOrEqual => ">=",
        BinaryOp.AndAlso => "&&",
        BinaryOp.OrElse => "||",
        _ => op.ToString(),
    };

    private static string UnaryText(UnaryOp op) => op switch
    {
        UnaryOp.Negate => "-",
        UnaryOp.Plus => "+",
        UnaryOp.Not => "!",
        _ => "~",
    };

    private static BinaryOp? BinaryOperator(string text) => text switch
    {
        "+" => BinaryOp.Add,
        "-" => BinaryOp.Subtract,
        "*" => BinaryOp.Multiply,
        "/" => BinaryOp.Divide,
        "%" => BinaryOp.Remainder,
        "&" => BinaryOp.And,
        "|" => BinaryOp.Or,
        "^" => BinaryOp.Xor,
        "<<" => BinaryOp.ShiftLeft,
        ">>" => BinaryOp.ShiftRight,
        "==" => BinaryOp.Equal,
        "!=" => BinaryOp.NotEqual,
        "<" => BinaryOp.Less,
        "<=" => BinaryOp.LessOrEqual,
        ">" => BinaryOp.Greater,
        ">=" => BinaryOp.GreaterOrEqual,
        "&&" => BinaryOp.AndAlso,
        "||" => BinaryOp.OrElse,
        _ => null,
    };

    private static BinaryOp? CompoundOperator(string text) => text switch
    {
        "+=" => BinaryOp.Add,
        "-=" => BinaryOp.Subtract,
        "*=" => BinaryOp.Multiply,
        "/=" => BinaryOp.Divide,
        "%=" => BinaryOp.Remainder,
        "&=" => BinaryOp.And,
        "|=" => BinaryOp.Or,
        "^=" => BinaryOp.Xor,
        "<<=" => BinaryOp.ShiftLeft,
        ">>=" => BinaryOp.ShiftRight,
        _ => null,
    };
}
