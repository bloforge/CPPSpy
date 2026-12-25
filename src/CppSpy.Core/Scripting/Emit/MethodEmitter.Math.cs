using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private void EmitMath(BoundMath math)
    {
        var operand = Scalar.Of(math.Arguments[0].Type);
        if (math.Arguments.Count == 3) EmitMathOperands(math.Arguments, operand);
        else EmitExpression(math.Arguments[0]);
        if (math.Arguments.Count == 2)
        {
            int left = _frame.Temp();
            StoreSlot(left, operand, 0);
            EmitExpression(math.Arguments[1]);
            LoadSlot(left, operand, 1);
            _frame.Release(left);
        }
        if (operand.IsFloat) EmitFloatMath(math.Op, operand.Size == 4);
        else EmitIntegerMath(math.Op, operand);
        if (!math.Checked) return;
        _code.Emit($"cmp {Asm.Reg(0, operand.Wide)}, #0");
        _code.Branch("b.lt ", ThrowLabel("OverflowException"));
    }

    private void EmitMathOperands(IReadOnlyList<BoundExpression> arguments, Scalar operand)
    {
        var slots = new List<int>();
        foreach (var argument in arguments)
        {
            EmitExpression(argument);
            int slot = _frame.Temp();
            StoreSlot(slot, operand, 0);
            slots.Add(slot);
        }
        for (int i = 0; i < slots.Count; i++) LoadSlot(slots[i], operand, i + 1);
        foreach (int slot in slots) _frame.Release(slot);
    }

    private void EmitFloatMath(MathOp op, bool single)
    {
        string s0 = Asm.Fp(0, single), s1 = Asm.Fp(1, single);
        switch (op)
        {
            case MathOp.Abs: _code.Emit($"fabs {s0}, {s0}"); break;
            case MathOp.Min: _code.Emit($"fmin {s0}, {s1}, {s0}"); break;
            case MathOp.Max: _code.Emit($"fmax {s0}, {s1}, {s0}"); break;
            case MathOp.SelectMin:
                _code.Emit($"fcmp {s1}, {s0}");
                _code.Emit($"fcsel {s0}, {s1}, {s0}, mi");
                break;
            case MathOp.SelectMax:
                _code.Emit($"fcmp {s1}, {s0}");
                _code.Emit($"fcsel {s0}, {s1}, {s0}, gt");
                break;
            case MathOp.Sqrt: _code.Emit($"fsqrt {s0}, {s0}"); break;
            case MathOp.Floor: _code.Emit($"frintm {s0}, {s0}"); break;
            case MathOp.Ceiling: _code.Emit($"frintp {s0}, {s0}"); break;
            case MathOp.Round: _code.Emit($"frintn {s0}, {s0}"); break;
            case MathOp.Truncate: _code.Emit($"frintz {s0}, {s0}"); break;
            case MathOp.RoundToInt: _code.Emit($"fcvtns w0, {s0}"); break;
            case MathOp.FloorToInt: _code.Emit($"fcvtms w0, {s0}"); break;
            case MathOp.CeilToInt: _code.Emit($"fcvtps w0, {s0}"); break;
            case MathOp.Lerp:
                _code.Emit($"fsub {s0}, {Asm.Fp(2, single)}, {s1}");
                _code.Emit($"fmul {s0}, {s0}, {Asm.Fp(3, single)}");
                _code.Emit($"fadd {s0}, {s1}, {s0}");
                break;
            case MathOp.Clamp:
                string s2 = Asm.Fp(2, single), s3 = Asm.Fp(3, single);
                _code.Emit($"fcmp {s1}, {s3}");
                _code.Emit($"fcsel {s0}, {s3}, {s1}, gt");
                _code.Emit($"fcmp {s1}, {s2}");
                _code.Emit($"fcsel {s0}, {s2}, {s0}, mi");
                break;
            default: throw new EmitException($"{op} is not supported on floating point values");
        }
    }

    private void EmitIntegerMath(MathOp op, Scalar type)
    {
        string r0 = Asm.Reg(0, type.Wide), r1 = Asm.Reg(1, type.Wide);
        switch (op)
        {
            case MathOp.Abs:
                _code.Emit($"cmp {r0}, #0");
                _code.Emit($"cneg {r0}, {r0}, lt");
                break;
            case MathOp.Min or MathOp.SelectMin:
                _code.Emit($"cmp {r1}, {r0}");
                _code.Emit($"csel {r0}, {r1}, {r0}, {(type.Signed ? "lt" : "lo")}");
                break;
            case MathOp.Max or MathOp.SelectMax:
                _code.Emit($"cmp {r1}, {r0}");
                _code.Emit($"csel {r0}, {r1}, {r0}, {(type.Signed ? "gt" : "hi")}");
                break;
            case MathOp.Clamp:
                string r2 = Asm.Reg(2, type.Wide), r3 = Asm.Reg(3, type.Wide);
                _code.Emit($"cmp {r1}, {r3}");
                _code.Emit($"csel {r0}, {r3}, {r1}, {(type.Signed ? "gt" : "hi")}");
                _code.Emit($"cmp {r1}, {r2}");
                _code.Emit($"csel {r0}, {r2}, {r0}, {(type.Signed ? "lt" : "lo")}");
                break;
            default: throw new EmitException($"{op} is not supported on whole numbers");
        }
    }
}
