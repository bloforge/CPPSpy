using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private const int ReturnPointerKey = -2;
    private const int ObjectHeaderSize = 16;

    private static bool IsStruct(CsType type) => type.Kind == CsTypeKind.Struct;

    private ValueShape ShapeOf(CsType type)
    {
        var reference = type.Ref ?? throw new EmitException($"struct {type.Name} has no runtime type");
        var layout = Require(_runtime.ValueTypeLayout(reference));
        if (layout.Size <= 0 || layout.Size % 4 != 0 || layout.Size > 4096)
            throw new EmitException($"struct {type.Name} of {layout.Size} bytes is not supported yet");
        return ValueShape.From(layout);
    }

    private bool ReturnsIndirect => IsStruct(_method.ReturnType) && ShapeOf(_method.ReturnType).IsIndirect;

    private ArgumentType ParameterType(BoundVariable parameter)
    {
        if (parameter.ByRef) return new ArgumentType(Pointer);
        if (!IsStruct(parameter.Type)) return new ArgumentType(Scalar.Of(parameter.Type));
        var shape = ShapeOf(parameter.Type);
        return new ArgumentType(Pointer, shape.IsIndirect ? null : shape);
    }

    private void CopyBlock(string source, int sourceOffset, string destination, int destinationOffset, int size)
    {
        for (int at = 0; at < size; at += 8)
        {
            string register = size - at >= 8 ? "x11" : "w11";
            _code.Emit($"ldr {register}, [{source}, #{sourceOffset + at}]");
            _code.Emit($"str {register}, [{destination}, #{destinationOffset + at}]");
        }
    }

    private void ZeroBlock(int slot, int bytes)
    {
        for (int at = 0; at < bytes; at += 8) _code.Emit($"str xzr, [sp, #{_frame.Offset(slot) + at}]");
    }

    private Value StashStruct(BoundExpression value)
    {
        var shape = ShapeOf(value.Type);
        EmitExpression(value);
        if (shape.IsIndirect)
        {
            int copy = _frame.Reserve(shape.Units * 8);
            _code.Emit("mov x9, x0");
            _code.Emit($"add x10, sp, #{_frame.Offset(copy)}");
            CopyBlock("x9", 0, "x10", 0, shape.Size);
            _code.Emit($"add x0, sp, #{_frame.Offset(copy)}");
            return Stash(Pointer);
        }
        return Stash(Pointer) with { Shape = shape };
    }

    private void LoadStructRegisters(int slot, ArgumentLocation location)
    {
        var shape = location.Shape!.Value;
        LoadSlot(slot, Pointer, 9);
        if (shape.IsHomogeneous)
        {
            bool single = shape.ElementSize == 4;
            for (int k = 0; k < shape.Count; k++) _code.Emit($"ldr {Asm.Fp(location.Index + k, single)}, [x9, #{k * shape.ElementSize}]");
            return;
        }
        for (int k = 0; k < shape.Units; k++) _code.Emit($"ldr {Asm.Reg(location.Index + k, shape.Size - k * 8 >= 8)}, [x9, #{k * 8}]");
    }

    private void StoreStructArgument(ArgumentLocation location, BoundVariable parameter)
    {
        var shape = ShapeOf(parameter.Type);
        int offset = _frame.Offset(_frame.Block(parameter.Id, shape.Units * 8));
        if (shape.IsIndirect)
        {
            if (location.Stack) _code.Emit($"ldr x9, [x29, #{16 + location.Index * 8}]");
            else _code.Emit($"mov x9, x{location.Index}");
            CopyBlock("x9", 0, "sp", offset, shape.Size);
            return;
        }
        if (location.Stack)
        {
            _code.Emit($"add x9, x29, #{16 + location.Index * 8}");
            CopyBlock("x9", 0, "sp", offset, shape.Size);
            return;
        }
        if (shape.IsHomogeneous)
        {
            bool single = shape.ElementSize == 4;
            for (int k = 0; k < shape.Count; k++) _code.Emit($"str {Asm.Fp(location.Index + k, single)}, [sp, #{offset + k * shape.ElementSize}]");
            return;
        }
        for (int k = 0; k < shape.Units; k++) _code.Emit($"str {Asm.Reg(location.Index + k, shape.Size - k * 8 >= 8)}, [sp, #{offset + k * 8}]");
    }

    private void StoreStructResult(ValueShape shape, int block)
    {
        int offset = _frame.Offset(block);
        if (shape.IsHomogeneous)
        {
            bool single = shape.ElementSize == 4;
            for (int k = 0; k < shape.Count; k++) _code.Emit($"str {Asm.Fp(k, single)}, [sp, #{offset + k * shape.ElementSize}]");
        }
        else if (!shape.IsIndirect)
        {
            for (int k = 0; k < shape.Units; k++) _code.Emit($"str {Asm.Reg(k, shape.Size - k * 8 >= 8)}, [sp, #{offset + k * 8}]");
        }
        _code.Emit($"add x0, sp, #{offset}");
    }

    private void EmitStructReturn(BoundExpression value)
    {
        var shape = ShapeOf(value.Type);
        EmitExpression(value);
        _code.Emit("mov x9, x0");
        if (shape.IsIndirect)
        {
            LoadSlot(_frame.Variable(ReturnPointerKey), Pointer, 10);
            CopyBlock("x9", 0, "x10", 0, shape.Size);
            return;
        }
        if (shape.IsHomogeneous)
        {
            bool single = shape.ElementSize == 4;
            for (int k = 0; k < shape.Count; k++) _code.Emit($"ldr {Asm.Fp(k, single)}, [x9, #{k * shape.ElementSize}]");
            return;
        }
        for (int k = 0; k < shape.Units; k++) _code.Emit($"ldr {Asm.Reg(k, shape.Size - k * 8 >= 8)}, [x9, #{k * 8}]");
    }

    private void EmitStructLocal(BoundLocalDeclaration declaration)
    {
        var shape = ShapeOf(declaration.Variable.Type);
        int block = _frame.Block(declaration.Variable.Id, shape.Units * 8);
        if (declaration.Initializer is null)
        {
            ZeroBlock(block, shape.Units * 8);
            return;
        }
        EmitExpression(declaration.Initializer);
        _code.Emit("mov x9, x0");
        _code.Emit($"add x10, sp, #{_frame.Offset(block)}");
        CopyBlock("x9", 0, "x10", 0, shape.Size);
    }

    private void EmitStructAssignment(BoundAssignment assignment)
    {
        var shape = ShapeOf(assignment.Target.Type);
        EmitExpression(assignment.Value);
        var source = Stash(Pointer);
        AddressOfExpression(assignment.Target);
        _code.Emit("mov x10, x0");
        LoadSlot(source.Slot, Pointer, 9);
        CopyBlock("x9", 0, "x10", 0, shape.Size);
        _code.Emit("mov x0, x10");
        ReleaseValues([source]);
    }

    private void EmitStructDefault(CsType type)
    {
        var shape = ShapeOf(type);
        int block = _frame.Reserve(shape.Units * 8);
        ZeroBlock(block, shape.Units * 8);
        _code.Emit($"add x0, sp, #{_frame.Offset(block)}");
    }

    private void EmitStructCreation(BoundObjectCreation creation)
    {
        if (creation.Constructor is null)
        {
            EmitStructDefault(creation.Type);
            return;
        }
        var shape = ShapeOf(creation.Type);
        int block = _frame.Reserve(shape.Units * 8);
        ZeroBlock(block, shape.Units * 8);
        _code.Emit($"add x0, sp, #{_frame.Offset(block)}");
        var values = new List<Value> { Stash(Pointer) };
        for (int i = 0; i < creation.Arguments.Count; i++) values.Add(StashArgument(creation.Constructor, i, creation.Arguments[i]));
        EmitCallSequence(creation.Constructor, CallKind.Instance, values, original: false);
        _code.Emit($"add x0, sp, #{_frame.Offset(block)}");
        ReleaseValues(values);
    }
}
