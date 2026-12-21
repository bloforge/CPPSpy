using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private readonly record struct Value(int Slot, Scalar Type, bool Temp, ValueShape? Shape = null);

    private Value Stash(Scalar type)
    {
        int slot = _frame.Temp();
        StoreSlot(slot, type, 0);
        return new Value(slot, type, true);
    }

    private void ReleaseValues(IEnumerable<Value> values)
    {
        foreach (var value in values)
        {
            if (value.Temp) _frame.Release(value.Slot);
        }
    }

    private void EmitInvocation(MethodSymbol method, CallKind kind, BoundExpression? receiver, IReadOnlyList<BoundExpression> arguments, bool original)
    {
        var values = new List<Value>();
        if (!method.IsStatic)
        {
            if (receiver is null) values.Add(new Value(_frame.Variable(ThisKey), Pointer, false));
            else
            {
                EmitExpression(receiver);
                values.Add(Stash(IsStruct(receiver.Type) ? Pointer : Scalar.Of(receiver.Type)));
            }
        }
        for (int i = 0; i < arguments.Count; i++) values.Add(StashArgument(method, i, arguments[i]));
        var returned = IsStruct(method.ReturnType) ? ShapeOf(method.ReturnType) : (ValueShape?)null;
        int block = returned is { } shape ? _frame.Reserve(shape.Units * 8) : -1;
        EmitCallSequence(method, kind, values, original, returned is { IsIndirect: true } ? block : -1);
        ReleaseValues(values);
        if (returned is { } result) StoreStructResult(result, block);
    }

    private void EmitCallSequence(MethodSymbol method, CallKind kind, List<Value> values, bool original, int indirectResult = -1)
    {
        bool dispatch = !original && !method.IsStatic && kind is CallKind.Virtual or CallKind.Interface;
        bool helper = dispatch && method.MethodIndex >= 0 && (kind == CallKind.Interface || !_runtime.VirtualEntryOffset(method.MethodIndex).IsOk);
        bool lookup = !dispatch && method.GenericInstance is null && method.ScriptMethod < 0 && method.MethodIndex >= 0;
        int info = helper ? StashDispatchInfo(method, values[0]) : lookup ? StashLookedUpInfo(method) : -1;
        EmitCallSequenceAt(method, kind, values, original, indirectResult, info);
        if (info >= 0) _frame.Release(info);
    }

    private void EmitCallSequenceAt(MethodSymbol method, CallKind kind, List<Value> values, bool original, int indirectResult, int info)
    {
        bool scriptMethod = method.GenericInstance is null && method.MethodIndex < 0 && method.ScriptMethod < 0;
        if (scriptMethod) throw new EmitException($"calls to methods of this script are not supported yet ({method.Name})");

        var types = values.Select(value => new ArgumentType(value.Type, value.Shape)).ToList();
        types.Add(new ArgumentType(Pointer));
        var locations = ArgumentLayout.Assign(types);
        int stackBytes = locations.Where(location => location.Stack).Sum(location => (location.Shape?.Units ?? 1) * 8);
        _requiredOutgoing = Math.Max(_requiredOutgoing, stackBytes);

        for (int i = 0; i < values.Count; i++)
        {
            if (!locations[i].Stack) continue;
            LoadSlot(values[i].Slot, Pointer, 9);
            if (locations[i].Shape is { } stackShape) CopyBlock("x9", 0, "sp", locations[i].Index * 8, stackShape.Size);
            else _code.Emit($"str x9, [sp, #{locations[i].Index * 8}]");
        }
        for (int i = 0; i < values.Count; i++)
        {
            if (locations[i].Stack) continue;
            if (locations[i].Shape is not null) LoadStructRegisters(values[i].Slot, locations[i]);
            else LoadSlot(values[i].Slot, values[i].Type, locations[i].Index);
        }
        if (indirectResult >= 0) _code.Emit($"add x8, sp, #{_frame.Offset(indirectResult)}");

        var hidden = locations[^1];
        bool dispatch = !original && kind is CallKind.Virtual or CallKind.Interface && !method.IsStatic;
        if (dispatch && info >= 0)
        {
            LoadSlot(info, Pointer, 11);
            _code.Emit("ldr x10, [x11, #0]");
            PassHidden(hidden, "x11");
            _code.Emit("blr x10");
            return;
        }
        if (dispatch)
        {
            NonNull(0);
            int entry = EntryOffset(Require(_runtime.VirtualEntryOffset(method.MethodIndex)));
            _code.Emit("ldr x9, [x0, #0]");
            _code.Emit($"ldr x10, [x9, #{entry}]");
            _code.Emit($"ldr x11, [x9, #{entry + 8}]");
            PassHidden(hidden, "x11");
            _code.Emit("blr x10");
            return;
        }

        if (!original && !method.IsStatic && values.Count > 0) NullCheck(0);
        if (method.ScriptMethod >= 0)
        {
            PassHidden(hidden, "xzr");
            _code.Call(FixupKind.CallScript, (ulong)method.ScriptMethod);
            return;
        }
        ulong slot;
        if (method.GenericInstance is { } generic)
        {
            slot = Require(_runtime.GenericMethodInfoSlot(generic.SpecIndex));
            _code.PageAddress("x9", slot);
            _code.PageLoad("x11", "x9", slot);
            PassHidden(hidden, "x11");
            _code.Call(FixupKind.Call, Require(_runtime.GenericMethodAddress(generic.SpecIndex)));
            return;
        }
        if (info >= 0) LoadSlot(info, Pointer, 11);
        else
        {
            slot = Require(_runtime.MethodInfoSlot(method.MethodIndex));
            _code.PageAddress("x9", slot);
            _code.PageLoad("x11", "x9", slot);
        }
        PassHidden(hidden, "x11");
        if (original)
        {
            _code.Call(FixupKind.CallOriginal, 0);
            return;
        }
        _code.Call(FixupKind.Call, Require(_runtime.MethodAddress(method.MethodIndex)));
    }

    private void PassHidden(ArgumentLocation hidden, string source)
    {
        if (hidden.Stack) _code.Emit($"str {source}, [sp, #{hidden.Index * 8}]");
        else _code.Emit($"mov x{hidden.Index}, {source}");
    }

    private static int EntryOffset(int offset)
    {
        if (offset < 0 || offset % 8 != 0 || offset > 32760 - 8) throw new EmitException("virtual method table offset is not supported");
        return offset;
    }

    private void LoadTypeInfo(TypeRef type, int register)
    {
        if (!_runtime.TypeInfoSlot(type).IsOk && type.TypeDef >= 0 && _options.Data is not null
            && _runtime.PlanClassLookup(type.TypeDef) is { IsOk: true, Value: { } plan })
        {
            EmitLookup(plan);
            if (register != 0) _code.Emit($"mov x{register}, x0");
            return;
        }
        ulong slot = Require(_runtime.TypeInfoSlot(type));
        string reg = Asm.Reg(register, true);
        _code.PageAddress(reg, slot);
        _code.PageLoad(reg, reg, slot);
    }

    private void EmitTypeOf(BoundTypeOf typeOf)
    {
        LoadTypeInfo(RuntimeTypeOf(typeOf.Operand), 0);
        CallHelper(ScriptRuntimeHelper.ClassGetType);
        CallHelper(ScriptRuntimeHelper.TypeGetObject);
    }

    private static TypeRef RuntimeTypeOf(CsType type) => type.Ref ?? type.Kind switch
    {
        CsTypeKind.Bool => new TypeRef { Code = Et.Boolean },
        CsTypeKind.Char => new TypeRef { Code = Et.Char },
        CsTypeKind.SByte => new TypeRef { Code = Et.I1 },
        CsTypeKind.Byte => new TypeRef { Code = Et.U1 },
        CsTypeKind.Short => new TypeRef { Code = Et.I2 },
        CsTypeKind.UShort => new TypeRef { Code = Et.U2 },
        CsTypeKind.Int => new TypeRef { Code = Et.I4 },
        CsTypeKind.UInt => new TypeRef { Code = Et.U4 },
        CsTypeKind.Long => new TypeRef { Code = Et.I8 },
        CsTypeKind.ULong => new TypeRef { Code = Et.U8 },
        CsTypeKind.Float => new TypeRef { Code = Et.R4 },
        CsTypeKind.Double => new TypeRef { Code = Et.R8 },
        CsTypeKind.String => new TypeRef { Code = Et.String },
        CsTypeKind.Object => new TypeRef { Code = Et.Object },
        _ => throw new EmitException($"type {type.Name} has no runtime type"),
    };

    private void EmitObjectCreation(BoundObjectCreation creation)
    {
        if (IsStruct(creation.Type))
        {
            EmitStructCreation(creation);
            return;
        }
        LoadTypeInfo(RuntimeTypeOf(creation.Type), 0);
        CallHelper(ScriptRuntimeHelper.ObjectNew);
        var instance = Stash(Pointer);
        var values = new List<Value> { instance };
        if (creation.Constructor is not null)
        {
            for (int i = 0; i < creation.Arguments.Count; i++) values.Add(StashArgument(creation.Constructor, i, creation.Arguments[i]));
            EmitCallSequence(creation.Constructor, CallKind.Instance, values, original: false);
        }
        LoadSlot(instance.Slot, Pointer, 0);
        ReleaseValues(values);
    }

    private void EmitObjectInitializer(BoundObjectInitializer initializer)
    {
        if (IsStruct(initializer.Creation.Type)) throw new EmitException("object initializers for struct values are not supported yet");
        EmitExpression(initializer.Creation);
        int temp = _frame.Variable(initializer.Temp.Id);
        StoreSlot(temp, Pointer, 0);
        foreach (var assignment in initializer.Assignments) EmitExpression(assignment);
        LoadSlot(temp, Pointer, 0);
    }

    private void EmitArrayCreation(BoundArrayCreation array)
    {
        var element = array.Type.Element ?? throw new EmitException("array creation has no element type");
        var elementType = Scalar.Of(element);
        Value? length = null;
        if (array.Length is not null)
        {
            EmitExpression(array.Length);
            length = Stash(Pointer);
        }
        LoadTypeInfo(RuntimeTypeOf(array.Type), 0);
        if (length is { } stored) LoadSlot(stored.Slot, Pointer, 1);
        else MoveConstant(1, true, (ulong)array.Elements.Count);
        CallHelper(ScriptRuntimeHelper.ArrayNewSpecific);
        var created = Stash(Pointer);
        for (int i = 0; i < array.Elements.Count; i++)
        {
            int offset = ArrayDataOffset + i * elementType.Size;
            if (offset > 32760) throw new EmitException("array initializer is too large");
            EmitExpression(array.Elements[i]);
            LoadSlot(created.Slot, Pointer, 9);
            _code.Emit(elementType.Memory(false, 0, "x9", offset));
        }
        LoadSlot(created.Slot, Pointer, 0);
        ReleaseValues(length is { } held ? new List<Value> { created, held } : new List<Value> { created });
    }
}
