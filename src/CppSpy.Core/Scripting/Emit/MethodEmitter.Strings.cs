using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private void EmitStringConcat(BoundStringConcat concat)
    {
        var method = concat.ConcatMethod ?? throw new EmitException("string concatenation has no String.Concat method");
        EmitExpression(concat.Parts[0]);
        var result = Stash(Pointer);
        for (int i = 1; i < concat.Parts.Count; i++)
        {
            EmitExpression(concat.Parts[i]);
            var next = Stash(Pointer);
            EmitCallSequence(method, CallKind.Static, new List<Value> { result, next }, original: false);
            ReleaseValues([result, next]);
            result = Stash(Pointer);
        }
        LoadSlot(result.Slot, Pointer, 0);
        ReleaseValues([result]);
    }

    private void EmitToString(BoundConversion conversion)
    {
        var operand = conversion.Operand;
        if (operand.Type.Kind == CsTypeKind.String)
        {
            EmitExpression(operand);
            return;
        }
        var method = conversion.ToStringMethod ?? throw new EmitException($"{operand.Type.Name} has no ToString method");
        EmitExpression(operand);
        if (operand.Type.IsReference) EmitReferenceToString(method);
        else if (IsStruct(operand.Type)) EmitStructToString(method);
        else EmitValueToString(method, Scalar.Of(operand.Type));
    }

    private void EmitReferenceToString(MethodSymbol method)
    {
        var value = Stash(Pointer);
        int isNull = _code.NewLabel(), end = _code.NewLabel();
        LoadSlot(value.Slot, Pointer, 0);
        _code.Branch("cbz x0, ", isNull);
        EmitCallSequence(method, method.IsVirtual ? CallKind.Virtual : CallKind.Instance, new List<Value> { value }, original: false);
        _code.Branch("b ", end);
        _code.Bind(isNull);
        MoveConstant(0, true, 0);
        _code.Bind(end);
        ReleaseValues([value]);
    }

    private void EmitStructToString(MethodSymbol method)
    {
        var receiver = Stash(Pointer);
        EmitCallSequence(method, CallKind.Instance, new List<Value> { receiver }, original: false);
        ReleaseValues([receiver]);
    }

    private void EmitValueToString(MethodSymbol method, Scalar type)
    {
        var stored = Stash(type);
        _code.Emit($"add x0, sp, #{_frame.Offset(stored.Slot)}");
        var receiver = Stash(Pointer);
        EmitCallSequence(method, CallKind.Instance, new List<Value> { receiver }, original: false);
        ReleaseValues([stored, receiver]);
    }
}
