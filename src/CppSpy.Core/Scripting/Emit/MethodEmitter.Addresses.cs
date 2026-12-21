using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private Value StashArgument(MethodSymbol method, int index, BoundExpression argument)
    {
        if (index < method.ParameterByRef.Count && method.ParameterByRef[index]) return StashAddress(argument);
        return StashValue(argument);
    }

    private Value StashValue(BoundExpression value)
    {
        if (IsStruct(value.Type)) return StashStruct(value);
        EmitExpression(value);
        return Stash(Scalar.Of(value.Type));
    }

    private Value StashAddress(BoundExpression target)
    {
        AddressOfExpression(target);
        return Stash(Pointer);
    }

    private void AddressOfExpression(BoundExpression target)
    {
        switch (target)
        {
            case BoundVariableAccess { Variable.ByRef: true } access:
                LoadSlot(_frame.Variable(access.Variable.Id), Pointer, 0);
                return;
            case BoundVariableAccess access:
                _code.Emit($"add x0, sp, #{_frame.Offset(_frame.Variable(access.Variable.Id))}");
                return;
            case BoundFieldAccess or BoundArrayElement:
                var place = PreparePlace(target);
                AddressOf(place);
                ReleasePlace(place);
                return;
            default:
                throw new EmitException("ref and out arguments must be a variable, a field or an array element");
        }
    }

    private void AddressOf(Place place)
    {
        if (place.Kind == PlaceKind.Element)
        {
            ElementAddress(place);
            _code.Emit("mov x0, x9");
            return;
        }
        LoadSlot(place.Slot, Pointer, 9);
        if (place.Kind == PlaceKind.Instance) NullCheck(9);
        if (place.Offset == 0)
        {
            _code.Emit("mov x0, x9");
            return;
        }
        if (place.Offset <= 4095)
        {
            _code.Emit($"add x0, x9, #{place.Offset}");
            return;
        }
        MoveConstant(10, true, (ulong)place.Offset);
        _code.Emit("add x0, x9, x10");
    }
}
