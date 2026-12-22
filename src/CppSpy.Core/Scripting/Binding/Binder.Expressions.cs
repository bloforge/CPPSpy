using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundExpression? BindValue(Expression expression, CsType? expected = null)
    {
        switch (expression)
        {
            case LiteralExpression literal:
                return BindLiteral(literal);
            case NameExpression name:
                return ValueOf(BindName(name), name.Span, name.Name);
            case MemberAccessExpression member:
                return ValueOf(BindMemberAccess(member), member.Span, member.Name);
            case ElementAccessExpression element:
                return BindElementAccess(element);
            case InvocationExpression invocation:
                return BindInvocation(invocation);
            case ObjectCreationExpression creation:
                return BindObjectCreation(creation, expected);
            case ArrayCreationExpression array:
                return BindArrayCreation(array);
            case InitializerExpression initializer when expected is { Kind: CsTypeKind.Array }:
                return BindArrayInitializer(initializer, expected);
            case AssignmentExpression assignment:
                return BindAssignment(assignment);
            case BinaryExpression binary:
                return BindBinary(binary);
            case PrefixExpression prefix:
                return BindPrefix(prefix);
            case PostfixExpression postfix:
                return BindPostfix(postfix);
            case ConditionalExpression conditional:
                return BindConditional(conditional, expected);
            case ParenthesizedExpression parenthesized:
                return BindValue(parenthesized.Inner, expected);
            case CastExpression cast:
                return BindCast(cast);
            case AsExpression asExpression:
                return BindAs(asExpression);
            case IsExpression isExpression:
                return BindIs(isExpression);
            case TypeOfExpression typeOf:
                return BindTypeOf(typeOf);
            case ThisExpression:
                return BindThis(expression.Span);
            case DefaultExpression defaultExpression:
                return BindDefault(defaultExpression, expected);
            case InterpolatedStringExpression interpolated:
                return BindInterpolated(interpolated);
            default:
                Unsupported(expression.Span, "this expression is not supported in scripts yet");
                return null;
        }
    }

    private BoundExpression? ValueOf(NameResult? result, TextSpan span, string name)
    {
        if (result is null) return null;
        if (result.Value is { } value) return value;
        if (result.Type is not null)
        {
            Error("CS0119", span, $"{name} is a type, not a value");
            return null;
        }
        if (ImplicitMethods(name).Count > 0)
        {
            Unsupported(span, "method groups are not supported in scripts yet");
            return null;
        }
        Error("CS0103", span, $"the name {name} does not exist in the current context");
        return null;
    }

    private BoundExpression? BindLiteral(LiteralExpression literal)
    {
        switch (literal.Kind)
        {
            case LiteralKind.Null:
                return new BoundLiteral(CsTypes.Null, null);
            case LiteralKind.Boolean:
                return new BoundLiteral(CsTypes.Bool, literal.Value);
            case LiteralKind.Character:
                return new BoundLiteral(CsTypes.Char, literal.Value);
            case LiteralKind.String:
                return _symbols.StringType is { } stringType ? new BoundLiteral(stringType, literal.Value) : null;
            case LiteralKind.Integer:
                return BindIntegerLiteral(literal);
            case LiteralKind.Real when literal.Value is float single:
                return new BoundLiteral(CsTypes.Float, single);
            case LiteralKind.Real when literal.Value is double real:
                return new BoundLiteral(CsTypes.Double, real);
            default:
                Unsupported(literal.Span, "this literal is not supported in scripts yet");
                return null;
        }
    }

    private BoundExpression? BindIntegerLiteral(LiteralExpression literal)
    {
        ulong value = Convert.ToUInt64(literal.Value);
        bool unsigned = literal.Suffix.Contains('u', StringComparison.OrdinalIgnoreCase);
        bool longSuffix = literal.Suffix.Contains('l', StringComparison.OrdinalIgnoreCase);
        if (!unsigned && !longSuffix)
        {
            if (value <= int.MaxValue) return new BoundLiteral(CsTypes.Int, (int)value);
            if (value <= long.MaxValue) return new BoundLiteral(CsTypes.Long, (long)value);
            return new BoundLiteral(CsTypes.ULong, value);
        }
        if (unsigned && !longSuffix)
        {
            if (value <= uint.MaxValue) return new BoundLiteral(CsTypes.UInt, (uint)value);
            return new BoundLiteral(CsTypes.ULong, value);
        }
        if (!unsigned) return value <= long.MaxValue ? new BoundLiteral(CsTypes.Long, (long)value) : new BoundLiteral(CsTypes.ULong, value);
        return new BoundLiteral(CsTypes.ULong, value);
    }

    private NameResult? BindName(NameExpression name)
    {
        if (AtCursor(name.Name))
        {
            FoundName();
            return null;
        }
        if (FindLocal(name.Name) is { } local) return new NameResult(new BoundVariableAccess(local), null, null);
        if (name.TypeArguments.Count == 0 && BindImplicitMember(name.Name, name.Span) is { } member) return member;
        if (PredefinedType(name.Name, name.Span, report: false) is { } predefined) return new NameResult(null, predefined, null);
        if (FindType(name.Name, name.TypeArguments.Count) is { } definition) return TypeResult(definition, name.Span);
        return new NameResult(null, null, name.Name);
    }

    private NameResult? BindImplicitMember(string name, TextSpan span)
    {
        if (_class is null || _body is null) return null;
        if (_class.IsNew)
        {
            if (_class.Fields.FirstOrDefault(field => field.Name == name) is { } scriptField)
            {
                var symbol = new FieldSymbol(-1, -1, name, scriptField.Type, scriptField.IsStatic, scriptField.Offset) { ScriptType = _class.FullName };
                return new NameResult(FieldAccess(symbol, null, span), null, null);
            }
            if ((ScriptGetter(_class, name, false) ?? ScriptGetter(_class, name, true)) is not { } scriptGetter) return null;
            var scriptReceiver = scriptGetter.IsStatic ? null : ThisReceiver(span);
            if (scriptReceiver is null && !scriptGetter.IsStatic) return null;
            return new NameResult(new BoundCall(scriptReceiver, scriptGetter, Array.Empty<BoundExpression>(), CallKindFor(scriptGetter, false)), null, null);
        }
        var ownerRef = _class.ThisRef!;
        if (_symbols.FieldsNamed(ownerRef, name) is { Count: > 0 } fields)
            return new NameResult(FieldAccess(fields[0], null, span), null, null);
        if (_symbols.PropertiesNamed(ownerRef, name) is { Count: > 0 } properties)
        {
            var getter = properties[0].Getter;
            if (getter is null) return null;
            var receiver = getter.IsStatic ? null : ThisReceiver(span);
            if (receiver is null && !getter.IsStatic) return null;
            return new NameResult(new BoundCall(receiver, getter, Array.Empty<BoundExpression>(), CallKindFor(getter, false)), null, null);
        }
        return null;
    }

    private BoundExpression? FieldAccess(FieldSymbol field, BoundExpression? receiver, TextSpan span)
    {
        if (_symbols.ConstantOf(field) is { } constant) return constant;
        if (field.IsStatic) return new BoundFieldAccess(null, field);
        if (receiver is null)
        {
            if (ThisReceiver(span) is not { } implicitThis) return null;
            receiver = implicitThis;
        }
        return new BoundFieldAccess(receiver, field);
    }

    private BoundThis? ThisReceiver(TextSpan span)
    {
        if (_body is null || _class is null) return null;
        if (_body.IsStatic)
        {
            Error("CS0120", span, "an object reference is required for the non-static member");
            return null;
        }
        return new BoundThis(_class.ThisType);
    }

    private NameResult? TypeResult(int definition, TextSpan span)
    {
        if (_symbols.IsGenericDefinition(definition))
        {
            Error("CS0305", span, $"{_symbols.Program.TypeName(definition, false)} requires type arguments");
            return null;
        }
        return _symbols.ByvalType(definition) is { } reference && _symbols.Describe(reference) is { } type
            ? new NameResult(null, type, null)
            : null;
    }

    private NameResult? BindMemberAccess(MemberAccessExpression member)
    {
        if (member.Target is BaseExpression)
        {
            if (AtCursor(member.Name)) FoundBaseMember();
            Unsupported(member.Span, "base members are only supported in method calls");
            return null;
        }
        var target = BindTarget(member.Target);
        return target is null ? null : MemberOf(target, member);
    }

    private NameResult? MemberOf(NameResult target, MemberAccessExpression member)
    {
        if (AtCursor(member.Name))
        {
            FoundMember(target);
            return null;
        }
        if (target.Namespace is { } ns)
        {
            string full = ScriptSymbols.Qualify(ns, member.Name);
            int arity = member.TypeArguments.Count;
            if (_symbols.TypeDefinition(arity == 0 ? full : full + "`" + arity) is { } definition) return TypeResult(definition, member.Span);
            return new NameResult(null, null, full);
        }
        if (target.Type is { } type) return StaticMember(type, member);
        return target.Value is { } value ? InstanceMember(value, member) : null;
    }

    private NameResult? BindTarget(Expression target) => target switch
    {
        NameExpression name => BindName(name),
        MemberAccessExpression member => BindMemberAccess(member),
        _ => BindValue(target) is { } value ? new NameResult(value, null, null) : null,
    };

    private NameResult? StaticMember(CsType type, MemberAccessExpression member)
    {
        if (ScriptClassOf(type) is { } script)
        {
            var field = script.Fields.FirstOrDefault(f => f.Name == member.Name && f.IsStatic);
            if (field is null && ScriptGetter(script, member.Name, true) is { } staticGetter)
                return new NameResult(new BoundCall(null, staticGetter, Array.Empty<BoundExpression>(), CallKindFor(staticGetter, false)), null, null);
            return field is null ? null : new NameResult(new BoundFieldAccess(null, new FieldSymbol(-1, -1, member.Name, field.Type, true, -1) { ScriptType = script.FullName }), null, null);
        }
        if (_symbols.ClassRefOf(type) is not { } reference)
        {
            Error("CS0117", member.Span, $"{type.Name} does not contain a definition for {member.Name}");
            return null;
        }
        var staticField = _symbols.FieldsNamed(reference, member.Name).FirstOrDefault(f => f.IsStatic);
        if (staticField is not null) return new NameResult(FieldAccess(staticField, null, member.Span), null, null);
        var getter = _symbols.PropertiesNamed(reference, member.Name).Select(p => p.Getter).FirstOrDefault(g => g is { IsStatic: true });
        if (getter is not null) return new NameResult(new BoundCall(null, getter, Array.Empty<BoundExpression>(), CallKind.Static), null, null);
        if (type.TypeDef >= 0 && _symbols.NestedType(type.TypeDef, member.Name) is { } nested)
            return TypeResult(nested, member.Span);
        Error("CS0117", member.Span, $"{type.Name} does not contain a definition for {member.Name}");
        return null;
    }

    private NameResult? InstanceMember(BoundExpression value, MemberAccessExpression member)
    {
        var type = value.Type;
        if (type.Kind == CsTypeKind.Array && member.Name == "Length") return new NameResult(new BoundArrayLength(value), null, null);
        if (ScriptClassOf(type) is { } script)
        {
            var field = script.Fields.FirstOrDefault(f => f.Name == member.Name && !f.IsStatic);
            if (field is null && ScriptGetter(script, member.Name, false) is { } instanceGetter)
                return new NameResult(new BoundCall(value, instanceGetter, Array.Empty<BoundExpression>(), CallKindFor(instanceGetter, false)), null, null);
            if (field is null)
            {
                Error("CS1061", member.Span, $"{type.Name} does not contain a definition for {member.Name}");
                return null;
            }
            return new NameResult(new BoundFieldAccess(value, new FieldSymbol(-1, -1, member.Name, field.Type, false, field.Offset) { ScriptType = script.FullName }), null, null);
        }
        if (_symbols.ClassRefOf(type) is not { } reference)
        {
            Error("CS1061", member.Span, $"{type.Name} does not contain a definition for {member.Name}");
            return null;
        }
        var instanceField = _symbols.FieldsNamed(reference, member.Name).FirstOrDefault(f => !f.IsStatic);
        if (instanceField is not null) return new NameResult(new BoundFieldAccess(value, instanceField), null, null);
        var getter = _symbols.PropertiesNamed(reference, member.Name).Select(p => p.Getter).FirstOrDefault(g => g is { IsStatic: false });
        if (getter is not null) return new NameResult(new BoundCall(value, getter, Array.Empty<BoundExpression>(), CallKindFor(getter, false)), null, null);
        Error("CS1061", member.Span, $"{type.Name} does not contain a definition for {member.Name}");
        return null;
    }

    private BoundExpression? BindAssignment(AssignmentExpression assignment)
    {
        if (assignment.Operator == "=")
        {
            if (BindAssignedTarget(assignment.Target) is not { } written) return null;
            if (BindValue(assignment.Value, written.Type) is not { } assigned) return null;
            return ConvertTo(assigned, written.Type, assignment.Value.Span) is { } converted ? Store(written, converted) : null;
        }
        if (BindValue(assignment.Target) is not { } read) return null;
        if (ToLValue(read, assignment.Target.Span) is not { } target) return null;
        if (assignment.Operator == "??=") return BindNullCoalesceAssignment(assignment, read, target);
        if (CompoundOperator(assignment.Operator) is not { } op)
        {
            Unsupported(assignment.Span, $"the operator {assignment.Operator} is not supported in scripts yet");
            return null;
        }
        if (BindValue(assignment.Value) is not { } right) return null;
        if (op == BinaryOp.Add && target.Type.Kind == CsTypeKind.String)
        {
            var concat = ConcatenateParts(read, right, assignment.Span);
            return concat is null ? null : Store(target, concat);
        }
        if (target.Storage is not null && !IsSmallIntegral(target.Type) && ImplicitRank(right, target.Type) is not null)
        {
            if (ConvertTo(right, target.Type, assignment.Value.Span) is not { } storedValue) return null;
            return new BoundCompoundAssignment(op, target.Storage, storedValue);
        }
        var combined = BinaryOf(op, read, right, assignment.Span);
        if (combined is null) return null;
        var narrowed = Numeric(target.Type) is not null ? NumericConvert(combined, target.Type, assignment.Span) : ConvertTo(combined, target.Type, assignment.Span);
        return narrowed is { } result ? Store(target, result) : null;
    }

    private LValue? BindAssignedTarget(Expression target)
    {
        if (target is not MemberAccessExpression { Target: not BaseExpression } member)
        {
            if (BindValue(target) is not { } plain) return null;
            return ToLValue(plain, target.Span);
        }
        if (BindTarget(member.Target) is not { } receiver) return null;
        if (receiver.Value is { } value && SetOnlyProperty(value, member.Name) is { } setOnly)
            return new LValue(setOnly.Type, null, setOnly.Setter, null, value, Array.Empty<BoundExpression>());
        if (ValueOf(MemberOf(receiver, member), member.Span, member.Name) is not { } read) return null;
        return ToLValue(read, target.Span);
    }

    private PropertySymbol? SetOnlyProperty(BoundExpression value, string name)
    {
        if (ScriptClassOf(value.Type) is not null || _symbols.ClassRefOf(value.Type) is not { } reference) return null;
        return _symbols.PropertiesNamed(reference, name).FirstOrDefault(p => p.Getter is null && p.Setter is { IsStatic: false });
    }

    private BoundExpression? BindNullCoalesceAssignment(AssignmentExpression assignment, BoundExpression read, LValue target)
    {
        if (!target.Type.IsReference)
        {
            Error("CS0019", assignment.Span, $"operator ??= cannot be applied to a value of type {target.Type.Name}");
            return null;
        }
        if (target.Storage is null)
        {
            Unsupported(assignment.Span, "??= is only supported on variables and fields in scripts yet");
            return null;
        }
        if (BindValue(assignment.Value, target.Type) is not { } fallback) return null;
        if (ConvertTo(fallback, target.Type, assignment.Value.Span) is not { } converted) return null;
        return new BoundAssignment(target.Storage, new BoundNullCoalesce(read, converted, target.Type));
    }

    private static bool IsStorage(BoundExpression expression) => expression switch
    {
        BoundFieldAccess { Receiver: { Type.Kind: CsTypeKind.Struct } receiver } => IsStorage(receiver),
        BoundFieldAccess or BoundVariableAccess or BoundArrayElement or BoundThis => true,
        _ => false,
    };

    private static bool IsSmallIntegral(CsType type) =>
        type.Kind is CsTypeKind.Byte or CsTypeKind.SByte or CsTypeKind.Short or CsTypeKind.UShort or CsTypeKind.Char;

    private BoundExpression? Store(LValue target, BoundExpression value)
    {
        if (target.Storage is not null) return new BoundAssignment(target.Storage, value);
        if (target.Setter is null) return null;
        return new BoundPropertySet(target.Receiver, target.Setter, target.Indices, value);
    }

    private LValue? ToLValue(BoundExpression read, TextSpan span)
    {
        switch (read)
        {
            case BoundFieldAccess field when !IsStorage(field):
                Error("CS1612", span, $"cannot modify {field.Field.Name} because it is not a variable");
                return null;
            case BoundVariableAccess or BoundFieldAccess or BoundArrayElement:
                return new LValue(read.Type, read, null, null, null, Array.Empty<BoundExpression>());
            case BoundCall { Method.Name: var name } call when name.StartsWith("get_", StringComparison.Ordinal):
                var setter = FindSetter(call.Method, call.Receiver);
                if (setter is null)
                {
                    Error("CS0200", span, $"the property {name[4..]} has no setter");
                    return null;
                }
                return new LValue(read.Type, null, setter, call.Method, call.Receiver, call.Arguments);
            default:
                Error("CS0131", span, "the left side of an assignment must be a variable, field or property");
                return null;
        }
    }

    private MethodSymbol? FindSetter(MethodSymbol getter, BoundExpression? receiver)
    {
        if (getter.ScriptType is not null)
            return _declared.Select(method => method.Symbol).FirstOrDefault(symbol => symbol.Name == "set_" + getter.Name[4..] && symbol.ScriptType == getter.ScriptType && symbol.IsStatic == getter.IsStatic && symbol.ParameterTypes.Count == 1);
        var reference = receiver is null ? _symbols.ByvalType(getter.DeclaringType) : _symbols.ClassRefOf(receiver.Type);
        if (reference is null) return null;
        string name = "set_" + getter.Name[4..];
        return _symbols.MethodsNamed(reference, name).FirstOrDefault(m => m.IsStatic == getter.IsStatic && m.ParameterTypes.Count == getter.ParameterTypes.Count + 1);
    }

    private BoundExpression? BindPrefix(PrefixExpression prefix)
    {
        if (prefix.Operator is "++" or "--")
            return BindIncrement(prefix.Operand, prefix.Operator == "++", isPrefix: true, prefix.Span);
        if (BindValue(prefix.Operand) is not { } operand) return null;
        switch (prefix.Operator)
        {
            case "!":
                return ConvertTo(operand, CsTypes.Bool, prefix.Operand.Span) is { } boolean ? new BoundUnary(UnaryOp.Not, boolean, CsTypes.Bool) : null;
            case "-":
                return NegateOrFold(operand, prefix.Span);
            case "+":
                return UnaryNumeric(UnaryOp.Plus, operand, prefix.Span);
            case "~":
                return UnaryNumeric(UnaryOp.BitwiseNot, operand, prefix.Span);
            default:
                Unsupported(prefix.Span, $"the operator {prefix.Operator} is not supported in scripts yet");
                return null;
        }
    }

    private BoundExpression? BindPostfix(PostfixExpression postfix)
    {
        if (postfix.Operator is "++" or "--")
            return BindIncrement(postfix.Operand, postfix.Operator == "++", isPrefix: false, postfix.Span);
        Unsupported(postfix.Span, $"the operator {postfix.Operator} is not supported in scripts yet");
        return null;
    }

    private BoundExpression? BindIncrement(Expression operand, bool increment, bool isPrefix, TextSpan span)
    {
        if (BindValue(operand) is not { } read) return null;
        if (ToLValue(read, operand.Span) is not { } target) return null;
        if (!target.Type.IsNumeric || target.Type.Kind is CsTypeKind.IntPtr or CsTypeKind.UIntPtr)
        {
            Error("CS0023", span, $"the operator {(increment ? "++" : "--")} cannot be applied to {target.Type.Name}");
            return null;
        }
        if (target.Storage is not null) return new BoundIncrement(target.Storage, increment, isPrefix);
        if (!isPrefix)
        {
            Unsupported(span, "post-increment of a property is not supported in scripts yet");
            return null;
        }
        var one = new BoundLiteral(target.Type, OneOf(target.Type.Kind));
        var sum = BinaryOf(increment ? BinaryOp.Add : BinaryOp.Subtract, read, one, span);
        return sum is null ? null : Store(target, sum);
    }

    private static object? OneOf(CsTypeKind kind) => kind switch
    {
        CsTypeKind.SByte => (sbyte)1,
        CsTypeKind.Byte => (byte)1,
        CsTypeKind.Short => (short)1,
        CsTypeKind.UShort => (ushort)1,
        CsTypeKind.Int => 1,
        CsTypeKind.UInt => 1u,
        CsTypeKind.Long => 1L,
        CsTypeKind.ULong => 1UL,
        CsTypeKind.Float => 1f,
        CsTypeKind.Double => 1d,
        CsTypeKind.Char => (char)1,
        _ => null,
    };

    private BoundExpression? BindConditional(ConditionalExpression conditional, CsType? expected)
    {
        var condition = BindCondition(conditional.Condition);
        var whenTrue = BindValue(conditional.WhenTrue, expected);
        var whenFalse = BindValue(conditional.WhenFalse, expected);
        if (whenTrue is null || whenFalse is null) return null;
        if (CommonType(whenTrue.Type, whenFalse.Type) is not { } type)
        {
            Error("CS0173", conditional.Span, $"no implicit conversion between {whenTrue.Type.Name} and {whenFalse.Type.Name}");
            return null;
        }
        var trueValue = ConvertTo(whenTrue, type, conditional.WhenTrue.Span);
        var falseValue = ConvertTo(whenFalse, type, conditional.WhenFalse.Span);
        return trueValue is null || falseValue is null ? null : new BoundConditional(condition, trueValue, falseValue, type);
    }

    private BoundExpression? BindCast(CastExpression cast)
    {
        if (ResolveType(cast.Type) is not { } type) return null;
        if (BindValue(cast.Operand, type) is not { } operand) return null;
        return ExplicitConversion(operand, type, cast.Span);
    }

    private BoundExpression? BindAs(AsExpression expression)
    {
        if (ResolveType(expression.Type) is not { } type) return null;
        if (BindValue(expression.Operand) is not { } operand) return null;
        if (!operand.Type.IsReference || !type.IsReference)
        {
            Error("CS0077", expression.Span, "as requires reference types");
            return null;
        }
        return new BoundConversion(operand, ConversionKind.As, type);
    }

    private BoundExpression? BindIs(IsExpression expression)
    {
        if (ResolveType(expression.Type) is not { } type) return null;
        if (BindValue(expression.Operand) is not { } operand) return null;
        if (expression.Designation is null) return new BoundTypeTest(operand, type);
        if (!operand.Type.IsReference || !type.IsReference)
        {
            Unsupported(expression.Span, "a pattern variable needs reference types in scripts yet");
            return null;
        }
        var variable = new BoundVariable(NextId(), expression.Designation, type, VariableKind.Local, -1);
        DeclareLocal(variable, expression.Span);
        _body!.Locals.Add(variable);
        var assigned = new BoundAssignment(new BoundVariableAccess(variable), new BoundConversion(operand, ConversionKind.As, type));
        return new BoundBinary(BinaryOp.ReferenceNotEqual, assigned, new BoundLiteral(CsTypes.Null, null), CsTypes.Bool);
    }

    private BoundExpression? BindTypeOf(TypeOfExpression expression)
    {
        if (ResolveType(expression.Type) is not { } type) return null;
        if (SystemType() is not { } systemType) return null;
        return new BoundTypeOf(type, systemType);
    }

    private CsType? SystemType()
    {
        if (_symbols.TypeDefinition("System.Type") is not { } definition) return null;
        return _symbols.ByvalType(definition) is { } reference ? _symbols.Describe(reference) : null;
    }

    private BoundExpression? BindThis(TextSpan span) => ThisReceiver(span);

    private BoundExpression? BindDefault(DefaultExpression expression, CsType? expected)
    {
        var type = expression.Type is null ? expected : ResolveType(expression.Type);
        if (type is null)
        {
            Error("CS8716", expression.Span, "default needs a type here");
            return null;
        }
        return new BoundDefault(type);
    }

    private BoundExpression? BindInterpolated(InterpolatedStringExpression interpolated)
    {
        if (_symbols.StringType is not { } stringType) return null;
        var parts = new List<BoundExpression>();
        foreach (var part in interpolated.Parts)
        {
            if (part is InterpolationHole hole)
            {
                if (hole.Alignment is not null || hole.Format is not null)
                {
                    Unsupported(hole.Span, "format and alignment in interpolated strings are not supported yet");
                    return null;
                }
                if (BindValue(hole.Value) is not { } value) return null;
                if (ToStringPart(value, stringType, hole.Span) is not { } part2) return null;
                parts.Add(part2);
            }
            else if (BindValue(part) is { } text && ToStringPart(text, stringType, part.Span) is { } converted) parts.Add(converted);
            else return null;
        }
        return ConcatNode(parts, stringType, interpolated.Span);
    }

    private BoundExpression? ToStringPart(BoundExpression value, CsType stringType, TextSpan span)
    {
        if (value.Type.Kind == CsTypeKind.String) return value;
        if (value.Type.Kind == CsTypeKind.Null) return new BoundLiteral(stringType, null);
        var candidates = MethodCandidates(value.Type, "ToString").Where(m => !m.IsStatic && m.ParameterTypes.Count == 0).ToList();
        if (candidates.Count == 0)
        {
            Error("CS1061", span, $"{value.Type.Name} does not contain a definition for ToString");
            return null;
        }
        return new BoundConversion(value, ConversionKind.ToString, stringType) { ToStringMethod = candidates[0] };
    }

    private BoundExpression? ConcatNode(List<BoundExpression> parts, CsType stringType, TextSpan span)
    {
        var concat = _symbols.ClassRefOf(stringType) is { } reference
            ? _symbols.MethodsNamed(reference, "Concat").FirstOrDefault(m => m.IsStatic && m.ParameterTypes.Count == 2 && m.ParameterTypes.All(p => p.Kind == CsTypeKind.String))
            : null;
        if (concat is null)
        {
            Error("CS0117", span, "String.Concat is not in the game");
            return null;
        }
        return new BoundStringConcat(parts, stringType) { ConcatMethod = concat };
    }
}
