using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private const int ArrayLengthOffset = 24;
    private const int ArrayDataOffset = 32;

    private enum PlaceKind
    {
        Variable,
        Instance,
        Static,
        Element,
    }

    private readonly record struct Place(PlaceKind Kind, int Slot, int Index, int Offset, Scalar Type, bool Owned);

    private void EmitPlaceLoad(BoundExpression target)
    {
        var place = PreparePlace(target);
        LoadPlace(place);
        ReleasePlace(place);
    }

    private void EmitAssignment(BoundAssignment assignment)
    {
        if (IsStruct(assignment.Target.Type))
        {
            EmitStructAssignment(assignment);
            return;
        }
        var place = PreparePlace(assignment.Target);
        EmitExpression(assignment.Value);
        StorePlace(place);
        ReleasePlace(place);
    }

    private void EmitCompoundAssignment(BoundCompoundAssignment compound)
    {
        var place = PreparePlace(compound.Target);
        LoadPlace(place);
        int current = _frame.Temp();
        StoreSlot(current, place.Type, 0);
        EmitExpression(compound.Value);
        LoadSlot(current, place.Type, 1);
        _frame.Release(current);
        EmitOperator(compound.Op, place.Type);
        StorePlace(place);
        ReleasePlace(place);
    }

    private void EmitIncrement(BoundIncrement increment)
    {
        var place = PreparePlace(increment.Target);
        LoadPlace(place);
        int saved = -1;
        if (!increment.IsPrefix)
        {
            saved = _frame.Temp();
            StoreSlot(saved, place.Type, 0);
        }
        EmitStep(place.Type, increment.IsIncrement);
        StorePlace(place);
        if (saved >= 0)
        {
            LoadSlot(saved, place.Type, 0);
            _frame.Release(saved);
        }
        ReleasePlace(place);
    }

    private void EmitStep(Scalar type, bool increment)
    {
        if (type.IsFloat)
        {
            bool single = type.Size == 4;
            MoveConstant(9, !single, single ? 0x3F800000UL : 0x3FF0000000000000UL);
            _code.Emit($"fmov {Asm.Fp(1, single)}, {Asm.Reg(9, !single)}");
            _code.Emit($"{(increment ? "fadd" : "fsub")} {Asm.Fp(0, single)}, {Asm.Fp(0, single)}, {Asm.Fp(1, single)}");
            return;
        }
        _code.Emit($"{(increment ? "add" : "sub")} {Asm.Reg(0, type.Wide)}, {Asm.Reg(0, type.Wide)}, #1");
        NormalizeInteger(type);
    }

    private void EmitPropertySet(BoundPropertySet set)
    {
        var values = new List<Value>();
        if (!set.Setter.IsStatic)
        {
            if (set.Receiver is null) values.Add(new Value(_frame.Variable(ThisKey), Pointer, false));
            else
            {
                EmitExpression(set.Receiver);
                values.Add(Stash(Pointer));
            }
        }
        var value = StashValue(set.Value);
        values.Add(value);
        EmitCallSequence(set.Setter, CallKind.Instance, values, original: false);
        LoadSlot(value.Slot, value.Type, 0);
        ReleaseValues(values);
    }

    private void EmitArrayLength(BoundArrayLength length)
    {
        EmitExpression(length.Array);
        NonNull(0);
        _code.Emit($"ldr x0, [x0, #{ArrayLengthOffset}]");
    }

    private Place PreparePlace(BoundExpression target)
    {
        switch (target)
        {
            case BoundVariableAccess { Variable.ByRef: true } access:
                return new Place(PlaceKind.Static, _frame.Variable(access.Variable.Id), 0, 0, Scalar.Of(access.Variable.Type), false);
            case BoundVariableAccess access:
                return new Place(PlaceKind.Variable, _frame.Variable(access.Variable.Id), 0, 0, Scalar.Of(access.Variable.Type), false);
            case BoundFieldAccess { Field.IsStatic: true } staticField:
                {
                    RequireExistingField(staticField.Field);
                    EmitStaticBase(staticField.Field.DeclaringType);
                    int slot = _frame.Temp();
                    StoreSlot(slot, Pointer, 0);
                    var type = PlaceScalar(staticField.Field.Type);
                    return new Place(PlaceKind.Static, slot, 0, FieldOffset(staticField.Field.FieldIndex, type), type, true);
                }
            case BoundFieldAccess field:
                {
                    RequireExistingField(field.Field);
                    if (field.Receiver is null) LoadSlot(_frame.Variable(ThisKey), Pointer, 0);
                    else EmitExpression(field.Receiver);
                    int slot = _frame.Temp();
                    StoreSlot(slot, Pointer, 0);
                    var type = PlaceScalar(field.Field.Type);
                    int offset = field.Field.FieldIndex < 0 ? ScriptFieldOffset(field.Field, type) : FieldOffset(field.Field.FieldIndex, type);
                    if (field.Receiver is { Type.Kind: CsTypeKind.Struct }) offset -= ObjectHeaderSize;
                    return new Place(PlaceKind.Instance, slot, 0, offset, type, true);
                }
            case BoundArrayElement element:
                {
                    EmitExpression(element.Array);
                    int arraySlot = _frame.Temp();
                    StoreSlot(arraySlot, Pointer, 0);
                    EmitExpression(element.Index);
                    int indexSlot = _frame.Temp();
                    StoreSlot(indexSlot, Pointer, 0);
                    return new Place(PlaceKind.Element, arraySlot, indexSlot, 0, Scalar.Of(element.Type), true);
                }
            default:
                throw new EmitException($"{target.GetType().Name} cannot be assigned to");
        }
    }

    private void ReleasePlace(Place place)
    {
        if (!place.Owned) return;
        _frame.Release(place.Slot);
        if (place.Kind == PlaceKind.Element) _frame.Release(place.Index);
    }

    private void LoadPlace(Place place)
    {
        switch (place.Kind)
        {
            case PlaceKind.Variable:
                LoadSlot(place.Slot, place.Type, 0);
                return;
            case PlaceKind.Element:
                ElementAddress(place);
                _code.Emit(place.Type.Memory(true, 0, "x9", 0));
                return;
            default:
                BaseAddress(place);
                _code.Emit(place.Type.Memory(true, 0, "x9", place.Offset));
                return;
        }
    }

    private void StorePlace(Place place)
    {
        switch (place.Kind)
        {
            case PlaceKind.Variable:
                StoreSlot(place.Slot, place.Type, 0);
                return;
            case PlaceKind.Element:
                ElementAddress(place);
                _code.Emit(place.Type.Memory(false, 0, "x9", 0));
                return;
            default:
                BaseAddress(place);
                _code.Emit(place.Type.Memory(false, 0, "x9", place.Offset));
                return;
        }
    }

    private void BaseAddress(Place place)
    {
        LoadSlot(place.Slot, Pointer, 9);
        if (place.Kind == PlaceKind.Instance) NullCheck(9);
    }

    private void ElementAddress(Place place)
    {
        LoadSlot(place.Slot, Pointer, 9);
        NonNull(9);
        LoadSlot(place.Index, Pointer, 10);
        _code.Emit($"ldr x11, [x9, #{ArrayLengthOffset}]");
        _code.Emit("cmp x10, x11");
        _code.Branch("b.hs ", ThrowLabel("IndexOutOfRangeException"));
        int shift = place.Type.Size switch { 1 => 0, 2 => 1, 4 => 2, _ => 3 };
        if (shift > 0) _code.Emit($"lsl x10, x10, #{shift}");
        _code.Emit("add x9, x9, x10");
        _code.Emit($"add x9, x9, #{ArrayDataOffset}");
    }

    private void EmitStaticBase(int typeDef)
    {
        LoadTypeInfo(new TypeRef { Code = Et.Class, TypeDef = typeDef }, 0);
        var klass = Stash(Pointer);
        CallHelper(ScriptRuntimeHelper.RuntimeClassInit);
        LoadSlot(klass.Slot, Pointer, 0);
        _frame.Release(klass.Slot);
        var offset = _runtime.StaticFieldsOffset();
        if (!offset.IsOk)
        {
            CallHelper(ScriptRuntimeHelper.ClassGetStaticFieldData);
            return;
        }
        if (offset.Value < 0 || offset.Value % 8 != 0 || offset.Value > 32760) throw new EmitException("static field table offset is not supported");
        _code.Emit($"ldr x0, [x0, #{offset.Value}]");
    }

    private static void RequireExistingField(FieldSymbol field)
    {
        if (field.ScriptType is not null && !field.IsStatic && field.Offset >= 0) return;
        if (field.FieldIndex < 0 || field.DeclaringType < 0) throw new EmitException($"field {field.Name} of a new script class is not supported yet");
    }

    private static Scalar PlaceScalar(CsType type) => IsStruct(type) ? new Scalar(4, false, false) : Scalar.Of(type);

    private static int ScriptFieldOffset(FieldSymbol field, Scalar type)
    {
        if (field.Offset < 0 || field.Offset % type.Size != 0 || field.Offset / type.Size > 4095)
            throw new EmitException($"field offset {field.Offset} is not supported");
        return field.Offset;
    }

    private int FieldOffset(int fieldIndex, Scalar type)
    {
        int offset = Require(_runtime.FieldOffset(fieldIndex));
        if (offset < 0 || offset % type.Size != 0 || offset / type.Size > 4095)
            throw new EmitException($"field offset {offset} is not supported");
        return offset;
    }
}
