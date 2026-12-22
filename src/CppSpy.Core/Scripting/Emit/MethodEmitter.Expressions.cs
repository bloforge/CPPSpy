using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private void EmitExpression(BoundExpression expression)
    {
        switch (expression)
        {
            case BoundLiteral literal:
                EmitLiteral(literal);
                break;
            case BoundDefault defaults when IsStruct(defaults.Type):
                EmitStructDefault(defaults.Type);
                break;
            case BoundDefault defaults:
                EmitZero(Scalar.Of(defaults.Type));
                break;
            case BoundThis:
                LoadSlot(_frame.Variable(ThisKey), Pointer, 0);
                break;
            case BoundVariableAccess access when IsStruct(access.Variable.Type):
                AddressOfExpression(access);
                break;
            case BoundVariableAccess { Variable.ByRef: true } access:
                EmitPlaceLoad(access);
                break;
            case BoundVariableAccess access:
                LoadSlot(_frame.Variable(access.Variable.Id), Scalar.Of(access.Variable.Type), 0);
                break;
            case BoundFieldAccess or BoundArrayElement when IsStruct(expression.Type):
                AddressOfExpression(expression);
                break;
            case BoundFieldAccess or BoundArrayElement:
                EmitPlaceLoad(expression);
                break;
            case BoundArrayLength length:
                EmitArrayLength(length);
                break;
            case BoundAssignment assignment:
                EmitAssignment(assignment);
                break;
            case BoundCompoundAssignment compound:
                EmitCompoundAssignment(compound);
                break;
            case BoundIncrement increment:
                EmitIncrement(increment);
                break;
            case BoundCall call:
                EmitInvocation(call.Method, call.Kind, call.Receiver, call.Arguments, original: false);
                break;
            case BoundOriginalCall original:
                EmitInvocation(original.Method, CallKind.Static, null, original.Arguments, original: true);
                break;
            case BoundPropertySet set:
                EmitPropertySet(set);
                break;
            case BoundObjectCreation creation:
                EmitObjectCreation(creation);
                break;
            case BoundObjectInitializer initializer:
                EmitObjectInitializer(initializer);
                break;
            case BoundArrayCreation array:
                EmitArrayCreation(array);
                break;
            case BoundUnary unary:
                EmitUnary(unary);
                break;
            case BoundBinary binary:
                EmitBinary(binary);
                break;
            case BoundConditional conditional:
                EmitConditional(conditional);
                break;
            case BoundNullCoalesce coalesce:
                EmitNullCoalesce(coalesce);
                break;
            case BoundConversion conversion:
                EmitConversion(conversion);
                break;
            case BoundTypeTest test:
                EmitTypeTest(test);
                break;
            case BoundTypeOf typeOf:
                EmitTypeOf(typeOf);
                break;
            case BoundStringConcat concat:
                EmitStringConcat(concat);
                break;
            default:
                throw new EmitException($"expression {expression.GetType().Name} is not supported yet");
        }
    }

    private void EmitLiteral(BoundLiteral literal)
    {
        switch (literal.Value)
        {
            case null when literal.Type.Kind is CsTypeKind.Null or CsTypeKind.Class or CsTypeKind.Object or CsTypeKind.Array or CsTypeKind.Interface:
                MoveConstant(0, true, 0);
                return;
            case null:
                throw new EmitException($"null is not a {literal.Type.Name}");
            case string text:
                EmitStringLiteral(text);
                return;
            case float single:
                EmitFloatConstant(Scalar.Of(literal.Type), (uint)BitConverter.SingleToInt32Bits(single));
                return;
            case double real:
                EmitFloatConstant(Scalar.Of(literal.Type), unchecked((ulong)BitConverter.DoubleToInt64Bits(real)));
                return;
            default:
                var scalar = Scalar.Of(literal.Type);
                MoveConstant(0, scalar.Wide, unchecked((ulong)IntegralValue(literal.Value)));
                return;
        }
    }

    private static long IntegralValue(object? value) => value switch
    {
        bool flag => flag ? 1 : 0,
        char character => character,
        sbyte number => number,
        byte number => number,
        short number => number,
        ushort number => number,
        int number => number,
        uint number => number,
        long number => number,
        ulong number => unchecked((long)number),
        _ => throw new EmitException($"literal {value?.GetType().Name ?? "null"} is not supported"),
    };

    private void EmitStringLiteral(string text)
    {
        var slot = _runtime.StringLiteralSlot(text);
        if (slot.IsOk)
        {
            LoadSlotValue("x0", "x0", slot.Value);
            return;
        }
        if (_options.Data is not { } data) throw new EmitException(slot.Error!);
        if (text.Contains('\0')) throw new EmitException("text with a null character is only supported when the game has it too");
        ulong address = data.Add(System.Text.Encoding.UTF8.GetBytes(text + "\0"), 1);
        _code.PageAddress("x0", address);
        _code.PageOffset("x0", address);
        CallHelper(ScriptRuntimeHelper.StringNew);
    }

    private void EmitFloatConstant(Scalar type, ulong bits)
    {
        bool wide = type.Size == 8;
        MoveConstant(9, wide, bits);
        _code.Emit($"fmov {Asm.Fp(0, !wide)}, {Asm.Reg(9, wide)}");
    }

    private void EmitZero(Scalar type)
    {
        if (type.IsFloat) EmitFloatConstant(type, 0);
        else MoveConstant(0, type.Wide, 0);
    }

    private void MoveConstant(int register, bool wide, ulong bits)
    {
        if (!wide) bits &= 0xFFFFFFFF;
        if (bits == 0)
        {
            _code.Emit($"movz {Asm.Reg(register, wide)}, #0");
            return;
        }
        bool first = true;
        for (int chunk = 0; chunk < (wide ? 4 : 2); chunk++)
        {
            ulong part = (bits >> (chunk * 16)) & 0xFFFF;
            if (part == 0) continue;
            string shift = chunk == 0 ? "" : $", lsl #{chunk * 16}";
            _code.Emit($"{(first ? "movz" : "movk")} {Asm.Reg(register, wide)}, #{part}{shift}");
            first = false;
        }
    }

    private void EmitBinary(BoundBinary binary)
    {
        if (binary.Op is BinaryOp.AndAlso or BinaryOp.OrElse)
        {
            EmitShortCircuit(binary);
            return;
        }
        var operand = Scalar.Of(binary.Left.Type);
        EmitExpression(binary.Left);
        int left = _frame.Temp();
        StoreSlot(left, operand, 0);
        EmitExpression(binary.Right);
        LoadSlot(left, operand, 1);
        _frame.Release(left);
        EmitOperator(binary.Op, operand);
    }

    private void EmitShortCircuit(BoundBinary binary)
    {
        int decided = _code.NewLabel(), end = _code.NewLabel();
        EmitExpression(binary.Left);
        _code.Branch(binary.Op == BinaryOp.AndAlso ? "cbz w0, " : "cbnz w0, ", decided);
        EmitExpression(binary.Right);
        _code.Branch("b ", end);
        _code.Bind(decided);
        MoveConstant(0, false, binary.Op == BinaryOp.AndAlso ? 0UL : 1UL);
        _code.Bind(end);
    }

    private void EmitOperator(BinaryOp op, Scalar type)
    {
        if (type.IsFloat)
        {
            EmitFloatOperator(op, type);
            return;
        }
        string r0 = Asm.Reg(0, type.Wide), r1 = Asm.Reg(1, type.Wide), r2 = Asm.Reg(2, type.Wide);
        int bits = type.Size * 8;
        string divide = type.Signed ? "sdiv" : "udiv";
        string shiftRight = type.Signed ? "asr" : "lsr";
        if (op is BinaryOp.Divide or BinaryOp.Remainder) _code.Branch($"cbz {r0}, ", ThrowLabel("DivideByZeroException"));
        switch (op)
        {
            case BinaryOp.Add: _code.Emit($"add {r0}, {r1}, {r0}"); break;
            case BinaryOp.Subtract: _code.Emit($"sub {r0}, {r1}, {r0}"); break;
            case BinaryOp.Multiply: _code.Emit($"mul {r0}, {r1}, {r0}"); break;
            case BinaryOp.Divide: _code.Emit($"{divide} {r0}, {r1}, {r0}"); break;
            case BinaryOp.Remainder:
                _code.Emit($"{divide} {r2}, {r1}, {r0}");
                _code.Emit($"msub {r0}, {r2}, {r0}, {r1}");
                break;
            case BinaryOp.And: _code.Emit($"and {r0}, {r1}, {r0}"); break;
            case BinaryOp.Or: _code.Emit($"orr {r0}, {r1}, {r0}"); break;
            case BinaryOp.Xor: _code.Emit($"eor {r0}, {r1}, {r0}"); break;
            case BinaryOp.ShiftLeft:
                _code.Emit($"and {r0}, {r0}, #{bits - 1}");
                _code.Emit($"lsl {r0}, {r1}, {r0}");
                break;
            case BinaryOp.ShiftRight:
                _code.Emit($"and {r0}, {r0}, #{bits - 1}");
                _code.Emit($"{shiftRight} {r0}, {r1}, {r0}");
                break;
            case BinaryOp.Equal: EmitIntegerCompare(r1, r0, "eq"); break;
            case BinaryOp.NotEqual: EmitIntegerCompare(r1, r0, "ne"); break;
            case BinaryOp.ReferenceEqual: EmitIntegerCompare(r1, r0, "eq"); break;
            case BinaryOp.ReferenceNotEqual: EmitIntegerCompare(r1, r0, "ne"); break;
            case BinaryOp.Less: EmitIntegerCompare(r1, r0, type.Signed ? "lt" : "lo"); break;
            case BinaryOp.LessOrEqual: EmitIntegerCompare(r1, r0, type.Signed ? "le" : "ls"); break;
            case BinaryOp.Greater: EmitIntegerCompare(r1, r0, type.Signed ? "gt" : "hi"); break;
            case BinaryOp.GreaterOrEqual: EmitIntegerCompare(r1, r0, type.Signed ? "ge" : "hs"); break;
            default: throw new EmitException($"operator {op} is not supported here");
        }
    }

    private void EmitIntegerCompare(string left, string right, string condition)
    {
        _code.Emit($"cmp {left}, {right}");
        _code.Emit($"cset w0, {condition}");
    }

    private void EmitFloatOperator(BinaryOp op, Scalar type)
    {
        bool single = type.Size == 4;
        string s0 = Asm.Fp(0, single), s1 = Asm.Fp(1, single);
        switch (op)
        {
            case BinaryOp.Add: _code.Emit($"fadd {s0}, {s1}, {s0}"); break;
            case BinaryOp.Subtract: _code.Emit($"fsub {s0}, {s1}, {s0}"); break;
            case BinaryOp.Multiply: _code.Emit($"fmul {s0}, {s1}, {s0}"); break;
            case BinaryOp.Divide: _code.Emit($"fdiv {s0}, {s1}, {s0}"); break;
            case BinaryOp.Remainder: EmitFloatRemainder(single); break;
            case BinaryOp.Equal: EmitFloatCompare(s1, s0, "eq"); break;
            case BinaryOp.NotEqual: EmitFloatCompare(s1, s0, "ne"); break;
            case BinaryOp.Less: EmitFloatCompare(s1, s0, "mi"); break;
            case BinaryOp.LessOrEqual: EmitFloatCompare(s1, s0, "ls"); break;
            case BinaryOp.Greater: EmitFloatCompare(s1, s0, "gt"); break;
            case BinaryOp.GreaterOrEqual: EmitFloatCompare(s1, s0, "ge"); break;
            default: throw new EmitException($"operator {op} is not supported on floating point values");
        }
    }

    private void EmitFloatRemainder(bool single)
    {
        _code.Emit($"fmov {Asm.Fp(2, single)}, {Asm.Fp(0, single)}");
        _code.Emit($"fmov {Asm.Fp(0, single)}, {Asm.Fp(1, single)}");
        _code.Emit($"fmov {Asm.Fp(1, single)}, {Asm.Fp(2, single)}");
        CallHelper(single ? ScriptRuntimeHelper.Fmodf : ScriptRuntimeHelper.Fmod);
    }

    private void EmitFloatCompare(string left, string right, string condition)
    {
        _code.Emit($"fcmp {left}, {right}");
        _code.Emit($"cset w0, {condition}");
    }

    private void EmitUnary(BoundUnary unary)
    {
        EmitExpression(unary.Operand);
        var type = Scalar.Of(unary.Operand.Type);
        string register = type.IsFloat ? Asm.Fp(0, type.Size == 4) : Asm.Reg(0, type.Wide);
        switch (unary.Op)
        {
            case UnaryOp.Plus:
                break;
            case UnaryOp.Negate:
                _code.Emit(type.IsFloat ? $"fneg {register}, {register}" : $"neg {register}, {register}");
                break;
            case UnaryOp.Not:
                _code.Emit("eor w0, w0, #1");
                break;
            case UnaryOp.BitwiseNot:
                _code.Emit($"mvn {register}, {register}");
                break;
        }
    }

    private void EmitConditional(BoundConditional conditional)
    {
        int otherwise = _code.NewLabel(), end = _code.NewLabel();
        EmitCondition(conditional.Condition, otherwise);
        EmitExpression(conditional.WhenTrue);
        _code.Branch("b ", end);
        _code.Bind(otherwise);
        EmitExpression(conditional.WhenFalse);
        _code.Bind(end);
    }

    private void EmitNullCoalesce(BoundNullCoalesce coalesce)
    {
        int end = _code.NewLabel();
        EmitExpression(coalesce.Left);
        _code.Branch("cbnz x0, ", end);
        EmitExpression(coalesce.Right);
        _code.Bind(end);
    }

    private void EmitConversion(BoundConversion conversion)
    {
        switch (conversion.Kind)
        {
            case ConversionKind.Numeric:
                EmitExpression(conversion.Operand);
                EmitNumeric(Scalar.Of(conversion.Operand.Type), Scalar.Of(conversion.Type));
                break;
            case ConversionKind.Upcast:
                EmitExpression(conversion.Operand);
                break;
            case ConversionKind.Box:
                EmitBox(conversion.Operand);
                break;
            case ConversionKind.Unbox:
                EmitExpression(conversion.Operand);
                CallHelper(ScriptRuntimeHelper.ObjectUnbox);
                if (!IsStruct(conversion.Type)) _code.Emit(Scalar.Of(conversion.Type).Memory(true, 0, "x0", 0));
                break;
            case ConversionKind.Cast:
                EmitTypeCheck(conversion.Operand, RuntimeTypeOf(conversion.Type), castOrThrow: true);
                break;
            case ConversionKind.As:
                EmitTypeCheck(conversion.Operand, RuntimeTypeOf(conversion.Type), castOrThrow: false);
                break;
            case ConversionKind.ToString:
                EmitToString(conversion);
                break;
            default:
                throw new EmitException($"conversion {conversion.Kind} is not supported yet");
        }
    }

    private void EmitNumeric(Scalar from, Scalar to)
    {
        if (from.IsFloat && to.IsFloat)
        {
            if (from.Size != to.Size) _code.Emit(to.Size == 8 ? "fcvt d0, s0" : "fcvt s0, d0");
            return;
        }
        if (!from.IsFloat && to.IsFloat)
        {
            _code.Emit($"{(from.Signed ? "scvtf" : "ucvtf")} {to.Register(0)}, {from.Register(0)}");
            return;
        }
        if (from.IsFloat)
        {
            _code.Emit($"{(to.Signed ? "fcvtzs" : "fcvtzu")} {to.Register(0)}, {from.Register(0)}");
            NormalizeInteger(to);
            return;
        }
        if (to.Size == 8)
        {
            if (from.Size < 8 && from.Signed) _code.Emit("sxtw x0, w0");
            return;
        }
        NormalizeInteger(to);
    }

    private void NormalizeInteger(Scalar type, int register = 0)
    {
        string r = Asm.Reg(register, false);
        switch (type.Size)
        {
            case 1:
                _code.Emit($"{(type.Signed ? "sbfx" : "ubfx")} {r}, {r}, #0, #8");
                break;
            case 2:
                _code.Emit($"{(type.Signed ? "sbfx" : "ubfx")} {r}, {r}, #0, #16");
                break;
            case 4:
                _code.Emit($"mov {r}, {r}");
                break;
        }
    }

    private void EmitBox(BoundExpression operand)
    {
        if (IsStruct(operand.Type))
        {
            EmitExpression(operand);
            var data = Stash(Pointer);
            LoadTypeInfo(RuntimeTypeOf(operand.Type), 0);
            LoadSlot(data.Slot, Pointer, 1);
            CallHelper(ScriptRuntimeHelper.ValueBox);
            ReleaseValues([data]);
            return;
        }
        var type = Scalar.Of(operand.Type);
        EmitExpression(operand);
        int slot = _frame.Temp();
        StoreSlot(slot, type, 0);
        LoadTypeInfo(RuntimeTypeOf(operand.Type), 0);
        _code.Emit($"add x1, sp, #{_frame.Offset(slot)}");
        CallHelper(ScriptRuntimeHelper.ValueBox);
        _frame.Release(slot);
    }

    private void EmitTypeTest(BoundTypeTest test)
    {
        EmitTypeCheck(test.Operand, RuntimeTypeOf(test.Target), castOrThrow: false);
        _code.Emit("cmp x0, #0");
        _code.Emit("cset w0, ne");
    }

    private void EmitTypeCheck(BoundExpression operand, TypeRef target, bool castOrThrow)
    {
        EmitExpression(operand);
        var value = Stash(Pointer);
        LoadTypeInfo(target, 0);
        var klass = Stash(Pointer);
        int isNull = _code.NewLabel(), accepted = _code.NewLabel(), done = _code.NewLabel();
        LoadSlot(value.Slot, Pointer, 9);
        _code.Branch("cbz x9, ", isNull);
        LoadSlot(klass.Slot, Pointer, 0);
        _code.Emit("ldr x1, [x9, #0]");
        CallHelper(ScriptRuntimeHelper.ClassIsAssignableFrom);
        _code.Emit("and w0, w0, #0xff");
        _code.Branch("cbnz w0, ", accepted);
        _code.Branch("b ", castOrThrow ? ThrowLabel("InvalidCastException") : isNull);
        _code.Bind(accepted);
        LoadSlot(value.Slot, Pointer, 0);
        _code.Branch("b ", done);
        _code.Bind(isNull);
        MoveConstant(0, true, 0);
        _code.Bind(done);
        ReleaseValues([value, klass]);
    }
}
