using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private void EmitMath(BoundMath math)
    {
        var operand = Scalar.Of(math.Arguments[0].Type);
        EmitExpression(math.Arguments[0]);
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

    private void EmitFloatMath(MathOp op, bool single)
    {
        string s0 = Asm.Fp(0, single), s1 = Asm.Fp(1, single);
        switch (op)
        {
            case MathOp.Abs: _code.Emit($"fabs {s0}, {s0}"); break;
            case MathOp.Min: _code.Emit($"fmin {s0}, {s1}, {s0}"); break;
            case MathOp.Max: _code.Emit($"fmax {s0}, {s1}, {s0}"); break;
            case MathOp.Sqrt: _code.Emit($"fsqrt {s0}, {s0}"); break;
            case MathOp.Floor: _code.Emit($"frintm {s0}, {s0}"); break;
            case MathOp.Ceiling: _code.Emit($"frintp {s0}, {s0}"); break;
            case MathOp.Round: _code.Emit($"frintn {s0}, {s0}"); break;
            case MathOp.Truncate: _code.Emit($"frintz {s0}, {s0}"); break;
            case MathOp.RoundToInt: _code.Emit($"fcvtns w0, {s0}"); break;
            case MathOp.FloorToInt: _code.Emit($"fcvtms w0, {s0}"); break;
            case MathOp.CeilToInt: _code.Emit($"fcvtps w0, {s0}"); break;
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
            case MathOp.Min:
                _code.Emit($"cmp {r1}, {r0}");
                _code.Emit($"csel {r0}, {r1}, {r0}, {(type.Signed ? "lt" : "lo")}");
                break;
            case MathOp.Max:
                _code.Emit($"cmp {r1}, {r0}");
                _code.Emit($"csel {r0}, {r1}, {r0}, {(type.Signed ? "gt" : "hi")}");
                break;
            default: throw new EmitException($"{op} is not supported on whole numbers");
        }
    }
}
